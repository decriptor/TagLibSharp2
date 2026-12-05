// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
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

		var name = Chunk (written!, "INAM");
		var hasCset = Chunk (written!, "CSET") is not null;
		// Windows-1252 holds Latin-1's letters (U+00A0 to U+00FF); a title past them needs a CSET.
		var fits = title.All (c => c < 0x80 || c is >= '\u00A0' and <= '\u00FF');
		var windows1252 = fits ? Encoding.Latin1.GetBytes (title + "\0") : null;

		Assert.IsTrue (hasCset || windows1252 is not null && name is not null && name.AsSpan ().SequenceEqual (windows1252),
			$"INAM holds {Convert.ToHexString (name ?? [])} with no CSET chunk, which other readers decode as Windows-1252");
	}

	// The data of the first chunk named id anywhere in a RIFF file's chunks and lists (Microsoft RIFF).
	static byte[]? Chunk (byte[] file, string id)
	{
		var at = file.AsSpan ().IndexOf (Encoding.ASCII.GetBytes (id));
		if (at < 0 || at + 8 > file.Length)
			return null;
		var size = (int)BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at + 4));
		return at + 8 + size > file.Length ? null : file.AsSpan (at + 8, size).ToArray ();
	}
}
