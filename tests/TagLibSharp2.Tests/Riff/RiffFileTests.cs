// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;

namespace TagLibSharp2.Tests.Riff;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Riff")]
public class RiffFileTests
{
	static BinaryData CreateMinimalWavRiff () =>
		TestBuilders.Riff.Form ("WAVE");

	// The form declares 20 bytes (4 + 8 + 8) and the fmt chunk holds 4.
	static BinaryData CreateRiffWithFmtChunk () =>
		TestBuilders.Riff.FormDeclaring ("WAVE", 20, TestBuilders.Riff.Chunk ("fmt ", [0xEF, 0xBE, 0xAD, 0xDE]));

	[TestMethod]
	public void TryParse_ValidWaveFile_Succeeds ()
	{
		var data = CreateMinimalWavRiff ();
		var result = RiffFile.TryParse (data, out var file);

		Assert.IsTrue (result);
		Assert.IsTrue (file.IsValid);
		Assert.AreEqual ("WAVE", file.FormType);
	}

	[TestMethod]
	public void TryParse_TooShort_ReturnsFalse ()
	{
		var data = new BinaryData ([1, 2, 3, 4, 5, 6, 7, 8]);
		var result = RiffFile.TryParse (data, out _);
		Assert.IsFalse (result);
	}

	[TestMethod]
	public void TryParse_WrongMagic_ReturnsFalse ()
	{
		var data = new BinaryData ([
			(byte)'X', (byte)'X', (byte)'X', (byte)'X',
			0x04, 0x00, 0x00, 0x00,
			(byte)'W', (byte)'A', (byte)'V', (byte)'E'
		]);
		var result = RiffFile.TryParse (data, out _);
		Assert.IsFalse (result);
	}

	[TestMethod]
	public void TryParse_WithChunks_ParsesChunk ()
	{
		var data = CreateRiffWithFmtChunk ();
		Assert.IsTrue (RiffFile.TryParse (data, out var file));

		var chunk = file.GetChunk ("fmt ");
		Assert.IsNotNull (chunk);
		Assert.AreEqual ("fmt ", chunk.Value.FourCC);
	}

	[TestMethod]
	public void GetChunk_NonExistent_ReturnsNull ()
	{
		Assert.IsTrue (RiffFile.TryParse (CreateMinimalWavRiff (), out var file));
		Assert.IsNull (file.GetChunk ("fmt "));
	}

	[TestMethod]
	public void SetChunk_AddsNewChunk ()
	{
		Assert.IsTrue (RiffFile.TryParse (CreateMinimalWavRiff (), out var file));
		file.SetChunk (new RiffChunk ("test", new BinaryData ([1, 2, 3])));

		Assert.AreEqual (1, file.AllChunks.Count);
		Assert.AreEqual ("test", file.AllChunks[0].FourCC);
	}

	[TestMethod]
	public void SetChunk_ReplacesExisting ()
	{
		Assert.IsTrue (RiffFile.TryParse (CreateRiffWithFmtChunk (), out var file));
		file.SetChunk (new RiffChunk ("fmt ", new BinaryData ([0xAA, 0xBB])));

		Assert.AreEqual (1, file.AllChunks.Count);
		Assert.AreEqual (2u, file.AllChunks[0].DataSize);
	}

	[TestMethod]
	public void RemoveChunks_ExistingChunk_ReturnsTrue ()
	{
		Assert.IsTrue (RiffFile.TryParse (CreateRiffWithFmtChunk (), out var file));
		Assert.IsTrue (file.RemoveChunks ("fmt "));
		Assert.AreEqual (0, file.AllChunks.Count);
	}

	[TestMethod]
	public void RemoveChunks_NonExistent_ReturnsFalse ()
	{
		Assert.IsTrue (RiffFile.TryParse (CreateMinimalWavRiff (), out var file));
		Assert.IsFalse (file.RemoveChunks ("fmt "));
	}

	[TestMethod]
	public void Render_ProducesValidRiff ()
	{
		Assert.IsTrue (RiffFile.TryParse (CreateMinimalWavRiff (), out var file));
		file.SetChunk (new RiffChunk ("test", new BinaryData ([1, 2, 3, 4])));

		var rendered = file.Render ();

		Assert.AreEqual ((byte)'R', rendered[0]);
		Assert.AreEqual ((byte)'W', rendered[8]);
		// RIFF (Multimedia Programming Interface and Data Specifications 1.0): "RIFF", the little-endian size of what
		// follows it (the form type, 4, and the chunk, 8 + 4), the form type, then the chunk as its identifier, its
		// size and its data.
		CollectionAssert.AreEqual (
			new byte[] {
				(byte)'R', (byte)'I', (byte)'F', (byte)'F', 16, 0, 0, 0, (byte)'W', (byte)'A', (byte)'V', (byte)'E',
				(byte)'t', (byte)'e', (byte)'s', (byte)'t', 4, 0, 0, 0, 1, 2, 3, 4,
			},
			rendered.ToArray ());
	}

	[TestMethod]
	public void Render_RoundTrip_PreservesData ()
	{
		Assert.IsTrue (RiffFile.TryParse (CreateRiffWithFmtChunk (), out var original));

		var rendered = original.Render ();
		Assert.IsTrue (RiffFile.TryParse (rendered, out var roundTripped));

		Assert.AreEqual (original.FormType, roundTripped.FormType);
		Assert.AreEqual (original.AllChunks.Count, roundTripped.AllChunks.Count);
	}

	[TestMethod]
	public void FileSize_MatchesHeaderValue ()
	{
		Assert.IsTrue (RiffFile.TryParse (CreateMinimalWavRiff (), out var file));
		Assert.AreEqual (4u, file.FileSize);
	}

	[TestMethod]
	public void TryParse_FileSizeSentinel_ParsesFmtAndDataChunks ()
	{
		var data = CreateWaveWithDeclaredSize (0xFFFFFFFF);
		Assert.IsTrue (RiffFile.TryParse (data, out var file));

		Assert.AreEqual (0xFFFFFFFFu, file.FileSize);
		Assert.AreEqual (2, file.AllChunks.Count);

		var fmt = file.GetChunk ("fmt ");
		Assert.IsNotNull (fmt);
		Assert.AreEqual (16u, fmt.Value.DataSize);

		var dataChunk = file.GetChunk ("data");
		Assert.IsNotNull (dataChunk);
		Assert.AreEqual (4u, dataChunk.Value.DataSize);
		Assert.IsTrue (dataChunk.Value.Data.Equals (new BinaryData ([0x11, 0x22, 0x33, 0x44])));
	}

	[TestMethod]
	public void TryParse_FileSizeHighBit_ParsesFmtAndDataChunks ()
	{
		var data = CreateWaveWithDeclaredSize (0x80000000);
		Assert.IsTrue (RiffFile.TryParse (data, out var file));

		Assert.AreEqual (2, file.AllChunks.Count);
		Assert.IsNotNull (file.GetChunk ("fmt "));
		Assert.IsNotNull (file.GetChunk ("data"));
	}

	static BinaryData CreateWaveWithDeclaredSize (uint declaredSize) =>
		TestBuilders.Riff.FormDeclaring ("WAVE", declaredSize,
			TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload (1, 1, 8000, 8)),
			TestBuilders.Riff.Chunk ("data", [0x11, 0x22, 0x33, 0x44]));
}
