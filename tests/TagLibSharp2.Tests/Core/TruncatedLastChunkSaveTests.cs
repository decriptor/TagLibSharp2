// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A chunk read with a declared size past its bytes keeps the bytes present (#192, #197), so a save must size and write
/// it by those bytes, never by the declared size. A tiny AIFF and a tiny WAV whose last chunk declares 256 MB, close to
/// 2 GB, or past it, are read from a path, from a stream and from memory, then saved as read and with a new title, to a
/// path and over the source, sync and async. Each save either writes a file no longer than the source and the new ID3
/// chunk, which reads as the edited file did, or fails and leaves its target as it was; and a sync save allocates
/// nothing near the declared size.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class TruncatedLastChunkSaveTests
{
	// Far below any declared size here (2 GB and up), far above what a save of a file of a few hundred bytes needs.
	const long AllocationBound = 16L << 20;

	// What a new title adds: an ID3 chunk of a few hundred bytes at most.
	const int EditBound = 4096;

	static readonly string[] Reads = ["path", "stream", "data"];

	static readonly string[] Saves = ["sync-path", "async-path", "sync-source", "async-source"];

	// A save as read, and one with a new title, whose ID3 chunk is written after the cut chunk: a header that kept the
	// declared size would swallow it.
	static readonly string[] Edits = ["none", "title"];

	// The last chunk: the sound itself, one a reader knows, and one no reader knows.
	static readonly string[] Files = [".aif SSND", ".aif NAME", ".aif junk", ".wav data", ".wav LIST", ".wav junk"];

	// 256 MB, which a save that sizes by the declared size allocates without complaint, and one byte more, whose odd
	// size pads a chunk that holds an even number of bytes; then sizes at or past what a buffer can hold.
	static readonly uint[] Sizes = [0x10000000, 0x10000001, 0x7FFFFFF0, 0x80000000, 0xFFFFFFF0];

	static readonly string[] Forms = ["exact", "placeholder"];

	public static IEnumerable<object[]> Rows () =>
		from file in Files
		from size in Sizes
		from form in Forms
		select new object[] { file, size, form };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task HugeLastChunk_SavesByTheBytesPresentOrFailsWritingNothing (string file, uint size, string form)
	{
		var extension = file[..4];
		var bytes = Build (extension, file[5..], size, form);
		var label = $"{file} 0x{size:X8} {form}";
		var problems = new List<string> ();

		foreach (var (read, edit, save) in from read in Reads from edit in Edits from save in Saves select (read, edit, save)) {
			var files = new MockFileSystem ();
			var source = "/in" + extension;
			files.AddFile (source, bytes);
			var opened = Open (read, source, bytes, files);
			Assert.IsTrue (opened.IsSuccess, $"{label} {read}: {opened.Error}");
			var media = (IMediaFile)opened.File!;
			if (edit == "title")
				Retitle (media);
			var expected = EntryAgreement.Describe (media);

			var target = save.EndsWith ("source", StringComparison.Ordinal) ? source : "/out" + extension;
			var before = files.FileExists (target) ? files.ReadAllBytes (target) : null;
			var sync = save.StartsWith ("sync", StringComparison.Ordinal);
			var allocatedBefore = GC.GetAllocatedBytesForCurrentThread ();
			FileWriteResult result;
			try {
				result = await SpanSaveKit.SavePath (media, target, sync, files);
			} catch (Exception ex) when (ex is not AssertFailedException) {
				problems.Add ($"{read} {edit} {save}: threw {ex.GetType ().Name}: {ex.Message}");
				continue;
			}
			var allocated = GC.GetAllocatedBytesForCurrentThread () - allocatedBefore;
			if (sync && allocated > AllocationBound)
				problems.Add ($"{read} {edit} {save}: allocated {allocated:N0} bytes");

			var after = files.FileExists (target) ? files.ReadAllBytes (target) : null;
			if (!result.IsSuccess) {
				if (!(before is null ? after is null : after is not null && before.AsSpan ().SequenceEqual (after)))
					problems.Add ($"{read} {edit} {save}: failed with \"{result.Error}\" and wrote");
				continue;
			}

			if (after!.Length > bytes.Length + EditBound) {
				problems.Add ($"{read} {edit} {save}: wrote {after.Length:N0} bytes from a source of {bytes.Length}");
				continue;
			}
			var reread = MediaFile.ReadFromData (after, source);
			var actual = reread.IsSuccess ? EntryAgreement.Describe ((IMediaFile)reread.File!) : "FAIL " + reread.Error;
			if (actual != expected)
				problems.Add ($"{read} {edit} {save}: reads back {actual}, the source read {expected}");
		}

		Assert.IsEmpty (problems, label + ":\n  " + string.Join ("\n  ", problems));
	}

	static void Retitle (IMediaFile file)
	{
		if (file is AiffFile aiff)
			aiff.Title = "Saved";
		else if (file is WavFile wav)
			(wav.Id3v2Tag ??= new Id3v2Tag ()).Title = "Saved";
	}

	static MediaFileResult Open (string read, string source, byte[] bytes, MockFileSystem files) => read switch {
		"path" => MediaFile.Read (source, files),
		"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), source),
		_ => MediaFile.ReadFromData (bytes, source),
	};

	// A valid file with 64 bytes of sound, whose last chunk (the sound itself, or one appended) declares
	// <paramref name="size"/> and holds 10 to 14 bytes. The form's size is the file's, or the streamed writer's placeholder.
	static byte[] Build (string extension, string chunk, uint size, string form)
	{
		var aiff = extension == ".aif";
		var file = aiff ? TestBuilders.Aiff.CreateMinimal (soundBytes: 64) : TestBuilders.Wav.CreateMinimal (soundBytes: 64);
		if (chunk is "SSND" or "data") {
			var at = file.AsSpan ().IndexOf (System.Text.Encoding.ASCII.GetBytes (chunk)) + 4;
			WriteSize (file.AsSpan (at), size, aiff);
		} else {
			var body = chunk == "LIST" ? "INFOINAM\u0004\0\0\0ab"u8.ToArray () : "abcdefghij"u8.ToArray ();
			var header = new byte[8];
			System.Text.Encoding.ASCII.GetBytes (chunk).CopyTo (header, 0);
			WriteSize (header.AsSpan (4), size, aiff);
			file = [.. file, .. header, .. body];
		}

		WriteSize (file.AsSpan (4), form == "exact" ? (uint)(file.Length - 8) : uint.MaxValue, aiff);
		return file;
	}

	static void WriteSize (Span<byte> at, uint size, bool bigEndian)
	{
		if (bigEndian)
			BinaryPrimitives.WriteUInt32BigEndian (at, size);
		else
			BinaryPrimitives.WriteUInt32LittleEndian (at, size);
	}
}
