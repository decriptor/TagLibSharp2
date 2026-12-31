// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Riff;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Riff")]
public class WavFileSavePreservationTests
{
	const int LoudnessOffset = 412;
	const int LoudnessSize = 10;

	// A data chunk of size 0xFFFFFFFF, as a streamed writer leaves it, holds the samples to the end of the file. The read
	// of bytes in memory used to drop the chunk at a size past int.MaxValue, and these saves were refused so as not to
	// write a file without its samples; the chunk is now kept, as a stream read keeps it, and a save writes the samples
	// present with their size (#192).
	[TestMethod]
	public void SaveToFile_DataChunkSizeSentinel_KeepsTheSamples ()
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithDataChunkSize (0xFFFFFFFF));
		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.InfoTag = new RiffInfoTag { Title = "Retitled" };

		var save = read.File.SaveToFile ("/clip.wav", fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		AssertKeepsTheSamples (fs.ReadAllBytes ("/clip.wav"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_DataChunkSizeSentinel_KeepsTheSamples ()
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithDataChunkSize (0xFFFFFFFF));
		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.InfoTag = new RiffInfoTag { Title = "Retitled" };

		var save = await read.File.SaveToFileAsync ("/clip.wav", fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		AssertKeepsTheSamples (fs.ReadAllBytes ("/clip.wav"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_BackToSource_DataChunkSizeSentinel_KeepsTheSamples ()
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithDataChunkSize (0xFFFFFFFF));
		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.InfoTag = new RiffInfoTag { Title = "Retitled" };

		var save = await read.File.SaveToFileAsync (fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		AssertKeepsTheSamples (fs.ReadAllBytes ("/clip.wav"));
	}

	[TestMethod]
	public void Render_DataChunkSizeSentinel_KeepsTheSamples ()
	{
		var read = WavFile.Read (CreateWaveWithDataChunkSize (0xFFFFFFFF));
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNull (read.File!.InfoTag);
		read.File.InfoTag = new RiffInfoTag { Title = "Retitled" };

		AssertKeepsTheSamples (read.File.Render ().ToArray ());
	}

	// The four sample bytes of CreateWaveWithDataChunkSize, in a data chunk of their size, and the new title.
	static void AssertKeepsTheSamples (byte[] saved)
	{
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (saved), out var riff));
		var data = riff.GetChunk ("data");
		Assert.IsTrue (data.HasValue, "the data chunk was dropped");
		Assert.AreEqual (4u, data.Value.DataSize);
		CollectionAssert.AreEqual (new byte[] { 0x11, 0x22, 0x33, 0x44 }, data.Value.Data.ToArray ());
		Assert.AreEqual ("Retitled", WavFile.Read (saved).File?.InfoTag?.Title);
	}

	[TestMethod]
	public void SaveToFile_ContainerSizeEndsBeforeData_LeavesTrailingBytes ()
	{
		var original = CreateWaveWhoseContainerEndsBeforeData ();
		AssertSaveLeavesBytes (original, (file, fs) => file.SaveToFile ("/clip.wav", fs));
	}

	[TestMethod]
	public async Task SaveToFileAsync_ContainerSizeEndsBeforeData_LeavesTrailingBytes ()
	{
		var original = CreateWaveWhoseContainerEndsBeforeData ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", original);

		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);

		var save = await read.File!.SaveToFileAsync ("/clip.wav", fs);
		AssertMissingDataSaveFailed (original, fs.ReadAllBytes ("/clip.wav"), save);
	}

	[TestMethod]
	public void SaveToFile_ShortBextAndOpaqueId3_SurviveTitleSave ()
	{
		var bext = "shortbex"u8.ToArray ();
		var id3 = "opaque-id3!!"u8.ToArray ();
		var original = CreateWaveWithChunks (
			("bext", bext),
			("id3 ", id3));

		var saved = SaveWithTitle (original);
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (saved), out var riff));

		var savedBext = riff.GetChunk ("bext");
		var savedId3 = riff.GetChunk ("id3 ");
		Assert.IsTrue (savedBext.HasValue, "short bext was dropped");
		Assert.IsTrue (savedId3.HasValue, "opaque id3 payload was dropped");
		CollectionAssert.AreEqual (bext, savedBext.Value.Data.ToArray ());
		CollectionAssert.AreEqual (id3, savedId3.Value.Data.ToArray ());

		var roundTrip = WavFile.Read (saved).File;
		Assert.AreEqual ("Retitled", roundTrip?.InfoTag?.Title);
		Assert.IsNull (roundTrip?.BextTag);
		Assert.IsNull (roundTrip?.Id3v2Tag);
	}

	[TestMethod]
	public void SaveToFile_ParsedBextLoudness_SurvivesTitleSave ()
	{
		var bext = CreateBextWithLoudness ();
		var original = CreateWaveWithChunks (("bext", bext));

		var saved = SaveWithTitle (original);
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (saved), out var riff));

		var savedBext = riff.GetChunk ("bext");
		Assert.IsTrue (savedBext.HasValue, "parsed bext was dropped");
		CollectionAssert.AreEqual (bext, savedBext.Value.Data.ToArray ());
		Assert.AreEqual ("Retitled", WavFile.Read (saved).File?.InfoTag?.Title);
	}

	[TestMethod]
	public void SaveToFile_ClearingParsedId3AndBext_RemovesThoseChunks ()
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithChunks (("bext", CreateBextWithLoudness ())));

		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.InfoTag = new RiffInfoTag { Title = "InfoOld" };
		read.File.Id3v2Tag = new Id3v2Tag { Title = "Id3Old" };
		var written = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (written.IsSuccess, written.Error);

		var again = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("Id3Old", again.File!.Title);
		Assert.IsNotNull (again.File.Id3v2Tag);
		Assert.IsNotNull (again.File.BextTag);

		again.File.InfoTag!.Title = "InfoNew";
		again.File.Id3v2Tag = null;
		again.File.BextTag = null;
		var cleared = again.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (cleared.IsSuccess, cleared.Error);

		var roundTrip = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (roundTrip.IsSuccess, roundTrip.Error);
		Assert.AreEqual ("InfoNew", roundTrip.File!.Title);
		Assert.IsNull (roundTrip.File.Id3v2Tag);
		Assert.IsNull (roundTrip.File.BextTag);

		Assert.IsTrue (RiffFile.TryParse (new BinaryData (fs.ReadAllBytes ("/clip.wav")), out var riff));
		Assert.IsFalse (riff.GetChunk ("id3 ").HasValue, "cleared ID3 chunk was written back");
		Assert.IsFalse (riff.GetChunk ("bext").HasValue, "cleared bext chunk was written back");
	}

	[TestMethod]
	public void Render_EditedBextDescription_PreservesLoudnessBytes ()
	{
		var bext = CreateBextWithLoudness ();
		var wav = WavFile.Read (CreateWaveWithChunks (("bext", bext))).File;
		Assert.IsNotNull (wav?.BextTag);

		wav.BextTag.Description = "Changed description";
		var rendered = wav.Render ();
		Assert.IsTrue (RiffFile.TryParse (rendered, out var riff));

		var savedBext = riff.GetChunk ("bext");
		Assert.IsTrue (savedBext.HasValue);
		CollectionAssert.AreEqual (
			bext.AsSpan (LoudnessOffset, LoudnessSize).ToArray (),
			savedBext.Value.Data.Slice (LoudnessOffset, LoudnessSize).ToArray ());

		var roundTrip = WavFile.Read (rendered).File;
		Assert.AreEqual ("Changed description", roundTrip?.BextTag?.Description);
	}

	[TestMethod]
	public void SaveToFile_BextFromAnotherFile_RendersAssignedDescription ()
	{
		var otherBytes = CreateBextWithDescription ("FromOtherFile");
		var other = BextTag.Parse (new BinaryData (otherBytes));
		Assert.IsNotNull (other);
		Assert.IsTrue (other.MatchesSource (), "assigned tag matches its own source and must still be rendered");

		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithChunks (("bext", CreateBextWithLoudness ())));

		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("Broadcast", read.File!.BextTag?.Description);
		read.File.BextTag = other;

		var save = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);

		var roundTrip = WavFile.Read (fs.ReadAllBytes ("/clip.wav")).File;
		Assert.AreEqual ("FromOtherFile", roundTrip?.BextTag?.Description);
	}

	[TestMethod]
	public void SaveToFile_BextLatin1DescriptionWithoutHistoryCrlf_CopiesBytes ()
	{
		var bext = CreateBextWithLatin1DescriptionAndBareHistory ();
		Assert.AreEqual (0xE9, bext[3]);
		Assert.AreNotEqual ((byte)'\n', bext[^1]);
		Assert.AreNotEqual ((byte)'\r', bext[^1]);

		var saved = SaveWithTitle (CreateWaveWithChunks (("bext", bext)));
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (saved), out var riff));

		var savedBext = riff.GetChunk ("bext");
		Assert.IsTrue (savedBext.HasValue, "bext was dropped");
		CollectionAssert.AreEqual (bext, savedBext.Value.Data.ToArray ());
		Assert.AreEqual ("Retitled", WavFile.Read (saved).File?.InfoTag?.Title);
	}

	// EBU Tech 3285 v2 calls every bext text field ASCII ("ASCII string (maximum 256 characters)", "10 ASCII
	// characters", "Unrestricted ASCII characters"); this library reads a byte above 0x7F as its Latin-1 character. The
	// chunk below holds such a byte in each of the six text fields: 0xE9 in the names, 0xB7 between the items of the date
	// and the time ("The separator between the items can be anything").
	static byte[] CreateBextWithLatin1InEveryTextField ()
	{
		var bext = TestBuilders.Wav.BextPayload (
			[(byte)'C', (byte)'a', (byte)'f', 0xE9, (byte)' ', (byte)'s', (byte)'e', (byte)'t'],
			[(byte)'R', (byte)'e', (byte)'n', 0xE9, (byte)'e'],
			codingHistory: [(byte)'A', (byte)'=', (byte)'P', (byte)'C', (byte)'M', (byte)',', (byte)'T', (byte)'=', (byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'\r', (byte)'\n']);
		new byte[] { (byte)'R', 0xE9, (byte)'f', (byte)'-', (byte)'0', (byte)'7' }.CopyTo (bext, 288);
		new byte[] { (byte)'2', (byte)'0', (byte)'2', (byte)'4', 0xB7, (byte)'0', (byte)'5', 0xB7, (byte)'1', (byte)'7' }.CopyTo (bext, 320);
		new byte[] { (byte)'0', (byte)'9', 0xB7, (byte)'4', (byte)'1', 0xB7, (byte)'0', (byte)'3' }.CopyTo (bext, 330);
		return bext;
	}

	static byte[] SavedBext (WavFile wav, MockFileSystem fs)
	{
		var save = wav.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (fs.ReadAllBytes ("/clip.wav")), out var riff));
		return riff.GetChunk ("bext")!.Value.Data.ToArray ();
	}

	// Read from the path, which loads the samples, or from a stream, which leaves them for the save to copy.
	static WavFile ReadClip (byte[] bext, out MockFileSystem fs, bool fromStream = false)
	{
		fs = new MockFileSystem ();
		var clip = CreateWaveWithChunks (("bext", bext));
		fs.AddFile ("/clip.wav", clip);
		var read = fromStream ? WavFile.Read (new MemoryStream (clip, writable: false), "/clip.wav", fs) : WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("Caf\u00E9 set", read.File!.BextTag!.Description);
		return read.File;
	}

	// #386: the fields were read as Latin-1 and written as ASCII, so an edit of another field wrote each of these
	// bytes as '?'. Only the eight bytes of the time reference at 338, which is the edit, may differ.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void SaveToFile_BextTimeReferenceEdit_KeepsTheBytesOfEveryTextField (bool fromStream)
	{
		var bext = CreateBextWithLatin1InEveryTextField ();
		var wav = ReadClip (bext, out var fs, fromStream);

		wav.BextTag!.TimeReference = 0x0102030405060708;

		var expected = (byte[])bext.Clone ();
		new byte[] { 0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01 }.CopyTo (expected, 338);
		Assert.AreEqual (Convert.ToHexString (expected), Convert.ToHexString (SavedBext (wav, fs)));
	}

	// A field that is set is written in the encoding it is read in, one byte a character: U+00FF, the last one Latin-1
	// holds, is 0xFF and U+00E5 is 0xE5, and the fields that were not set keep their bytes.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void SaveToFile_BextTextSetToLatin1_WritesOneByteACharacter (bool fromStream)
	{
		var bext = CreateBextWithLatin1InEveryTextField ();
		var wav = ReadClip (bext, out var fs, fromStream);

		wav.BextTag!.Originator = "Zo\u00FF";
		wav.BextTag.CodingHistory = "A=PCM,T=\u00E5r";

		var expected = bext.AsSpan (0, 602).ToArray ().Concat (new byte[] { (byte)'A', (byte)'=', (byte)'P', (byte)'C', (byte)'M', (byte)',', (byte)'T', (byte)'=', 0xE5, (byte)'r', (byte)'\r', (byte)'\n' }).ToArray ();
		expected.AsSpan (256, 32).Clear ();
		new byte[] { (byte)'Z', (byte)'o', 0xFF }.CopyTo (expected, 256);
		Assert.AreEqual (Convert.ToHexString (expected), Convert.ToHexString (SavedBext (wav, fs)));
	}

	public static IEnumerable<object[]> BextTextFields ()
	{
		yield return ["Description", (Action<BextTag, string>)((tag, text) => tag.Description = text), 0, 256];
		yield return ["Originator", (Action<BextTag, string>)((tag, text) => tag.Originator = text), 256, 32];
		yield return ["OriginatorReference", (Action<BextTag, string>)((tag, text) => tag.OriginatorReference = text), 288, 32];
		yield return ["OriginationDate", (Action<BextTag, string>)((tag, text) => tag.OriginationDate = text), 320, 10];
		yield return ["OriginationTime", (Action<BextTag, string>)((tag, text) => tag.OriginationTime = text), 330, 8];
		yield return ["CodingHistory", (Action<BextTag, string>)((tag, text) => tag.CodingHistory = text), 602, int.MaxValue];
	}

	// A character past U+00FF, here U+0100, has no byte in a bext field. As for an ID3v1 field (Id3v1Tag.Latin1Refusal), the save
	// fails and names the field, the file is left as it was, and Render throws; it is not written as '?'.
	[TestMethod]
	[DynamicData (nameof (BextTextFields))]
	public async Task SaveToFile_BextTextLatin1CannotHold_IsRefused (string name, Action<BextTag, string> set, int offset, int size)
	{
		var original = CreateWaveWithChunks (("bext", CreateBextWithLatin1InEveryTextField ()));
		var wav = ReadClip (CreateBextWithLatin1InEveryTextField (), out var fs);
		var text = "Dvo\u0100\u00E1k";
		set (wav.BextTag!, text);
		var message = $"Cannot save the WAV file: its bext chunk stores Latin-1 text, and {name} ('{text}') has a character Latin-1 cannot hold.";

		var save = wav.SaveToFile ("/clip.wav", fs);
		Assert.IsFalse (save.IsSuccess);
		Assert.AreEqual (message, save.Error);
		var saveAsync = await wav.SaveToFileAsync ("/clip.wav", fs);
		Assert.IsFalse (saveAsync.IsSuccess);
		Assert.AreEqual (message, saveAsync.Error);
		var saveOver = wav.SaveToFile (fs);
		Assert.AreEqual (message, saveOver.Error);
		var saveOverAsync = await wav.SaveToFileAsync (fs);
		Assert.AreEqual (message, saveOverAsync.Error);
		CollectionAssert.AreEqual (original, fs.ReadAllBytes ("/clip.wav"));
		Assert.AreEqual (message, Assert.ThrowsExactly<InvalidOperationException> (() => wav.Render ()).Message);

		// The last character the field writes is refused. The first it does not write is cut off, as any text past the
		// field's size was and is, so it cannot become '?' and the save succeeds.
		if (size == int.MaxValue)
			return;
		set (wav.BextTag!, new string ('x', size - 1) + "\u0100");
		Assert.IsFalse (wav.SaveToFile ("/clip.wav", fs).IsSuccess);
		set (wav.BextTag!, new string ('x', size) + "\u0100");
		var expected = CreateBextWithLatin1InEveryTextField ();
		expected.AsSpan (offset, size).Fill ((byte)'x');
		Assert.AreEqual (Convert.ToHexString (expected), Convert.ToHexString (SavedBext (wav, fs)));
	}

	[TestMethod]
	public void Read_ChunkSizeNearIntMax_DoesNotThrow ()
	{
		AssertNearMaxChunkKept (sentinelContainer: false);
		AssertNearMaxChunkKept (sentinelContainer: true);
	}

	[TestMethod]
	public void Read_TruncatedDataChunk_KeepsPresentBytesAndSaves ()
	{
		const uint declared = 0x00100000;
		var original = CreateWaveWithDataChunkSize (declared);
		var read = WavFile.Read (original);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNotNull (read.File);

		// fmt is 8-bit mono at 8000 Hz, so duration is the four sample bytes, not ckSize.
		var present = TimeSpan.FromSeconds (4.0 / 8000);
		Assert.AreEqual (present, read.File.Properties.Duration);
		Assert.AreNotEqual (TimeSpan.FromSeconds ((double)declared / 8000), read.File.Properties.Duration);

		Assert.IsTrue (RiffFile.TryParse (new BinaryData (original), out var riff));
		Assert.IsNotNull (riff.GetChunk ("fmt "));
		var data = riff.GetChunk ("data");
		Assert.IsTrue (data.HasValue, "truncated data chunk was dropped");
		Assert.AreEqual (4, data.Value.Data.Length);

		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", original);
		var fromFile = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (fromFile.IsSuccess, fromFile.Error);
		var save = fromFile.File!.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);
	}

	[TestMethod]
	public void SaveToFile_TruncatedDataChunk_WritesRenderedRiffSize ()
	{
		const uint declared = 0x00100000;
		var original = CreateWaveWithDataChunkSize (declared);
		var read = WavFile.Read (original);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNotNull (read.File);
		read.File.InfoTag = new RiffInfoTag { Title = "Retitled" };

		var rendered = read.File.Render ();
		Assert.IsTrue (rendered.Length < declared, $"render allocated or wrote the declared data size ({rendered.Length})");
		Assert.AreEqual ((uint)(rendered.Length - 8), rendered.ToUInt32LE (4));

		Assert.IsTrue (RiffFile.TryParse (rendered, out var riff));
		var data = riff.GetChunk ("data");
		Assert.IsTrue (data.HasValue);
		Assert.AreEqual (4u, data.Value.DataSize);
		CollectionAssert.AreEqual (new byte[] { 0x11, 0x22, 0x33, 0x44 }, data.Value.Data.ToArray ());
		Assert.AreEqual ("Retitled", WavFile.Read (rendered).File?.InfoTag?.Title);
	}

	[TestMethod]
	public void Read_ChunkSize7FFFFFF0_DoesNotThrow ()
	{
		AssertNearMaxChunkKept (sentinelContainer: false);
	}

	[TestMethod]
	public void SaveToFile_TwoJunkChunks_BothSurvive ()
	{
		var first = new byte[] { 0x11, 0x22 };
		var second = new byte[] { 0x33, 0x44, 0x55 };
		var saved = SaveWithTitle (CreateWaveWithChunks (("JUNK", first), ("JUNK", second)));
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (saved), out var riff));

		var junks = new List<RiffChunk> ();
		foreach (var chunk in riff.GetChunks ("JUNK"))
			junks.Add (chunk);

		Assert.AreEqual (2, junks.Count, "duplicate JUNK was collapsed");
		CollectionAssert.AreEqual (first, junks[0].Data.ToArray ());
		CollectionAssert.AreEqual (second, junks[1].Data.ToArray ());
		Assert.IsNotNull (riff.GetChunk ("data"), "the parsed data chunk must still count");
	}

	[TestMethod]
	public void SaveToFile_ClearedVersion0Umid_DoesNotRestoreSourceBytes ()
	{
		var bext = CreateBextWithUmidBytes (version: 0);
		var sourceVersion = bext[346] | (bext[347] << 8);
		Assert.IsTrue (sourceVersion < 1, "source version word at offset 346 must be < 1");
		var oldUmid = bext.AsSpan (348, 64).ToArray ();

		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithChunks (("bext", bext)));
		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNull (read.File!.BextTag?.Umid);

		read.File.BextTag!.Umid = null;
		read.File.InfoTag = new RiffInfoTag { Title = "Retitled" };
		var save = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);

		Assert.IsTrue (RiffFile.TryParse (new BinaryData (fs.ReadAllBytes ("/clip.wav")), out var riff));
		var saved = riff.GetChunk ("bext");
		Assert.IsTrue (saved.HasValue);
		CollectionAssert.AreNotEqual (oldUmid, saved.Value.Data.Slice (348, 64).ToArray ());
		CollectionAssert.AreEqual (new byte[64], saved.Value.Data.Slice (348, 64).ToArray ());
	}

	[TestMethod]
	public void SaveToFile_ClearedVersion1Umid_DoesNotWriteOldUmid ()
	{
		var bext = CreateBextWithUmidBytes (version: 1);
		var oldUmid = bext.AsSpan (348, 64).ToArray ();

		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithChunks (("bext", bext)));
		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNotNull (read.File!.BextTag?.Umid);

		read.File.BextTag.Umid = null;
		var save = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);

		Assert.IsTrue (RiffFile.TryParse (new BinaryData (fs.ReadAllBytes ("/clip.wav")), out var riff));
		var saved = riff.GetChunk ("bext");
		Assert.IsTrue (saved.HasValue);
		CollectionAssert.AreNotEqual (oldUmid, saved.Value.Data.Slice (348, 64).ToArray ());
		CollectionAssert.AreEqual (new byte[64], saved.Value.Data.Slice (348, 64).ToArray ());
	}

	[TestMethod]
	public void SaveToFile_ClearingZeroUmid_StillCopiesOriginalBextBytes ()
	{
		var bext = CreateBextWithLatin1DescriptionAndBareHistory ();
		bext[346] = 1;
		for (var i = 0; i < 64; i++)
			Assert.AreEqual (0, bext[348 + i], "UMID bytes 348-411 must already be zero");

		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithChunks (("bext", bext)));
		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNull (read.File!.BextTag?.Umid);

		read.File.BextTag!.Umid = null;
		read.File.InfoTag = new RiffInfoTag { Title = "Retitled" };
		var save = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);

		Assert.IsTrue (RiffFile.TryParse (new BinaryData (fs.ReadAllBytes ("/clip.wav")), out var riff));
		var saved = riff.GetChunk ("bext");
		Assert.IsTrue (saved.HasValue, "bext was dropped");
		CollectionAssert.AreEqual (bext, saved.Value.Data.ToArray ());
		Assert.AreEqual ("Retitled", WavFile.Read (fs.ReadAllBytes ("/clip.wav")).File?.InfoTag?.Title);
	}

	[TestMethod]
	public void SaveToFile_SecondInfoList_IsNotCopiedWhenOwnedInfoIsRewritten ()
	{
		var first = TestBuilders.Riff.InfoData (("INAM", "First"));
		var second = TestBuilders.Riff.InfoData (("INAM", "SecondKeep"));
		var adtl = CreateAdtlPayload ();
		var saved = SaveWithTitle (CreateWaveWithChunks (
			("LIST", first),
			("LIST", second),
			("LIST", adtl)));

		var content = new BinaryData (saved).ToStringLatin1 ();
		Assert.IsTrue (content.Contains ("Retitled"), "owned INFO list was not rewritten");
		Assert.IsFalse (content.Contains ("SecondKeep"), "second LIST INFO was copied");
		Assert.IsFalse (content.Contains ("First"), "owned INFO list was copied and rewritten");
		Assert.IsTrue (content.Contains ("cue-labels"), "non-INFO LIST was dropped");
		Assert.AreEqual (1, CountInfoLists (saved));
	}

	[TestMethod]
	public void SaveToFile_EditTitle_WithSecondInfoList_KeepsNewTitle ()
	{
		var first = TestBuilders.Riff.InfoData (("INAM", "OldTitle"), ("IART", "KeptArtist"));
		var second = TestBuilders.Riff.InfoData (("INAM", "StaleTitle"), ("ICMT", "FilledComment"));
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithChunks (("LIST", first), ("LIST", second)));

		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("StaleTitle", read.File!.InfoTag?.Title);
		Assert.AreEqual ("KeptArtist", read.File.InfoTag?.Artist);

		read.File.InfoTag!.Title = "NewTitle";
		var save = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);

		var roundTrip = WavFile.Read (fs.ReadAllBytes ("/clip.wav")).File;
		Assert.AreEqual ("NewTitle", roundTrip?.InfoTag?.Title);
		Assert.AreEqual ("KeptArtist", roundTrip?.InfoTag?.Artist);
		Assert.AreEqual ("FilledComment", roundTrip?.InfoTag?.Comment);
		Assert.AreEqual (1, CountInfoLists (fs.ReadAllBytes ("/clip.wav")));
	}

	[TestMethod]
	public void SaveToFile_ClearingInfoTag_DropsEveryInfoList ()
	{
		var first = TestBuilders.Riff.InfoData (("INAM", "FirstTitle"));
		var second = TestBuilders.Riff.InfoData (("INAM", "StaleTitle"));
		var adtl = CreateAdtlPayload ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithChunks (
			("LIST", first),
			("LIST", second),
			("LIST", adtl)));

		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNotNull (read.File!.InfoTag);

		read.File.InfoTag = null;
		var save = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);

		var written = fs.ReadAllBytes ("/clip.wav");
		var roundTrip = WavFile.Read (written).File;
		Assert.IsNull (roundTrip?.InfoTag);
		var content = new BinaryData (written).ToStringLatin1 ();
		Assert.IsFalse (content.Contains ("StaleTitle"), "stale second LIST INFO was kept");
		Assert.IsFalse (content.Contains ("FirstTitle"));
		Assert.IsTrue (content.Contains ("cue-labels"), "non-INFO LIST was dropped");
		Assert.AreEqual (0, CountInfoLists (written));
	}

	[TestMethod]
	public void SaveToFile_NewEmptyBextAndId3_ReplaceUnparsedChunks ()
	{
		var bext = "shortbex"u8.ToArray ();
		var id3 = "opaque-id3!!"u8.ToArray ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", CreateWaveWithChunks (("bext", bext), ("id3 ", id3)));

		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNull (read.File!.BextTag);
		Assert.IsNull (read.File.Id3v2Tag);

		read.File.BextTag = new BextTag ();
		read.File.Id3v2Tag = new Id3v2Tag ();
		var save = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);

		Assert.IsTrue (RiffFile.TryParse (new BinaryData (fs.ReadAllBytes ("/clip.wav")), out var riff));
		Assert.IsFalse (riff.GetChunk ("bext").HasValue, "empty BextTag did not replace the unparsed chunk");
		Assert.IsFalse (riff.GetChunk ("id3 ").HasValue, "empty Id3v2Tag did not replace the unparsed chunk");
	}

	static void AssertNearMaxChunkKept (bool sentinelContainer)
	{
		var data = CreateWaveWithNearMaxChunk (sentinelContainer);
		var read = WavFile.Read (data);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNotNull (read.File);
		Assert.AreEqual (TimeSpan.FromSeconds (4.0 / 8000), read.File.Properties.Duration);

		Assert.IsTrue (RiffFile.TryParse (new BinaryData (data), out var riff));
		Assert.IsNotNull (riff.GetChunk ("fmt "));
		var audio = riff.GetChunk ("data");
		Assert.IsTrue (audio.HasValue, "data chunk was dropped");
		Assert.AreEqual (4, audio.Value.Data.Length);

		var junk = riff.GetChunk ("JUNK");
		Assert.IsTrue (junk.HasValue, sentinelContainer
			? "sentinel container dropped ckSize 0x7FFFFFF0"
			: "ckSize 0x7FFFFFF0 was dropped");
		Assert.AreEqual (0x7FFFFFF0u, junk.Value.DataSize);
		Assert.AreEqual (0, junk.Value.Data.Length, "declared ckSize was stored as sample bytes");

		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", data);
		var fromFile = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (fromFile.IsSuccess, fromFile.Error);
		var save = fromFile.File!.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);
		var written = fs.ReadAllBytes ("/clip.wav");
		Assert.IsTrue (written.Length < 1024, $"save wrote the declared size ({written.Length})");
		Assert.AreEqual ((uint)(written.Length - 8), new BinaryData (written).ToUInt32LE (4));
	}

	static void AssertSaveLeavesBytes (byte[] original, Func<WavFile, MockFileSystem, FileWriteResult> save)
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", original);

		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.InfoTag = new RiffInfoTag { Title = "Retitled" };

		var result = save (read.File, fs);
		AssertMissingDataSaveFailed (original, fs.ReadAllBytes ("/clip.wav"), result);
	}

	static void AssertMissingDataSaveFailed (byte[] original, byte[] written, FileWriteResult save)
	{
		Assert.IsFalse (
			save.IsSuccess,
			$"Save returned success and rewrote the file ({original.Length} -> {written.Length}).");
		CollectionAssert.AreEqual (original, written);
	}

	static byte[] SaveWithTitle (byte[] original)
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.wav", original);

		var read = WavFile.ReadFromFile ("/clip.wav", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNotNull (read.File);
		read.File.InfoTag = new RiffInfoTag { Title = "Retitled" };

		var save = read.File.SaveToFile ("/clip.wav", fs);
		Assert.IsTrue (save.IsSuccess, save.Error);
		return fs.ReadAllBytes ("/clip.wav");
	}

	static int CountInfoLists (byte[] wav)
	{
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (wav), out var riff));
		var count = 0;
		foreach (var chunk in riff.GetChunks ("LIST")) {
			if (chunk.Data.Length >= 4 && chunk.Data.Slice (0, 4).ToStringLatin1 () == "INFO")
				count++;
		}

		return count;
	}

	static byte[] CreateAdtlPayload ()
	{
		var payload = "adtlcue-labels"u8;
		return payload.ToArray ();
	}

	static byte[] Fmt () =>
		TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload (1, 1, 8000, 8));

	static byte[] Samples (uint? declaredSize = null) =>
		TestBuilders.Riff.Chunk ("data", [0x11, 0x22, 0x33, 0x44], declaredSize);

	static byte[] CreateBextWithLoudness ()
	{
		var loudness = new byte[LoudnessSize];
		for (var i = 0; i < LoudnessSize; i++)
			loudness[i] = (byte)(0xA1 + i);
		return TestBuilders.Wav.BextPayload ("Broadcast"u8, version: 2, loudness: loudness, firstReservedByte: 0x5A);
	}

	static byte[] CreateWaveWithDataChunkSize (uint dataSize) =>
		TestBuilders.Riff.Form ("WAVE", Fmt (), Samples (dataSize));

	static byte[] CreateWaveWhoseContainerEndsBeforeData () =>
		[.. TestBuilders.Riff.Form ("WAVE", Fmt ()), .. Samples ()];

	static byte[] CreateWaveWithChunks (params (string FourCc, byte[] Data)[] chunks) =>
		TestBuilders.Riff.Form ("WAVE", [Fmt (), Samples (), .. chunks.Select (c => TestBuilders.Riff.Chunk (c.FourCc, c.Data))]);

	static byte[] CreateBextWithDescription (string description) =>
		TestBuilders.Wav.BextPayload (System.Text.Encoding.ASCII.GetBytes (description), version: 1);

	static byte[] CreateBextWithLatin1DescriptionAndBareHistory () =>
		TestBuilders.Wav.BextPayload ([(byte)'C', (byte)'a', (byte)'f', 0xE9], codingHistory: "A=PCM,F=48000"u8);

	static byte[] CreateBextWithUmidBytes (byte version)
	{
		var umid = new byte[64];
		for (var i = 0; i < umid.Length; i++)
			umid[i] = (byte)(0xA0 + (i % 16));
		return TestBuilders.Wav.BextPayload ("Broadcast"u8, version: version, umid: umid);
	}

	// A JUNK chunk header that claims 0x7FFFFFF0 bytes and holds none; the form's size is the true one or the sentinel.
	static byte[] CreateWaveWithNearMaxChunk (bool sentinelContainer)
	{
		byte[][] chunks = [Fmt (), Samples (), TestBuilders.Riff.Chunk ("JUNK", [], declaredSize: 0x7FFFFFF0)];
		return sentinelContainer
			? TestBuilders.Riff.FormDeclaring ("WAVE", 0xFFFFFFFF, chunks)
			: TestBuilders.Riff.Form ("WAVE", chunks);
	}
}
