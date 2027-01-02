// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Kit.Golden;

/// <summary>
/// The bytes a save writes for a list of two performers, against the tag's specification, in the two tags that hold a
/// list as one field of values a NUL apart. <see cref="MemberCapabilityContract.TwoValues_SurviveASave"/> reads the
/// saved list back with the library, so a separator only this library splits on would pass it (#346, F-A2). The
/// ID3v2.3, MP4 and Vorbis comment layouts are pinned beside their tags (Id3v2V23MultiValueTests, Mp4MultiValueTests,
/// VorbisCommentTests).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class TwoValueLayoutTests
{
	static readonly string[] Performers = ["One", "Two"];

	// ID3v2.4.0 frames §4.2: a text information frame is an encoding byte and the text, and it may hold several
	// strings, "separated by the termination code for the character encoding", which is one 00 byte in ISO-8859-1
	// (encoding 0) and in UTF-8 (encoding 3), where this ASCII text is also a byte a character. A frame is its ID, a
	// syncsafe size and two flag bytes, then the body (ID3v2.4.0 structure §4), and a tag holds one TPE1 (frames §4.2).
	[TestMethod]
	public void Id3v24_TwoPerformers_AreOneTpe1OfTwoStringsANulApart ()
	{
		var (result, written) = FormatRegistry.Named ("mp3.v24").SaveElsewhere (file => file.Tag!.Performers = Performers);
		Assert.IsTrue (result.IsSuccess, result.Error);

		Assert.AreEqual (1, Bytes.Count (written!, "TPE1"u8), "one TPE1 frame");
		var at = written.AsSpan ().IndexOf ("TPE1"u8);
		var body = written.AsSpan (at + 10, Syncsafe.Read (written.AsSpan (at + 4))).ToArray ();
		Assert.IsTrue (body[0] is 0 or 3, $"the text encoding is {body[0]}, not ISO-8859-1 or UTF-8");
		CollectionAssert.AreEqual ("One\0Two"u8.ToArray (), body[1..], $"TPE1 holds {Convert.ToHexString (body)}");
	}

	// APEv2 specification (wiki.hydrogenaud.io, "APE Tag Item Value"): an item can hold a list of values, which are
	// separated by 0x00. An item is the value's size as a little-endian u32, 32 bits of flags (0: UTF-8 text), the
	// key, a NUL, and the value; the performers' key is Artist ("APE key").
	[TestMethod]
	public void Ape_TwoPerformers_AreOneArtistItemOfTwoValuesANulApart ()
	{
		var (result, written) = FormatRegistry.Named ("ape").SaveElsewhere (file => file.Tag!.Performers = Performers);
		Assert.IsTrue (result.IsSuccess, result.Error);

		Assert.AreEqual (1, Bytes.Count (written!, "Artist\0"u8), "one Artist item");
		var key = written.AsSpan ().IndexOf ("Artist\0"u8);
		Assert.AreEqual (0u, BinaryPrimitives.ReadUInt32LittleEndian (written.AsSpan (key - 4)), "the item's flags");
		var value = written.AsSpan (key + 7, BinaryPrimitives.ReadInt32LittleEndian (written.AsSpan (key - 8))).ToArray ();
		CollectionAssert.AreEqual ("One\0Two"u8.ToArray (), value, $"Artist holds {Convert.ToHexString (value)}");
	}
}
