// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// Encoding $01 text with several strings. ID3v2.4 structure §4 says the encoding is "UTF-16 encoded Unicode with BOM"
/// and that all strings in a frame share one byte order; ID3v2.3.0 §3.3 says Unicode strings begin with a BOM.
/// So each string may carry its own BOM, and none of them is part of the text. Only ID3v2.4 defines a 00 00 separator
/// between the strings of a frame; ID3v2.3.0 §4.2 ends a text frame at the first termination and separates several
/// artists with a slash. The v2.3 TPE1 row asserts that layout and fails until #286 decides the rule; the v2.3 TXXX rows
/// pin the library's layout, which ID3v2.3 does not define either way.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3v2")]
public class Utf16MultiStringTests
{
	static readonly byte[] Le = [0xFF, 0xFE];
	static readonly string[] FirstSecond = ["first", "second"];

	/// <summary>Two strings, each optionally led by a BOM, separated by 00 00.</summary>
	static byte[] TwoStrings (bool bigEndian, bool bomOnSecond, bool trailingNul)
	{
		byte[] text = [.. TestBuilders.Id3v2.CreateUtf16String ("first", bigEndian), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("second", bigEndian, bomOnSecond)];
		return trailingNul ? [.. text, 0, 0] : text;
	}

	public static IEnumerable<object[]> Layouts => [
		[false, true, false],
		[true, true, false],
		[false, false, false],
		[true, false, false],
		[false, true, true],
		[true, true, true],
	];

	[TestMethod]
	[DynamicData (nameof (Layouts))]
	public void Txxx_EachStringsBom_IsNotPartOfTheValue (bool bigEndian, bool bomOnSecond, bool trailingNul)
	{
		byte[] content = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("MyField"), 0, 0, .. TwoStrings (bigEndian, bomOnSecond, trailingNul)];

		foreach (var version in new byte[] { 3, 4 }) {
			var tag = ReadTag (version, TestBuilders.Id3v2.CreateFrame ("TXXX", content, version));

			CollectionAssert.AreEqual (FirstSecond, tag.GetCustomField ("MyField").ToArray ());
		}
	}

	[TestMethod]
	[DynamicData (nameof (Layouts))]
	public void TextFrame_EachStringsBom_IsNotPartOfTheValue (bool bigEndian, bool bomOnSecond, bool trailingNul)
	{
		byte[] content = [0x01, .. TwoStrings (bigEndian, bomOnSecond, trailingNul)];

		var tag = ReadTag (4, TestBuilders.Id3v2.CreateFrame ("TPE1", content, 4));

		CollectionAssert.AreEqual (FirstSecond, tag.Performers);
	}

	[TestMethod]
	public void UserTextFrame_Read_StripsEveryBom ()
	{
		byte[] content = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("D"), 0, 0, .. TwoStrings (false, true, false)];

		var frame = UserTextFrame.Read (content, Id3v2Version.V24).Frame!;

		Assert.AreEqual ("first\0second", frame.Value);
	}

	[TestMethod]
	public void TextFrame_Read_StripsEveryBom ()
	{
		byte[] content = [0x01, .. TwoStrings (true, true, false)];

		var frame = TextFrame.Read ("TPE1", content, Id3v2Version.V24).Frame!;

		Assert.AreEqual ("first\0second", frame.Text);
	}

	// Text that ISO-8859-1 cannot hold is UTF-16 in a v2.3 tag (#255), with a BOM before every string.
	[TestMethod]
	public void Id3v23_SetCustomField_WritesABomBeforeEachValue ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23);
		string[] values = ["first\u65E5", "second\u65E5"];

		tag.SetCustomField ("F", values);

		var rendered = tag.Render ().ToArray ();
		var content = Id3v2WrittenEncodingTests.WrittenFrames (rendered).Single (f => f.Id == "TXXX").Body;
		byte[] expected = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("F"), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String (values[0]), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String (values[1])];
		CollectionAssert.AreEqual (expected, content);
		var again = Id3v2Tag.Read (rendered).Tag!;
		CollectionAssert.AreEqual (values, again.GetCustomField ("F").ToArray ());
	}

	// A TXXX value that a v2.3 tag writes in UTF-16 though it holds another encoding: a BOM before every string
	// (ID3v2.3 §3.3). ID3v2.3 defines no list in a TXXX value; this pins the library's layout, pending #286.
	[TestMethod]
	public void Id3v23_UserTextWrittenInUtf16_WritesABomBeforeEachValue ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23);
		string[] values = ["first\u65E5", "second\u65E5"];
		tag.AddUserTextFrame (new UserTextFrame ("F", string.Join ("\0", values)));

		var content = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Single (f => f.Id == "TXXX").Body;

		byte[] expected = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("F"), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String (values[0]), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String (values[1])];
		CollectionAssert.AreEqual (expected, content);
	}

	// What the library writes today for several v2.3 performers: a BOM before each value (#255). The slash form ID3v2.3.0
	// §4.2 names is the known failure below; this fails if a BOM is dropped.
	[TestMethod]
	public void Id3v23_PerformersWrittenInUtf16_WriteABomBeforeEachValue ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) { Performers = ["first\u65E5", "second\u65E5"] };

		var content = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Single (f => f.Id == "TPE1").Body;

		byte[] expected = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("first\u65E5"), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("second\u65E5")];
		CollectionAssert.AreEqual (expected, content);
	}

	// Several artists in a v2.3 TPE1 written in UTF-16: ID3v2.3.0 §4.2 ends a text frame's information at its first
	// termination and separates several artists with "/", so the frame is one string, one BOM, "first/second". Which rule
	// the library takes for v2.3 lists (and for a name that holds "/") is #286's decision; until then this row fails.
	[ContractTestMethod]
	[DataRow ("TPE1")]
	[KnownFailure (286, "TPE1", Expect = "written as 01FFFE66006900720073007400E5650000FFFE7300650063006F006E006400E565", Why = "an ID3v2.3 text frame holds several values NUL-separated, the ID3v2.4 rule")]
	public void Id3v23_SeveralArtistsInUtf16_AreOneSlashSeparatedString (string frameId)
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) { Performers = ["first\u65E5", "second\u65E5"] };

		var content = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Single (f => f.Id == frameId).Body;

		byte[] expected = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("first\u65E5/second\u65E5")];
		Assert.AreEqual (Convert.ToHexString (expected), Convert.ToHexString (content), $"{frameId} in a v2.3 tag is written as {Convert.ToHexString (content)}");
	}

	[TestMethod]
	public void Utf16Frame_WithABomPerString_RendersTheSameBytes ()
	{
		byte[] txxx = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("MyField"), 0, 0, .. TwoStrings (false, true, false)];
		byte[] tpe1 = [0x01, .. TwoStrings (false, true, false)];

		Assert.IsTrue (UserTextFrame.Read (txxx, Id3v2Version.V24).Frame!.RenderContent ().Span.SequenceEqual (txxx));
		Assert.IsTrue (TextFrame.Read ("TPE1", tpe1, Id3v2Version.V24).Frame!.RenderContent ().Span.SequenceEqual (tpe1));
	}

	public static IEnumerable<object[]> ReadLayouts => [
		["one BOM per string", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("first"), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("second")]],
		["one BOM per string, terminated", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("first"), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("second"), 0, 0]],
		["one BOM for the frame", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("first"), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("second", bom: false)]],
		["one string, terminated", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("first/second"), 0, 0]],
		["inner NUL, one BOM", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("T"), 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("T", bom: false)]],
		// mutagen's text=['a','','b']: every string, the empty one too, has a BOM.
		["empty middle string with a BOM", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("a"), 0, 0, .. Le, 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("b"), 0, 0]],
		["empty middle string without a BOM", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("a"), 0, 0, 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("b")]],
		["two empty middle strings with BOMs", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("a"), 0, 0, .. Le, 0, 0, .. Le, 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("b")]],
		["empty first string", (byte[])[.. Le, 0, 0, .. TestBuilders.Id3v2.CreateUtf16String ("b")]],
		// mutagen's text=['x','']: the empty last string has a BOM.
		["empty last string with a BOM", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("x"), 0, 0, .. Le]],
		["empty last string with a BOM, terminated", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("x"), 0, 0, .. Le, 0, 0]],
		["two empty strings with BOMs", (byte[])[.. Le, 0, 0, .. Le]],
		["one string, two terminators", (byte[])[.. TestBuilders.Id3v2.CreateUtf16String ("x"), 0, 0, 0, 0]],
	];

	[TestMethod]
	[DynamicData (nameof (ReadLayouts))]
	public void Utf16Frame_UnchangedRender_KeepsTheLayoutItWasReadWith (string layout, byte[] text)
	{
		_ = layout;
		byte[] txxx = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("MyField"), 0, 0, .. text];
		byte[] tpe1 = [0x01, .. text];

		CollectionAssert.AreEqual (txxx, UserTextFrame.Read (txxx, Id3v2Version.V24).Frame!.RenderContent ().ToArray ());
		// The text holds no terminator; the layout keeps it, so both frames render the bytes they were read from.
		var textFrame = TextFrame.Read ("TPE1", tpe1, Id3v2Version.V24).Frame!;
		Assert.IsFalse (textFrame.Text.Contains ('\uFEFF'), "a BOM is not text");
		CollectionAssert.AreEqual (tpe1, textFrame.RenderContent ().ToArray ());
	}

	[TestMethod]
	[DataRow ("a\0\uFEFFb")]
	[DataRow ("a\0\uFFFEb")]
	[DataRow ("\uFEFFa\0b")]
	[DataRow ("a\0\uFEFF")]
	public void Utf16Text_StringStartingWithAByteOrderMarkChar_KeepsIt (string text)
	{
		// U+FEFF or U+FFFE at the start of a string's text encodes as the bytes of a BOM; the string then gets a
		// real BOM in front, so a reader does not take that char for one.
		foreach (var frame in new[] { new TextFrame ("TPE1", text, TextEncodingType.Utf16WithBom) }) {
			var again = TextFrame.Read ("TPE1", frame.RenderContent ().Span, Id3v2Version.V24).Frame!;
			Assert.AreEqual (text, again.Text);
			CollectionAssert.AreEqual (again.RenderContent ().ToArray (), TextFrame.Read ("TPE1", again.RenderContent ().Span, Id3v2Version.V24).Frame!.RenderContent ().ToArray ());
		}
	}

	[TestMethod]
	public void Utf16SingleString_RendersAsBefore ()
	{
		var frame = new TextFrame ("TIT2", "Song", TextEncodingType.Utf16WithBom);

		byte[] expected = [0x01, .. TestBuilders.Id3v2.CreateUtf16String ("Song")];
		CollectionAssert.AreEqual (expected, frame.RenderContent ().ToArray ());
	}

	static Id3v2Tag ReadTag (byte version, byte[] frame)
	{
		byte[] header = TestBuilders.Id3v2.CreateHeader (version, (uint)frame.Length);
		var result = Id3v2Tag.Read ([.. header, .. frame]);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return result.Tag!;
	}
}
