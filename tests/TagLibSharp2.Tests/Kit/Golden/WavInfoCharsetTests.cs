// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Kit.Golden;

/// <summary>
/// The text of a RIFF INFO chunk a WAV save writes, against what other readers decode. RIFF INFO text carries no
/// encoding of its own; a CSET chunk names its code page (Microsoft RIFF, "CSET"), and without one exiftool and
/// MediaInfo decode it as Windows-1252. A non-ASCII title must therefore be readable either way: written in a code page
/// a CSET chunk names, or in Windows-1252 bytes when there is none. #300 decides which; until then this row fails.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Riff")]
public sealed class WavInfoCharsetTests
{
	[ContractTestMethod]
	[DataRow ("Ünïcödé")]
	[DataRow ("Ünïcödé 日本")]
	[KnownFailure (300, "Ünïcödé 日本", Expect = "with no CSET chunk", Why = "a WAV INFO save writes UTF-8 text with no CSET chunk")]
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
