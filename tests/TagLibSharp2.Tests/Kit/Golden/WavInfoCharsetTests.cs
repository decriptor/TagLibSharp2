// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Kit.Golden;

/// <summary>
/// The text of a RIFF INFO chunk a WAV save writes, against the RIFF specification: INFO text carries no encoding of
/// its own, and a CSET chunk names its code page (Microsoft Multimedia Programming Interface and Data Specifications
/// 1.0, "CSET"). A non-ASCII title is written in UTF-8 preceded by a CSET chunk naming code page 65001, matching AVI
/// (#300).
/// </summary>
/// <remarks>
/// No encoding of a non-ASCII title reads right in every reader. Measured on hand-built files holding "Ünïcödé" with
/// ffprobe 9.1, exiftool 13.71 and MediaInfo 26.12: as UTF-8 after CSET 65001 (what the library writes), ffprobe shows
/// the title, exiftool shows it and warns "Unsupported character set (65001)", and MediaInfo shows it decoded as
/// Windows-1252 ("ÃœnÃ¯cÃ¶dÃ©"); as Windows-1252 with no CSET, exiftool and MediaInfo show the title and ffprobe
/// shows replacement characters. tools/crosscheck/allowlist.tsv lists the two readers that disagree with the library's
/// choice (#346, F-G2).
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Riff")]
public sealed class WavInfoCharsetTests
{
	[ContractTestMethod]
	[DataRow ("Ünïcödé")]
	[DataRow ("Ünïcödé 日本")]
	public void InfoText_IsWindows1252_OrNamesItsCodePage (string title)
	{
		var fixture = FormatRegistry.Named ("wav.info");
		var (result, written) = fixture.SaveElsewhere (file => file.Tag!.Title = title);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var (_, name) = FindChunk (written!, "INAM");
		var (csetAt, cset) = FindChunk (written!, "CSET");
		if (cset is not null) {
			// MPIDS 1.0 CSET is four 16-bit words: code page, country, language, dialect. Code page 0 is the
			// spec's ISO 8859-1 default. INAM has to be that code page, and CSET has to precede LIST INFO.
			var infoAt = FindListOffset (written!, "INFO");
			Assert.IsGreaterThanOrEqualTo (8, cset.Length, "CSET is four 16-bit words");
			Assert.IsTrue (infoAt < 0 || csetAt < infoAt, "CSET follows LIST INFO");
			Assert.IsNotNull (name, "a CSET chunk with no INAM");
			var codePage = BinaryPrimitives.ReadUInt16LittleEndian (cset);
			var encoding = codePage switch {
				0 or 28591 => Encoding.Latin1,
				1252 => CodePagesEncodingProvider.Instance.GetEncoding (1252)!,
				65001 => Encoding.UTF8,
				_ => CodePagesEncodingProvider.Instance.GetEncoding (codePage) ?? Encoding.GetEncoding (codePage),
			};
			Assert.AreEqual (title, encoding.GetString (name).TrimEnd ('\0'), $"INAM is not code page {codePage}");
			return;
		}

		// Windows-1252 holds Latin-1's letters (U+00A0 to U+00FF); a title past them needs a CSET.
		var fits = title.All (c => c < 0x80 || c is >= '\u00A0' and <= '\u00FF');
		var windows1252 = fits ? Encoding.Latin1.GetBytes (title + "\0") : null;

		Assert.IsTrue (windows1252 is not null && name is not null && name.AsSpan ().SequenceEqual (windows1252),
			$"INAM holds {Convert.ToHexString (name ?? [])} with no CSET chunk, which other readers decode as Windows-1252");
	}

	[TestMethod]
	public void UnicodeSaveOverSource_ThenClearOverSource_DropsCset ()
	{
		var fixture = FormatRegistry.Named ("wav.info");
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		using (file) {
			file.Tag!.Title = "Ünïcödé 日本";
			Assert.IsTrue (SaveEntry.InPlace.Save (file, fixture.SourcePath, files) is { IsSuccess: true });
			var withUnicode = files.ReadAllBytes (fixture.SourcePath);
			var (csetAt, cset) = FindChunk (withUnicode, "CSET");
			Assert.IsNotNull (cset, "unicode save must write CSET 65001");
			Assert.AreEqual ((ushort)65001, BinaryPrimitives.ReadUInt16LittleEndian (cset));
			Assert.IsLessThan (FindListOffset (withUnicode, "INFO"), csetAt, "CSET must precede LIST INFO");

			file.Tag.Clear ();
			Assert.IsTrue (SaveEntry.InPlace.Save (file, fixture.SourcePath, files) is { IsSuccess: true });
			var cleared = files.ReadAllBytes (fixture.SourcePath);
			Assert.IsNull (FindChunk (cleared, "CSET").Data, "Clear must drop CSET alongside LIST INFO");
			Assert.AreEqual (-1, FindListOffset (cleared, "INFO"), "Clear must drop LIST INFO");

			// Setting a non-ASCII title again on the still-held InfoTag must emit CSET 65001 again (#300).
			var wav = (TagLibSharp2.Riff.WavFile)file;
			wav.InfoTag!.Title = "Café 日本";
			Assert.IsTrue (SaveEntry.InPlace.Save (file, fixture.SourcePath, files) is { IsSuccess: true });
			var readded = files.ReadAllBytes (fixture.SourcePath);
			var (readdedCsetAt, readdedCset) = FindChunk (readded, "CSET");
			Assert.IsNotNull (readdedCset, "re-added unicode title after Clear must write CSET 65001");
			Assert.AreEqual ((ushort)65001, BinaryPrimitives.ReadUInt16LittleEndian (readdedCset));
			Assert.IsLessThan (FindListOffset (readded, "INFO"), readdedCsetAt, "CSET must precede LIST INFO");
			Assert.AreEqual ("Café 日本", TagLibSharp2.Riff.WavFile.Read (readded).File!.InfoTag!.Title);
		}
	}

	[TestMethod]
	public void Cset1252_ReadsAndKeepsCodePageFor1252Text_UpgradesToUtf8Otherwise ()
	{
		var cset1252 = TestBuilders.Riff.Chunk ("CSET", [0xE4, 0x04, 0x01, 0x00, 0x09, 0x00, 0x01, 0x00]);
		var info = TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", [0x43, 0x61, 0x66, 0xE9])));
		var wav = TestBuilders.Riff.AppendChunk (TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), cset1252), info);

		var parsed = TagLibSharp2.Riff.WavFile.Read (wav).File!;
		Assert.AreEqual ("Café", parsed.InfoTag!.Title);

		// A value that fits in Windows-1252 keeps CSET 1252.
		parsed.InfoTag.Title = "Ünï";
		var kept = parsed.Render ().ToArray ();
		var (_, keptCset) = FindChunk (kept, "CSET");
		Assert.IsNotNull (keptCset);
		Assert.AreEqual ((ushort)1252, BinaryPrimitives.ReadUInt16LittleEndian (keptCset));
		Assert.AreEqual ("Ünï", TagLibSharp2.Riff.WavFile.Read (kept).File!.InfoTag!.Title);

		// A value outside Windows-1252 upgrades CSET to 65001 and keeps country/language/dialect.
		parsed.InfoTag.Title = "日本語";
		var upgraded = parsed.Render ().ToArray ();
		var (csetAt, upgradedCset) = FindChunk (upgraded, "CSET");
		Assert.IsNotNull (upgradedCset);
		Assert.AreEqual ((ushort)65001, BinaryPrimitives.ReadUInt16LittleEndian (upgradedCset));
		CollectionAssert.AreEqual (new byte[] { 0x01, 0x00, 0x09, 0x00, 0x01, 0x00 }, upgradedCset[2..8]);
		Assert.IsLessThan (FindListOffset (upgraded, "INFO"), csetAt);
		Assert.AreEqual ("日本語", TagLibSharp2.Riff.WavFile.Read (upgraded).File!.InfoTag!.Title);
	}

	[TestMethod]
	public void DroppingCsetThenReaddingNonAsciiInfo_WritesZeroCountryLanguageDialect ()
	{
		var cset1252 = TestBuilders.Riff.Chunk ("CSET", [0xE4, 0x04, 0x01, 0x00, 0x09, 0x00, 0x01, 0x00]);
		var info = TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", [0x43, 0x61, 0x66, 0xE9])));
		var wav = TestBuilders.Riff.AppendChunk (TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), cset1252), info);

		var fs = new MockFileSystem ();
		fs.AddFile ("/drop.wav", wav);

		var file = TagLibSharp2.Riff.WavFile.ReadFromFile ("/drop.wav", fs).File!;
		file.InfoTag!.Clear ();
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		Assert.IsNull (FindChunk (fs.ReadAllBytes ("/drop.wav"), "CSET").Data);

		file.InfoTag.Title = "日本語";
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);

		var (_, cset) = FindChunk (fs.ReadAllBytes ("/drop.wav"), "CSET");
		Assert.IsNotNull (cset);
		Assert.AreEqual ((ushort)65001, BinaryPrimitives.ReadUInt16LittleEndian (cset));
		CollectionAssert.AreEqual (new byte[6], cset[2..8]);

		// A subsequent Keep-mode save after settling to Utf8 must still not resurrect the dropped CSET locale bytes.
		file.InfoTag.Artist = "Artist";
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);

		var (_, thirdCset) = FindChunk (fs.ReadAllBytes ("/drop.wav"), "CSET");
		Assert.IsNotNull (thirdCset);
		Assert.AreEqual ((ushort)65001, BinaryPrimitives.ReadUInt16LittleEndian (thirdCset));
		CollectionAssert.AreEqual (new byte[6], thirdCset[2..8]);
	}

	[TestMethod]
	public void RemoveCustomFieldThenSaveAndReaddSameText_DoesNotReuseDroppedCsetBytes ()
	{
		// CSET 1252 + INAM bytes 0xC3 0xA9, which decode as "Ã©" under Windows-1252 (and "é" if misread as UTF-8).
		var cset1252 = TestBuilders.Riff.Chunk ("CSET", [0xE4, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
		var info = TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", [0xC3, 0xA9])));
		var wav = TestBuilders.Riff.AppendChunk (TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), cset1252), info);

		var fs = new MockFileSystem ();
		fs.AddFile ("/rm.wav", wav);

		var file = TagLibSharp2.Riff.WavFile.ReadFromFile ("/rm.wav", fs).File!;
		Assert.AreEqual ("Ã©", file.InfoTag!.Title);
		Assert.IsTrue (file.InfoTag.RemoveCustomField ("INAM"));
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		Assert.IsNull (FindChunk (fs.ReadAllBytes ("/rm.wav"), "CSET").Data);

		file.InfoTag.Title = "Ã©";
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);

		var reread = TagLibSharp2.Riff.WavFile.Read (fs.ReadAllBytes ("/rm.wav")).File!;
		Assert.AreEqual ("Ã©", reread.InfoTag!.Title);
	}

	[TestMethod]
	public void DetachReattachAndCrossFileInfoTag_MatchDestinationCset ()
	{
		var cset1252 = TestBuilders.Riff.Chunk ("CSET", [0xE4, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
		var info1252 = TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", [0xC3, 0xA9])));
		var wav1252 = TestBuilders.Riff.AppendChunk (TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), cset1252), info1252);

		var fs = new MockFileSystem ();
		fs.AddFile ("/detach.wav", wav1252);
		var file = TagLibSharp2.Riff.WavFile.ReadFromFile ("/detach.wav", fs).File!;
		var held = file.InfoTag!;
		Assert.AreEqual ("Ã©", held.Title);

		// Detach + save drops CSET; reattaching the held 1252 tag must not write raw 1252 bytes without CSET.
		file.InfoTag = null;
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		Assert.IsNull (FindChunk (fs.ReadAllBytes ("/detach.wav"), "CSET").Data);

		file.InfoTag = held;
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		Assert.AreEqual ("Ã©", TagLibSharp2.Riff.WavFile.Read (fs.ReadAllBytes ("/detach.wav")).File!.InfoTag!.Title);

		// Cross-file assignment: UTF-8 tag assigned onto a CSET 1252 WAV upgrades the destination CSET to 65001.
		var csetUtf8 = TestBuilders.Riff.Chunk ("CSET", [0xE9, 0xFD, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
		var infoUtf8 = TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", Encoding.UTF8.GetBytes ("日本語"))));
		var wavUtf8 = TestBuilders.Riff.AppendChunk (TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), csetUtf8), infoUtf8);

		var utf8File = TagLibSharp2.Riff.WavFile.Read (wavUtf8).File!;
		var target1252 = TagLibSharp2.Riff.WavFile.Read (wav1252).File!;
		target1252.InfoTag = utf8File.InfoTag;
		var rendered = target1252.Render ().ToArray ();
		var (_, renderedCset) = FindChunk (rendered, "CSET");
		Assert.IsNotNull (renderedCset);
		Assert.AreEqual ((ushort)65001, BinaryPrimitives.ReadUInt16LittleEndian (renderedCset));
		Assert.AreEqual ("日本語", TagLibSharp2.Riff.WavFile.Read (rendered).File!.InfoTag!.Title);
	}

	[TestMethod]
	public void DroppingUnsupportedCset932_RefreshesStoredStateSoSecondSaveMatchesFreshRead ()
	{
		// CSET 932 (unsupported -> Other) with valid UTF-8 INAM ("é") decoded as Guess under Other,
		// plus ASCII IART ("Old").
		var cset932 = TestBuilders.Riff.Chunk ("CSET", [0xA4, 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
		var info = TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", [0xC3, 0xA9]), ("IART", "Old"u8.ToArray ())));
		var wav = TestBuilders.Riff.AppendChunk (TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), cset932), info);

		var fs = new MockFileSystem ();
		fs.AddFile ("/cp932.wav", wav);
		var file = TagLibSharp2.Riff.WavFile.ReadFromFile ("/cp932.wav", fs).File!;

		// Save 1: non-ASCII edit drops CSET 932.
		file.InfoTag!.Artist = "日本語";
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		Assert.IsNull (FindChunk (fs.ReadAllBytes ("/cp932.wav"), "CSET").Data);

		// Save 2 on the same instance must match a fresh read of Save 1: all stored fields are now UTF-8 (not Guess),
		// so a new non-ASCII edit emits CSET 65001.
		var freshAfterSave1 = TagLibSharp2.Riff.WavFile.Read (fs.ReadAllBytes ("/cp932.wav")).File!;
		file.InfoTag.Comment = "Café 日本";
		freshAfterSave1.InfoTag!.Comment = "Café 日本";
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);

		var secondSaved = fs.ReadAllBytes ("/cp932.wav");
		var freshRendered = freshAfterSave1.Render ().ToArray ();
		CollectionAssert.AreEqual (freshRendered, secondSaved);
		var (_, cset) = FindChunk (secondSaved, "CSET");
		Assert.IsNotNull (cset);
		Assert.AreEqual ((ushort)65001, BinaryPrimitives.ReadUInt16LittleEndian (cset));
	}

	// Walks top-level RIFF chunks and any LIST children to find the first chunk with id (Microsoft RIFF).
	static (int Offset, byte[]? Data) FindChunk (byte[] file, string id) =>
		FindInRiff (file, id, matchListType: false);

	// Walks top-level RIFF chunks and any LIST children to find the offset of the first LIST chunk with listType.
	static int FindListOffset (byte[] file, string listType) =>
		FindInRiff (file, listType, matchListType: true).Offset;

	static (int Offset, byte[]? Data) FindInRiff (byte[] file, string id, bool matchListType)
	{
		if (file.Length < 12)
			return (-1, null);
		var formSize = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (4));
		return FindInRange (file, 12, Math.Min ((long)file.Length, 8L + formSize), id, matchListType);
	}

	static (int Offset, byte[]? Data) FindInRange (byte[] file, long start, long end, string id, bool matchListType)
	{
		for (var at = start; at + 8 <= end;) {
			var chunkId = Encoding.ASCII.GetString (file, (int)at, 4);
			var size = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan ((int)at + 4));
			var dataStart = at + 8;
			var dataEnd = dataStart + size;
			if (dataEnd > end)
				break;
			if (!matchListType && chunkId == id)
				return ((int)at, file.AsSpan ((int)dataStart, (int)size).ToArray ());
			if (chunkId == "LIST" && size >= 4) {
				var listType = Encoding.ASCII.GetString (file, (int)dataStart, 4);
				if (matchListType && listType == id)
					return ((int)at, null);
				var nested = FindInRange (file, dataStart + 4, dataEnd, id, matchListType);
				if (nested.Offset >= 0)
					return nested;
			}
			at = dataEnd + (size & 1);
		}
		return (-1, null);
	}
}
