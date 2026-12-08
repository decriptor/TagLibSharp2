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
public class WavFileTests
{
	[TestMethod]
	public void Read_ValidWav_ReturnsWavFile ()
	{
		var result = WavFile.Read (TestBuilders.Wav.CreateMinimal ());

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File);
		Assert.IsTrue (result.File.IsValid);
	}

	[TestMethod]
	public void Read_InvalidData_ReturnsFailure ()
	{
		var result = WavFile.Read (new BinaryData ([1, 2, 3, 4, 5]));
		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
	}

	[TestMethod]
	public void TryRead_ValidWav_ReturnsTrueWithFile ()
	{
		Assert.IsTrue (WavFile.TryRead (TestBuilders.Wav.CreateMinimal (), out var wav));
		Assert.IsNotNull (wav);
		Assert.IsTrue (wav.IsValid);
	}

	[TestMethod]
	public void TryRead_InvalidData_ReturnsFalse ()
	{
		Assert.IsFalse (WavFile.TryRead (new BinaryData ([1, 2, 3, 4, 5]), out var wav));
		Assert.IsNull (wav);
	}

	[TestMethod]
	public void Read_ParsesAudioProperties ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;

		Assert.IsNotNull (wav?.Properties);
		Assert.AreEqual (44100, wav.Properties.SampleRate);
		Assert.AreEqual (2, wav.Properties.Channels);
		Assert.AreEqual (16, wav.Properties.BitsPerSample);
	}

	[TestMethod]
	public void Title_PrefersId3v2OverInfo ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;
		Assert.IsNotNull (wav);

		wav.InfoTag = new RiffInfoTag { Title = "Info Title" };
		wav.Id3v2Tag = new Id3v2Tag { Title = "ID3 Title" };

		Assert.AreEqual ("ID3 Title", wav.Title);
	}

	[TestMethod]
	public void Title_FallsBackToInfo ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;
		Assert.IsNotNull (wav);

		wav.InfoTag = new RiffInfoTag { Title = "Info Title" };

		Assert.AreEqual ("Info Title", wav.Title);
	}

	[TestMethod]
	public void Render_ProducesValidWav ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;
		Assert.IsNotNull (wav);

		var rendered = wav.Render ();

		Assert.AreEqual ((byte)'R', rendered[0]);
		Assert.AreEqual ((byte)'W', rendered[8]);
	}

	[TestMethod]
	public void Render_WithInfoTag_IncludesListChunk ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;
		Assert.IsNotNull (wav);

		wav.InfoTag = new RiffInfoTag { Title = "Test" };

		var rendered = wav.Render ();
		var roundTripped = WavFile.Read (rendered).File;

		Assert.IsNotNull (roundTripped?.InfoTag);
		Assert.AreEqual ("Test", roundTripped.InfoTag.Title);
	}

	[TestMethod]
	public void Render_WithId3v2Tag_IncludesId3Chunk ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;
		Assert.IsNotNull (wav);

		wav.Id3v2Tag = new Id3v2Tag { Title = "ID3 Title" };

		var rendered = wav.Render ();
		var roundTripped = WavFile.Read (rendered).File;

		Assert.IsNotNull (roundTripped?.Id3v2Tag);
		Assert.AreEqual ("ID3 Title", roundTripped.Id3v2Tag.Title);
	}

	[TestMethod]
	public void ReadFromFile_NonExistentFile_ReturnsFailure ()
	{
		var result = WavFile.ReadFromFile ("/nonexistent/path/file.wav");
		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_NonExistentFile_ReturnsFailure ()
	{
		var result = await WavFile.ReadFromFileAsync ("/nonexistent/path/file.wav");
		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public void SaveToFile_WithMockFileSystem_WritesData ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;
		Assert.IsNotNull (wav);

		var mockFs = new MockFileSystem ();
		var result = wav.SaveToFile ("/test/output.wav", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (mockFs.FileExists ("/test/output.wav"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_WithMockFileSystem_WritesData ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;
		Assert.IsNotNull (wav);

		var mockFs = new MockFileSystem ();
		var result = await wav.SaveToFileAsync ("/test/output.wav", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (mockFs.FileExists ("/test/output.wav"));
	}

	[TestMethod]
	public void Render_WithFactChunk_PreservesFactChunk ()
	{
		var wav = WavFile.Read (CreateWavWithFactChunk ()).File;
		Assert.IsNotNull (wav);

		// Modify a tag to force re-render
		wav.InfoTag = new RiffInfoTag { Title = "Modified" };

		var rendered = wav.Render ();
		var roundTripped = WavFile.Read (rendered).File;

		Assert.IsNotNull (roundTripped);
		// Verify fact chunk was preserved
		Assert.IsTrue (rendered.ToStringLatin1 ().Contains ("fact"));
	}

	[TestMethod]
	public void Render_WithCueChunk_PreservesCueChunk ()
	{
		var wav = WavFile.Read (CreateWavWithCueChunk ()).File;
		Assert.IsNotNull (wav);

		wav.InfoTag = new RiffInfoTag { Title = "Modified" };

		var rendered = wav.Render ();

		// Verify cue chunk was preserved
		Assert.IsTrue (rendered.ToStringLatin1 ().Contains ("cue "));
	}

	[TestMethod]
	public void Render_WithSmplChunk_PreservesSmplChunk ()
	{
		var wav = WavFile.Read (CreateWavWithSmplChunk ()).File;
		Assert.IsNotNull (wav);

		wav.Id3v2Tag = new Id3v2Tag { Title = "Modified" };

		var rendered = wav.Render ();

		// Verify smpl chunk was preserved
		Assert.IsTrue (rendered.ToStringLatin1 ().Contains ("smpl"));
	}

	[TestMethod]
	public void Render_WithMultipleUnknownChunks_PreservesAll ()
	{
		var wav = WavFile.Read (CreateWavWithMultipleUnknownChunks ()).File;
		Assert.IsNotNull (wav);

		wav.InfoTag = new RiffInfoTag { Artist = "New Artist" };

		var rendered = wav.Render ();
		var content = rendered.ToStringLatin1 ();

		// Verify all chunks were preserved
		Assert.IsTrue (content.Contains ("fact"));
		Assert.IsTrue (content.Contains ("cue "));
	}

	[TestMethod]
	public void Render_AdtlList_PreservesAdtlList ()
	{
		var wav = WavFile.Read (CreateWavWithAdtlList ()).File;
		Assert.IsNotNull (wav);

		var rendered = wav.Render ();

		AssertAdtlListPreserved (rendered);
	}

	[TestMethod]
	public void Render_AdtlList_PreservedWhenInfoTagRewritten ()
	{
		var wav = WavFile.Read (CreateWavWithAdtlList ()).File;
		Assert.IsNotNull (wav);

		wav.InfoTag = new RiffInfoTag { Title = "Rewritten" };

		var rendered = wav.Render ();
		AssertAdtlListPreserved (rendered);

		var roundTripped = WavFile.Read (rendered).File;
		Assert.AreEqual ("Rewritten", roundTripped?.InfoTag?.Title);
	}

	static void AssertAdtlListPreserved (BinaryData rendered)
	{
		Assert.IsTrue (RiffFile.TryParse (rendered, out var riff));

		var found = false;
		foreach (var chunk in riff.GetChunks ("LIST")) {
			if (chunk.Data.Length < 4 || chunk.Data.Slice (0, 4).ToStringLatin1 () != "adtl")
				continue;

			Assert.IsTrue (chunk.Data.ToStringLatin1 ().Contains ("cue-labels"));
			found = true;
		}

		Assert.IsTrue (found, "LIST adtl was dropped");
	}

	[TestMethod]
	[TestCategory ("BWF")]
	public void Read_WithBextChunk_ParsesBextTag ()
	{
		var wav = WavFile.Read (CreateWavWithBextChunk ()).File;

		Assert.IsNotNull (wav);
		Assert.IsNotNull (wav.BextTag);
		Assert.AreEqual ("Test Description", wav.BextTag.Description);
		Assert.AreEqual ("TestOriginator", wav.BextTag.Originator);
	}

	[TestMethod]
	[TestCategory ("BWF")]
	public void Render_WithBextTag_RoundTrips ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;
		Assert.IsNotNull (wav);

		wav.BextTag = new BextTag {
			Description = "Broadcast Description",
			Originator = "ProTools",
			OriginationDate = "2025-12-28",
			OriginationTime = "10:30:00",
			TimeReference = 48000
		};

		var rendered = wav.Render ();
		var roundTripped = WavFile.Read (rendered).File;

		Assert.IsNotNull (roundTripped?.BextTag);
		Assert.AreEqual ("Broadcast Description", roundTripped.BextTag.Description);
		Assert.AreEqual ("ProTools", roundTripped.BextTag.Originator);
		Assert.AreEqual ("2025-12-28", roundTripped.BextTag.OriginationDate);
		Assert.AreEqual (48000UL, roundTripped.BextTag.TimeReference);
	}

	[TestMethod]
	[TestCategory ("WAVEFORMATEXTENSIBLE")]
	public void Read_WithExtensibleFormat_ParsesExtendedProperties ()
	{
		var wav = WavFile.Read (CreateWavWithExtensibleFormat ()).File;

		Assert.IsNotNull (wav);
		Assert.IsNotNull (wav.ExtendedProperties);
		Assert.AreEqual (6, wav.ExtendedProperties.Value.Channels);
		Assert.AreEqual (WavSubFormat.Pcm, wav.ExtendedProperties.Value.SubFormat);
		Assert.AreEqual (0x3Fu, wav.ExtendedProperties.Value.ChannelMask);
	}

	[TestMethod]
	[TestCategory ("WAVEFORMATEXTENSIBLE")]
	public void Read_StandardFormat_NoExtendedProperties ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal ()).File;

		Assert.IsNotNull (wav);
		Assert.IsNull (wav.ExtendedProperties);
	}

	// RIFF, WAVE, a 16-bit stereo 44.1 kHz fmt chunk, the chunks under test and an empty data chunk. Each form's size
	// field is the one the fixture has always carried, true or not.
	static BinaryData CreateWavWithFactChunk () =>
		TestBuilders.Riff.FormDeclaring ("WAVE", 52,
			Fmt (),
			TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (88200)),
			EmptyData ());

	static BinaryData CreateWavWithCueChunk () =>
		TestBuilders.Riff.FormDeclaring ("WAVE", 72,
			Fmt (),
			TestBuilders.Riff.Chunk ("cue ", TestBuilders.Wav.CuePayload ((1, 0, "data", 0, 0, 44100))),
			EmptyData ());

	static BinaryData CreateWavWithSmplChunk () =>
		TestBuilders.Riff.FormDeclaring ("WAVE", 80,
			Fmt (),
			TestBuilders.Riff.Chunk ("smpl", TestBuilders.Wav.SmplPayload (samplePeriod: 22675, midiUnityNote: 60)),
			EmptyData ());

	static BinaryData CreateWavWithMultipleUnknownChunks () =>
		TestBuilders.Riff.FormDeclaring ("WAVE", 68,
			Fmt (),
			TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (88200)),
			TestBuilders.Riff.Chunk ("cue ", TestBuilders.Wav.CuePayload ()),
			EmptyData ());

	// A LIST whose data starts with "adtl", plus a cue-label payload; the form's size is the true one.
	static BinaryData CreateWavWithAdtlList () =>
		TestBuilders.Riff.Form ("WAVE",
			TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload (1, 1, 44100, 8)),
			TestBuilders.Riff.Chunk ("data", [0x01, 0x02, 0x03, 0x04]),
			TestBuilders.Riff.Chunk ("LIST", "adtlcue-labels"u8));

	static BinaryData CreateWavWithBextChunk () =>
		TestBuilders.Riff.Form ("WAVE",
			Fmt (),
			TestBuilders.Riff.Chunk ("bext", TestBuilders.Wav.BextPayload ("Test Description"u8, "TestOriginator"u8)),
			EmptyData ());

	// A 5.1 WAVE_FORMAT_EXTENSIBLE fmt chunk: FL|FR|FC|LFE|BL|BR, PCM.
	static BinaryData CreateWavWithExtensibleFormat () =>
		TestBuilders.Riff.Form ("WAVE",
			TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.ExtensiblePayload (6, 48000, 16, 16, 0x3F, WavSubFormat.Pcm)),
			EmptyData ());

	static byte[] Fmt () =>
		TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload ());

	static byte[] EmptyData () =>
		TestBuilders.Riff.Chunk ("data", []);
}
