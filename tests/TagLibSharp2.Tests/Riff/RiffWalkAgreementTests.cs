// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// A read of a WAV file from memory and a read from a stream walk the same RIFF chunks by the same rule (#192): a chunk
/// holds the bytes present up to the end of the form, whatever size it declares. Every chunk kind (fmt, data, a LIST
/// INFO, one no reader knows), last in the form or not, is given a size below its bytes, past them, past
/// <see cref="int.MaxValue"/> or the 0xFFFFFFFF of a streamed writer, with and without bytes after the form, in a form
/// of its true size, the placeholder, 0, 4, half its size or larger than the file: the ten entry points must read the
/// same file, and a save after a read from memory and after a stream read must write the same bytes.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Riff")]
public sealed class RiffWalkAgreementTests
{
	static readonly string[] Chunks = ["fmt ", "data", "LIST", "junk"];

	// The declared size: one byte below the chunk's true size, past its bytes by one and by a thousand, then past
	// int.MaxValue.
	static readonly string[] Sizes = ["below", "+1", "+1000", "0x7FFFFFFF", "0x80000000", "0xFFFFFFFF"];

	// The RIFF size: the form's true length, the placeholder a streamed writer leaves, 0, 4 (the form type alone), half
	// the form, and a thousand bytes past the file.
	static readonly string[] Forms = ["exact", "placeholder", "0", "4", "half", "larger"];

	static readonly bool[] Booleans = [false, true];

	public static IEnumerable<object[]> Rows () =>
		from chunk in Chunks
		from last in Booleans
		from size in Sizes
		from trailing in Booleans
		from form in Forms
		select new object[] { chunk, last, size, trailing, form };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void OversizedChunk_ReadsTheSameOnEveryEntryPoint (string chunk, bool last, string size, bool trailing, string form)
	{
		var bytes = Wave (chunk, last, size, trailing, form);

		var reads = EntryAgreement.ReadEverywhere (bytes, Name, FormatSpan, FormatPath);

		EntryAgreement.AssertAgree (reads, "read");
	}

	// A save after a read from memory (WavFile.ReadFromFile reads the bytes) and after a stream read (MediaFile.Read of
	// a path) writes the same file, or both end the same way.
	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void OversizedChunk_SavesTheSameFromEveryRead (string chunk, bool last, string size, bool trailing, string form)
	{
		var bytes = Wave (chunk, last, size, trailing, form);

		var fromMemory = Save (bytes, files => WavFile.ReadFromFile (Name, files).File);
		var fromStream = Save (bytes, files => MediaFile.Read (Name, files).File as WavFile);

		Assert.AreEqual (fromMemory, fromStream);
	}

	// The rule itself, not only agreement: bytes after the form are not samples (a data size of 0xFFFFFFFF, last, with
	// 128 bytes after the form reads 1 s, its 8,000 bytes), and a chunk past the form's end is not read (a RIFF size that
	// ends before the LIST leaves no title).
	[TestMethod]
	public void FormEnd_BoundsTheChunks ()
	{
		var trailing = Wave ("data", last: true, "0xFFFFFFFF", trailing: true, "exact");
		var listOutside = Wave ("LIST", last: true, "+1", trailing: false, "exact");
		BinaryPrimitives.WriteUInt32LittleEndian (listOutside.AsSpan (4), (uint)(listOutside.Length - 8 - 8 - 22));

		foreach (var read in EntryAgreement.ReadEverywhere (trailing, Name, FormatSpan, FormatPath))
			Assert.EndsWith (": 10000000/8000/1/Title", read);
		foreach (var read in EntryAgreement.ReadEverywhere (listOutside, Name, FormatSpan, FormatPath))
			Assert.EndsWith (": 10000000/8000/1/", read);
	}

	const string Name = "/clip.wav";

	static IMediaFile? FormatSpan (byte[] bytes) => WavFile.Read (bytes).File;

	static IMediaFile? FormatPath (string path, MockFileSystem files) => WavFile.ReadFromFile (path, files).File;

	// The outcome of retitling the file a read gives and saving it over its source: the bytes written, or how it ended.
	static string Save (byte[] bytes, Func<MockFileSystem, WavFile?> read)
	{
		var files = new MockFileSystem ();
		files.AddFile (Name, bytes);
		try {
			if (read (files) is not { } wav)
				return "unreadable";
			wav.InfoTag = new RiffInfoTag { Title = "Saved" };
			var saved = wav.SaveToFile (Name, files);
			return saved.IsSuccess ? Convert.ToHexString (files.ReadAllBytes (Name)) : "failed";
		} catch (Exception ex) when (ex is not AssertFailedException) {
			return "threw " + ex.GetType ().Name;
		}
	}

	// fmt (8 kHz mono 8-bit, 8,000 bytes a second), data (8,000 bytes), LIST INFO with a title, and a chunk no reader
	// knows. The chunk under test goes last or stays in the middle; then its size and the form's size are set.
	internal static byte[] Wave (string target, bool last, string size, bool trailing, string form)
	{
		var order = new List<string> { "fmt ", "data", "LIST", "junk" };
		order.Remove (target);
		if (last)
			order.Add (target);
		else
			order.Insert (1, target);

		var trueSize = Payload (target).Length;
		var declared = size switch {
			"below" => (uint)(trueSize - 1),
			"+1" => (uint)(trueSize + 1),
			"+1000" => (uint)(trueSize + 1000),
			_ => Convert.ToUInt32 (size, 16),
		};
		var chunks = order.Select (id => TestBuilders.Riff.Chunk (id, Payload (id), id == target ? declared : null)).ToArray ();

		var formLength = 4 + chunks.Sum (chunk => chunk.Length);
		var formSize = form switch {
			"placeholder" => uint.MaxValue,
			"0" => 0u,
			"4" => 4u,
			"half" => (uint)(formLength / 2),
			"larger" => (uint)(formLength + 1000),
			_ => (uint)formLength,
		};
		byte[] riff = TestBuilders.Riff.FormDeclaring ("WAVE", formSize, chunks);
		return trailing ? [.. riff, .. Enumerable.Repeat ((byte)0x33, 128)] : riff;
	}

	static byte[] Payload (string id) => id switch {
		"fmt " => TestBuilders.Wav.FmtPayload (channels: 1, sampleRate: 8000, bitsPerSample: 8),
		"data" => [.. Enumerable.Range (0, 8000).Select (i => (byte)(i * 7))],
		"LIST" => TestBuilders.Riff.InfoData (("INAM", "Title")),
		_ => [.. Enumerable.Repeat ((byte)0x5A, 10)],
	};
}
