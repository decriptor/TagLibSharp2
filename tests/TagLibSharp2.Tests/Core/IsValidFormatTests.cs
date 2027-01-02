// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;
using TagLibSharp2.Mp4;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Musepack;
using TagLibSharp2.Ogg;
using TagLibSharp2.Riff;
using TagLibSharp2.WavPack;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// Tests for IsValidFormat() static methods on all file format classes.
/// These methods allow quick format detection without full parsing.
/// </summary>
[TestClass]
public class IsValidFormatTests
{
	// ═══════════════════════════════════════════════════════════════
	// FlacFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void FlacFile_IsValidFormat_ValidMagic_ReturnsTrue ()
	{
		// "fLaC" magic
		var data = new byte[] { 0x66, 0x4C, 0x61, 0x43, 0x00, 0x00, 0x22, 0x00 };
		Assert.IsTrue (FlacFile.IsValidFormat (data));
	}

	[TestMethod]
	public void FlacFile_IsValidFormat_InvalidMagic_ReturnsFalse ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };
		Assert.IsFalse (FlacFile.IsValidFormat (data));
	}

	[TestMethod]
	public void FlacFile_IsValidFormat_TooShort_ReturnsFalse ()
	{
		var data = new byte[] { 0x66, 0x4C, 0x61 }; // Only 3 bytes
		Assert.IsFalse (FlacFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// Mp3File
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Mp3File_IsValidFormat_Id3Magic_ReturnsTrue ()
	{
		// "ID3" magic
		var data = new byte[] { 0x49, 0x44, 0x33, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
		Assert.IsTrue (Mp3File.IsValidFormat (data));
	}

	[TestMethod]
	public void Mp3File_IsValidFormat_MpegSync_ReturnsTrue ()
	{
		var header = new byte[] { 0xFF, 0xFB, 0x90, 0x00 };
		Assert.IsTrue (MpegFrame.TryParse (new BinaryData (header), 0, out var frame));
		var data = new byte[frame!.FrameSize];
		header.CopyTo (data, 0);
		Assert.IsTrue (Mp3File.IsValidFormat (data));
	}

	[TestMethod]
	public void Mp3File_IsValidFormat_Utf16LeBom_ReturnsFalse ()
	{
		var data = new byte[] { 0xFF, 0xFE, 0x5B, 0x00, 0x2E, 0x00 };
		Assert.IsFalse (Mp3File.IsValidFormat (data));
	}

	[TestMethod]
	public void Mp3File_IsValidFormat_InvalidMagic_ReturnsFalse ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };
		Assert.IsFalse (Mp3File.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// Mp4File
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Mp4File_IsValidFormat_FtypAtom_ReturnsTrue ()
	{
		// ftyp atom: size (4) + "ftyp" (4)
		var data = new byte[] {
			0x00, 0x00, 0x00, 0x14,  // Size = 20
			0x66, 0x74, 0x79, 0x70,  // "ftyp"
			0x4D, 0x34, 0x41, 0x20,  // "M4A "
			0x00, 0x00, 0x00, 0x00,  // Minor version
			0x4D, 0x34, 0x41, 0x20   // Compatible brand
		};
		Assert.IsTrue (Mp4File.IsValidFormat (data));
	}

	[TestMethod]
	public void Mp4File_IsValidFormat_InvalidMagic_ReturnsFalse ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
		Assert.IsFalse (Mp4File.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// WavFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void WavFile_IsValidFormat_RiffWave_ReturnsTrue ()
	{
		// "RIFF" + size + "WAVE"
		var data = new byte[] {
			0x52, 0x49, 0x46, 0x46,  // "RIFF"
			0x00, 0x00, 0x00, 0x00,  // Size
			0x57, 0x41, 0x56, 0x45   // "WAVE"
		};
		Assert.IsTrue (WavFile.IsValidFormat (data));
	}

	[TestMethod]
	public void WavFile_IsValidFormat_InvalidFormType_ReturnsFalse ()
	{
		// "RIFF" but not "WAVE"
		var data = new byte[] {
			0x52, 0x49, 0x46, 0x46,  // "RIFF"
			0x00, 0x00, 0x00, 0x00,  // Size
			0x41, 0x56, 0x49, 0x20   // "AVI " - not WAV
		};
		Assert.IsFalse (WavFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// AiffFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void AiffFile_IsValidFormat_FormAiff_ReturnsTrue ()
	{
		// "FORM" + size + "AIFF"
		var data = new byte[] {
			0x46, 0x4F, 0x52, 0x4D,  // "FORM"
			0x00, 0x00, 0x00, 0x00,  // Size
			0x41, 0x49, 0x46, 0x46   // "AIFF"
		};
		Assert.IsTrue (AiffFile.IsValidFormat (data));
	}

	[TestMethod]
	public void AiffFile_IsValidFormat_FormAifc_ReturnsTrue ()
	{
		// "FORM" + size + "AIFC": the 12 bytes the signature check reads. Not an AIFF-C file by design: it has no
		// chunk at all, so no FVER or COMM.
		var data = new byte[] {
			0x46, 0x4F, 0x52, 0x4D,  // "FORM"
			0x00, 0x00, 0x00, 0x00,  // Size
			0x41, 0x49, 0x46, 0x43   // "AIFC"
		};
		Assert.IsTrue (AiffFile.IsValidFormat (data));
	}

	[TestMethod]
	public void AiffFile_IsValidFormat_InvalidFormType_ReturnsFalse ()
	{
		// "FORM" but not "AIFF" or "AIFC"
		var data = new byte[] {
			0x46, 0x4F, 0x52, 0x4D,  // "FORM"
			0x00, 0x00, 0x00, 0x00,  // Size
			0x58, 0x58, 0x58, 0x58   // "XXXX"
		};
		Assert.IsFalse (AiffFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// OggVorbisFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void OggVorbisFile_IsValidFormat_OggSWithVorbis_ReturnsTrue ()
	{
		// OggS + header + first packet with vorbis identification
		var data = TestBuilders.Ogg.CreatePage (new byte[] { 0x01, 0x76, 0x6F, 0x72, 0x62, 0x69, 0x73 }, 0, OggPageFlags.BeginOfStream, calculateCrc: false); // 0x01 + "vorbis"
		Assert.IsTrue (OggVorbisFile.IsValidFormat (data));
	}

	[TestMethod]
	public void OggVorbisFile_IsValidFormat_OggSWithOpus_ReturnsFalse ()
	{
		// OggS with Opus magic should return false for Vorbis check
		var data = TestBuilders.Ogg.CreatePage (new byte[] { 0x4F, 0x70, 0x75, 0x73, 0x48, 0x65, 0x61, 0x64 }, 0, OggPageFlags.BeginOfStream, calculateCrc: false); // "OpusHead"
		Assert.IsFalse (OggVorbisFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// OggOpusFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void OggOpusFile_IsValidFormat_OggSWithOpus_ReturnsTrue ()
	{
		// OggS + header + first packet with "OpusHead"
		var data = TestBuilders.Ogg.CreatePage (new byte[] { 0x4F, 0x70, 0x75, 0x73, 0x48, 0x65, 0x61, 0x64 }, 0, OggPageFlags.BeginOfStream, calculateCrc: false); // "OpusHead"
		Assert.IsTrue (OggOpusFile.IsValidFormat (data));
	}

	[TestMethod]
	public void OggOpusFile_IsValidFormat_OggSWithVorbis_ReturnsFalse ()
	{
		// OggS with Vorbis magic should return false for Opus check
		var data = TestBuilders.Ogg.CreatePage (new byte[] { 0x01, 0x76, 0x6F, 0x72, 0x62, 0x69, 0x73 }, 0, OggPageFlags.BeginOfStream, calculateCrc: false); // 0x01 + "vorbis"
		Assert.IsFalse (OggOpusFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// OggFlacFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void OggFlacFile_IsValidFormat_OggSWithFlac_ReturnsTrue ()
	{
		// OggS + header + first packet with 0x7F + "FLAC"
		var data = TestBuilders.Ogg.CreatePage (new byte[] { 0x7F, 0x46, 0x4C, 0x41, 0x43 }, 0, OggPageFlags.BeginOfStream, calculateCrc: false); // 0x7F + "FLAC"
		Assert.IsTrue (OggFlacFile.IsValidFormat (data));
	}

	[TestMethod]
	public void OggFlacFile_IsValidFormat_OggSWithVorbis_ReturnsFalse ()
	{
		// OggS with Vorbis magic should return false for FLAC check
		var data = TestBuilders.Ogg.CreatePage (new byte[] { 0x01, 0x76, 0x6F, 0x72, 0x62, 0x69, 0x73 }, 0, OggPageFlags.BeginOfStream, calculateCrc: false); // 0x01 + "vorbis"
		Assert.IsFalse (OggFlacFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// AsfFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void AsfFile_IsValidFormat_AsfHeaderGuid_ReturnsTrue ()
	{
		// ASF Header Object GUID: 30 26 B2 75 8E 66 CF 11 A6 D9 00 AA 00 62 CE 6C
		var data = new byte[] {
			0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11,
			0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C,
			0x00, 0x00, 0x00, 0x00  // More data
		};
		Assert.IsTrue (AsfFile.IsValidFormat (data));
	}

	[TestMethod]
	public void AsfFile_IsValidFormat_InvalidGuid_ReturnsFalse ()
	{
		var data = new byte[] {
			0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
			0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
		};
		Assert.IsFalse (AsfFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// DsfFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void DsfFile_IsValidFormat_DsdMagic_ReturnsTrue ()
	{
		// "DSD " magic
		var data = new byte[] { 0x44, 0x53, 0x44, 0x20, 0x00, 0x00, 0x00, 0x00 };
		Assert.IsTrue (DsfFile.IsValidFormat (data));
	}

	[TestMethod]
	public void DsfFile_IsValidFormat_InvalidMagic_ReturnsFalse ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };
		Assert.IsFalse (DsfFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// DffFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void DffFile_IsValidFormat_Frm8DsdMagic_ReturnsTrue ()
	{
		// "FRM8" + size + "DSD "
		var data = new byte[] {
			0x46, 0x52, 0x4D, 0x38,  // "FRM8"
			0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,  // Size (8 bytes)
			0x44, 0x53, 0x44, 0x20   // "DSD "
		};
		Assert.IsTrue (DffFile.IsValidFormat (data));
	}

	[TestMethod]
	public void DffFile_IsValidFormat_InvalidFormType_ReturnsFalse ()
	{
		// "FRM8" but not "DSD "
		var data = new byte[] {
			0x46, 0x52, 0x4D, 0x38,  // "FRM8"
			0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,  // Size
			0x58, 0x58, 0x58, 0x58   // "XXXX"
		};
		Assert.IsFalse (DffFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// WavPackFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void WavPackFile_IsValidFormat_WvpkMagic_ReturnsTrue ()
	{
		// "wvpk" magic
		var data = new byte[] { 0x77, 0x76, 0x70, 0x6B, 0x00, 0x00, 0x00, 0x00 };
		Assert.IsTrue (WavPackFile.IsValidFormat (data));
	}

	[TestMethod]
	public void WavPackFile_IsValidFormat_InvalidMagic_ReturnsFalse ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };
		Assert.IsFalse (WavPackFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// MonkeysAudioFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void MonkeysAudioFile_IsValidFormat_MacMagic_ReturnsTrue ()
	{
		// "MAC " magic
		var data = new byte[] { 0x4D, 0x41, 0x43, 0x20, 0x00, 0x00, 0x00, 0x00 };
		Assert.IsTrue (MonkeysAudioFile.IsValidFormat (data));
	}

	[TestMethod]
	public void MonkeysAudioFile_IsValidFormat_InvalidMagic_ReturnsFalse ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };
		Assert.IsFalse (MonkeysAudioFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// MusepackFile
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void MusepackFile_IsValidFormat_Sv8Magic_ReturnsTrue ()
	{
		// "MPCK" magic (SV8)
		var data = new byte[] { 0x4D, 0x50, 0x43, 0x4B, 0x00, 0x00, 0x00, 0x00 };
		Assert.IsTrue (MusepackFile.IsValidFormat (data));
	}

	[TestMethod]
	public void MusepackFile_IsValidFormat_Sv7Magic_ReturnsTrue ()
	{
		// "MP+" magic (SV7)
		var data = new byte[] { 0x4D, 0x50, 0x2B, 0x00, 0x00, 0x00, 0x00, 0x00 };
		Assert.IsTrue (MusepackFile.IsValidFormat (data));
	}

	[TestMethod]
	public void MusepackFile_IsValidFormat_InvalidMagic_ReturnsFalse ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };
		Assert.IsFalse (MusepackFile.IsValidFormat (data));
	}

	// ═══════════════════════════════════════════════════════════════
	// One byte off
	// ═══════════════════════════════════════════════════════════════

	/// <summary>
	/// A header the tests above accept for each format, and where in it the bytes that mark the format are: "fLaC"
	/// (RFC 9639 section 6), "ID3" (ID3v2.4 structure, section 3.1), the box type "ftyp" after the box size
	/// (ISO/IEC 14496-12 section 4.3), the ASF Header Object GUID 75B22630-668E-11CF-A6D9-00AA0062CE6C as stored
	/// (ASF specification section 3.1), "DSD " (DSF File Format Specification, DSD chunk), "wvpk" (the WavPack
	/// block header), "MAC " (the Monkey's Audio descriptor), and "MPCK" and "MP+" (Musepack SV8 and SV7).
	/// </summary>
	public static IEnumerable<object[]> Markers => [
		["flac", new byte[] { 0x66, 0x4C, 0x61, 0x43, 0x00, 0x00, 0x22, 0x00 }, 0, 4],
		["mp3", new byte[] { 0x49, 0x44, 0x33, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 0, 3],
		["mp4", new byte[] {
			0x00, 0x00, 0x00, 0x14, 0x66, 0x74, 0x79, 0x70, 0x4D, 0x34, 0x41, 0x20,
			0x00, 0x00, 0x00, 0x00, 0x4D, 0x34, 0x41, 0x20 }, 4, 4],
		["asf", new byte[] {
			0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C,
			0x00, 0x00, 0x00, 0x00 }, 0, 16],
		["dsf", new byte[] { 0x44, 0x53, 0x44, 0x20, 0x00, 0x00, 0x00, 0x00 }, 0, 4],
		["wavpack", new byte[] { 0x77, 0x76, 0x70, 0x6B, 0x00, 0x00, 0x00, 0x00 }, 0, 4],
		["ape", new byte[] { 0x4D, 0x41, 0x43, 0x20, 0x00, 0x00, 0x00, 0x00 }, 0, 4],
		["musepack-sv8", new byte[] { 0x4D, 0x50, 0x43, 0x4B, 0x00, 0x00, 0x00, 0x00 }, 0, 4],
		["musepack-sv7", new byte[] { 0x4D, 0x50, 0x2B, 0x00, 0x00, 0x00, 0x00, 0x00 }, 0, 3],
	];

	static bool IsValid (string format, byte[] data) => format switch {
		"flac" => FlacFile.IsValidFormat (data),
		"mp3" => Mp3File.IsValidFormat (data),
		"mp4" => Mp4File.IsValidFormat (data),
		"asf" => AsfFile.IsValidFormat (data),
		"dsf" => DsfFile.IsValidFormat (data),
		"wavpack" => WavPackFile.IsValidFormat (data),
		"ape" => MonkeysAudioFile.IsValidFormat (data),
		"musepack-sv8" or "musepack-sv7" => MusepackFile.IsValidFormat (data),
		_ => throw new ArgumentOutOfRangeException (nameof (format)),
	};

	/// <summary>
	/// The all-zero inputs of the tests above differ from a marker in every byte. These differ in one: each byte of
	/// the marker in turn with its lowest bit changed, and with the bit that changes a letter's case changed.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Markers))]
	public void IsValidFormat_OneByteOfTheMarkerChanged_ReturnsFalse (string format, byte[] valid, int markerAt, int markerLength)
	{
		Assert.IsTrue (IsValid (format, valid), format + ": the header as it is");

		for (var at = markerAt; at < markerAt + markerLength; at++) {
			foreach (var bit in new byte[] { 0x01, 0x20 }) {
				var changed = (byte[])valid.Clone ();
				changed[at] ^= bit;

				Assert.IsFalse (IsValid (format, changed), $"{format}: byte {at} as 0x{changed[at]:X2}");
			}
		}
	}
}
