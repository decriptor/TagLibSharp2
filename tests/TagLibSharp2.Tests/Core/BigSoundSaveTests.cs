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
/// Review 4's B1: an AIFF file whose sound does not fit in an <c>int</c> (big.aif, 2,281,701,444 bytes) was read with
/// that SSND left in the file but not recorded, so a save wrote it as an empty chunk and reported success; over the
/// source, the file was destroyed. A save of a sound chunk the read left in the file now copies it from the source,
/// whatever its size. The sweep covers every format whose stream read leaves the sound in the file: WAV, AIFF, DSF and
/// DSDIFF, each with a sound chunk of 0x88000000 bytes, read from a path, given a new title and saved to a path and over
/// the source, sync and async: each keeps the source's sound byte for byte after the same chunk header, in a file that
/// reads as the edited file did. WAV refused a save of sample data past what an array holds; its streamed save now
/// copies the data chunk too (#203). WAV and AIFF, whose container size is 32 bits, also save an odd sound chunk with
/// its pad and a chunk after it, and a container of 0xFFFFFFFE whole, and fail a save past 32 bits and write nothing.
/// The files are <see cref="SparseFile"/>s: the sound is a run that costs no memory, and the saved run is checked as it
/// streams.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class BigSoundSaveTests
{
	const long Sound = 0x88000000;

	static readonly string[] Formats = [".wav", ".aif", ".dsf", ".dff"];

	// The formats whose container size is 32 bits.
	static readonly string[] Containers = [".wav", ".aif"];

	// The reads that leave the sound in the file and keep the path to copy it from. A format's own ReadFromFile reads
	// the whole file into memory and cannot open a file this size; a SkipPictures read refuses every save.
	static readonly string[] Reads = ["path", "async-path"];

	static readonly string[] Saves = ["sync-path", "async-path", "sync-source", "async-source"];

	public static IEnumerable<object[]> Rows () =>
		from format in Formats
		from read in Reads
		from save in Saves
		select new object[] { format, read, save };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task SoundPastInt_IsCopiedFromTheSource (string format, string read, string save)
	{
		var files = new SparseFileSystem ();
		var (source, target) = Paths (format, save);
		var file = Big (format, Sound);
		files.Add (source, file);
		var media = Open (read, source, files);
		Retitle (media, "New");
		var expected = EntryAgreement.Describe (media);

		var result = await SpanSaveKit.SavePath (media, target, save.StartsWith ("sync", StringComparison.Ordinal), files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.Get (target);
		CollectionAssert.AreEqual (file.Head[^12..], written.Head[^12..], "the sound chunk's header, then its sound");
		Assert.AreEqual (Sound, written.RunLength, "the source's sound, byte for byte");
		Assert.AreEqual (expected, EntryAgreement.Describe (Open ("path", target, files)), "the saved file");
	}

	public static IEnumerable<object[]> ContainerRows () =>
		from format in Containers
		from read in Reads
		from save in Saves
		select new object[] { format, read, save };

	// Review 5's big-mid-odd.aif and its WAV twin: a sound chunk of an odd size, with its pad byte, and a chunk after it
	// that a save keeps as it is (AIFF's APPL, an unknown WAV chunk; a new title goes into the ID3 tag).
	[TestMethod]
	[DynamicData (nameof (ContainerRows))]
	public async Task OddSoundNotLast_IsCopiedFromTheSource (string format, string read, string save)
	{
		const long OddSound = Sound + 1;
		var files = new SparseFileSystem ();
		var (source, target) = Paths (format, save);
		var file = Big (format, OddSound, true);
		files.Add (source, file);
		var media = Open (read, source, files);
		Retitle (media, "New");
		var expected = EntryAgreement.Describe (media);

		var result = await SpanSaveKit.SavePath (media, target, save.StartsWith ("sync", StringComparison.Ordinal), files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.Get (target);
		CollectionAssert.AreEqual (file.Head[^12..], written.Head[^12..], "the sound chunk's header, then its sound");
		Assert.AreEqual (OddSound, written.RunLength, "the source's sound, byte for byte");
		Assert.AreEqual (0, written.Tail[0], "the pad byte");
		Assert.IsGreaterThanOrEqualTo (0, written.Tail.AsSpan ().IndexOf (file.Tail.AsSpan (1)), "the chunk after the sound");
		Assert.AreEqual (expected, EntryAgreement.Describe (Open ("path", target, files)), "the saved file");
	}

	public static IEnumerable<object[]> ContainerOnlyRows () => Containers.Select (format => new object[] { format });

	// Review 5's near4g.aif and its WAV twin: a FORM or RIFF size of 0xFFFFFFFE, the largest that is not the streamed
	// writer's placeholder, saved as it is: every byte of the 4 GB sound is copied.
	[TestMethod]
	[DynamicData (nameof (ContainerOnlyRows))]
	public async Task ContainerOfFourGigabytesLessOne_SavesWhole (string format)
	{
		var files = new SparseFileSystem ();
		var headLength = Big (format, 0).Head.Length;
		var sound = 0xFFFFFFFEL + 8 - headLength;
		var file = Big (format, sound);
		Assert.AreEqual (0xFFFFFFFEL + 8, file.Length, "the container size");
		files.Add ("/big" + format, file);
		var media = Open ("path", "/big" + format, files);

		var result = await SpanSaveKit.SavePath (media, "/out" + format, sync: true, files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.Get ("/out" + format);
		CollectionAssert.AreEqual (file.Head, written.Head, "the header");
		Assert.AreEqual (sound, written.RunLength, "the source's sound, byte for byte");
		Assert.IsEmpty (written.Tail);
	}

	// A save whose FORM or RIFF size would pass 32 bits fails and writes nothing. The source's size is 4 GB less 18
	// bytes, and a new title adds an ID3 chunk.
	[TestMethod]
	[DynamicData (nameof (ContainerRows))]
	public async Task ContainerPast32Bits_FailsAndWritesNothing (string format, string read, string save)
	{
		var files = new SparseFileSystem ();
		var (source, target) = Paths (format, save);
		var headLength = Big (format, 0).Head.Length;
		var file = Big (format, uint.MaxValue - 17L - (headLength - 8));
		Assert.AreEqual (uint.MaxValue - 17L + 8, file.Length, "the source's container size");
		files.Add (source, file);
		var media = Open (read, source, files);
		Retitle (media, "A title the container has no room for");

		var result = await SpanSaveKit.SavePath (media, target, save.StartsWith ("sync", StringComparison.Ordinal), files);

		Assert.AreEqual (format == ".wav" ? "Cannot save a WAV file larger than its 32-bit RIFF size." : "Cannot save an AIFF file larger than its 32-bit FORM size.", result.Error);
		Assert.AreSame (file, files.Get (source));
		if (target != source)
			Assert.IsFalse (files.FileExists (target));
	}

	static (string Source, string Target) Paths (string format, string save) =>
		("/big" + format, save.EndsWith ("source", StringComparison.Ordinal) ? "/big" + format : "/out" + format);

	static IMediaFile Open (string read, string path, SparseFileSystem files)
	{
		var result = read == "async-path" ? MediaFile.ReadAsync (path, files).GetAwaiter ().GetResult () : MediaFile.Read (path, files);
		Assert.IsTrue (result.IsSuccess, read + ": " + result.Error);
		return (IMediaFile)result.File!;
	}

	static void Retitle (IMediaFile file, string title)
	{
		if (file is AiffFile aiff)
			aiff.Title = title;
		else if (file is WavFile wav)
			(wav.Id3v2Tag ??= new Id3v2Tag ()).Title = title;
		else
			SpanSaveKit.Retitle (file, title);
	}

	// A built file whose sound chunk is made to declare <paramref name="sound"/> bytes, which are the run, with the
	// chunk's header last in the head; the container's sizes follow.
	// With chunkAfter, a chunk follows the sound chunk, after its pad byte when the sound is odd.
	static SparseFile Big (string format, long sound, bool chunkAfter = false) => format switch {
		".wav" => Wav (sound, chunkAfter),
		".aif" => Aiff (sound, chunkAfter),
		".dsf" => Dsf (sound),
		_ => Dff (sound),
	};

	static SparseFile Wav (long sound, bool chunkAfter)
	{
		var head = TestBuilders.Wav.CreateMinimal (soundBytes: 0);
		BinaryPrimitives.WriteUInt32LittleEndian (head.AsSpan (head.Length - 4), (uint)sound);
		byte[] tail = chunkAfter ? [.. new byte[sound & 1], .. "odd!\u0004\0\0\0abcd"u8] : [];
		BinaryPrimitives.WriteUInt32LittleEndian (head.AsSpan (4), (uint)(head.Length - 8 + sound + tail.Length));
		return new SparseFile (head, sound, tail);
	}

	// COMM's frames (stereo, 16 bits), so the duration comes from the sound; the SSND holds its offset and block size,
	// then the sound.
	static SparseFile Aiff (long sound, bool chunkAfter)
	{
		var head = TestBuilders.Aiff.CreateMinimal (soundBytes: 0);
		BinaryPrimitives.WriteUInt32BigEndian (head.AsSpan (head.AsSpan ().IndexOf ("COMM"u8) + 10), (uint)(sound / 4));
		BinaryPrimitives.WriteUInt32BigEndian (head.AsSpan (head.AsSpan ().IndexOf ("SSND"u8) + 4), (uint)(8 + sound));
		byte[] tail = chunkAfter ? [.. new byte[sound & 1], .. "APPL\0\0\0\u0004odd!"u8] : [];
		BinaryPrimitives.WriteUInt32BigEndian (head.AsSpan (4), (uint)(head.Length - 8 + sound + tail.Length));
		return new SparseFile (head, sound, tail);
	}

	static SparseFile Dsf (long sound)
	{
		var built = TestBuilders.Dsf.CreateMinimal ();
		var data = built.AsSpan ().IndexOf ("data"u8);
		var head = built.AsSpan (0, data + 12).ToArray ();
		BinaryPrimitives.WriteUInt64LittleEndian (head.AsSpan (data + 4), (ulong)(12 + sound));
		BinaryPrimitives.WriteUInt64LittleEndian (head.AsSpan (12), (ulong)(head.Length + sound));
		return new SparseFile (head, sound, []);
	}

	// The DSD chunk is the last "DSD " (the form type and PROP's CMPR say it too); its sound is 0x69 bytes.
	static SparseFile Dff (long sound)
	{
		var built = TestBuilders.Dff.CreateMinimal ();
		var dsd = built.AsSpan ().LastIndexOf ("DSD "u8);
		var head = built.AsSpan (0, dsd + 12).ToArray ();
		BinaryPrimitives.WriteUInt64BigEndian (head.AsSpan (dsd + 4), (ulong)sound);
		BinaryPrimitives.WriteUInt64BigEndian (head.AsSpan (4), (ulong)(head.Length + sound - 12));
		return new SparseFile (head, sound, []);
	}
}
