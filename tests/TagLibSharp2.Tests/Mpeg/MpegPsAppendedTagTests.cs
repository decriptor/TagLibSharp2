// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Mpeg.MpegPsFileTests;
using static TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder;

namespace TagLibSharp2.Tests.Mpeg;

/// <summary>
/// An ID3v2.4 tag appended after the stream, found by its "3DI" footer (ID3v2.4 structure 3.4, 5).
/// TagLib# writes .mpg tags this way: the stream, an appended ID3v2.4 tag, then ID3v1.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("MpegPs")]
public sealed class MpegPsAppendedTagTests
{
	[TestMethod]
	public void Read_AppendedTagBeforeId3v1_IsTheId3v2Tag ()
	{
		var stream = ProgramStream ();
		var data = Nesting.Concat (stream, Appended ("Appended"), TestBuilders.Id3v1.CreateTag ("Footer"));

		var file = MpegPsFile.Read (data).File!;

		Assert.AreEqual ("Appended", file.Id3v2Tag!.Title);
		Assert.AreEqual ("Appended", file.Tag!.Title);
		Assert.AreEqual ("Footer", file.Id3v1Tag!.Title);
		Assert.AreEqual (0, file.Id3v2Size);
		Assert.AreEqual (TimeSpan.FromSeconds (2), file.Duration);
		Assert.AreSame (file.Id3v2Tag, file.EnsureId3v2Tag ());
	}

	[TestMethod]
	public void Read_AppendedTagAtTheEnd_IsTheId3v2Tag ()
	{
		var data = Nesting.Concat (ProgramStream (), Appended ("Last"));

		var file = MpegPsFile.Read (data).File!;

		Assert.AreEqual ("Last", file.Tag!.Title);
		Assert.IsNull (file.Id3v1Tag);
	}

	[TestMethod]
	public void Read_AppendedTagBeforeApeAndId3v1_IsTheId3v2Tag ()
	{
		// Section 5: "Add a tag at the end of the file, before tags from other tagging systems."
		var ape = TestBuilders.Ape.CreateTag (title: "Ape");
		var data = Nesting.Concat (ProgramStream (), Appended ("Before Ape"), ape, TestBuilders.Id3v1.CreateTag ("Footer"));

		var file = MpegPsFile.Read (data).File!;

		Assert.AreEqual ("Before Ape", file.Id3v2Tag!.Title);
	}

	[TestMethod]
	public void Read_AppendedTagBeforeApeAtTheEnd_IsTheId3v2Tag ()
	{
		var ape = TestBuilders.Ape.CreateTag (title: "Ape");
		var data = Nesting.Concat (ProgramStream (), Appended ("Before Ape"), ape);

		var file = MpegPsFile.Read (data).File!;

		Assert.AreEqual ("Before Ape", file.Id3v2Tag!.Title);
	}

	[TestMethod]
	public void Read_ElementaryStreamWithAppendedTag_EndsTheStreamAtTheTag ()
	{
		var stream = ElementaryStream (new Options { Mpeg2 = true, VideoFrames = 90 });
		var data = Nesting.Concat (stream, Appended ("Video"));

		var file = MpegPsFile.Read (data).File!;

		Assert.AreEqual ("Video", file.Tag!.Title);
		Assert.AreEqual (TimeSpan.FromSeconds (90 / 25d), file.Duration);
	}

	[TestMethod]
	[DataRow (0, (byte)'X')]
	[DataRow (3, (byte)3)]
	[DataRow (9, (byte)0x7F)]
	public void Read_FooterWithoutAMatchingHeader_IsStreamData (int offset, byte value)
	{
		// The footer is "a copy of the header" (3.4): no "ID3" there, or a header that says v2.3
		// or another size, means the bytes are not that tag.
		var tag = Appended ("Broken");
		tag[offset] = value;
		var data = Nesting.Concat (ProgramStream (), tag);

		var file = MpegPsFile.Read (data).File!;

		TaglessFixtures.AssertStoresNoTag (file);
		Assert.IsNull (file.Id3v2Tag);
		var rendered = file.Render (data).ToArray ();
		CollectionAssert.AreEqual (data, rendered);
	}

	[TestMethod]
	public void Read_V23TagWithAFooter_IsStreamData ()
	{
		// Only v2.4 has a footer (3.4); a v2.3 header has no footer flag to set.
		var tag = Appended ("Three");
		tag[3] = 3;
		tag[^7] = 3;
		var data = Nesting.Concat (ProgramStream (), tag);

		TaglessFixtures.AssertStoresNoTag (MpegPsFile.Read (data).File!);
	}

	[TestMethod]
	public void Read_ApeSizeLongerThanTheFile_FindsNoAppendedTag ()
	{
		var ape = TestBuilders.Ape.CreateTag (title: "Ape");
		// TagSize in the APE footer (bytes 12 to 15 of the last 32) claims 2 GiB.
		ape[^20] = 0x00;
		ape[^19] = 0x00;
		ape[^18] = 0x00;
		ape[^17] = 0x80;
		var data = Nesting.Concat (ProgramStream (), Appended ("Lost"), ape);

		var result = MpegPsFile.Read (data);
		var streamed = MediaFile.Read (new MemoryStream (data), "clip.mpg");

		Assert.IsTrue (result.IsSuccess, result.Error);
		TaglessFixtures.AssertStoresNoTag (result.File!);
		TaglessFixtures.AssertStoresNoTag ((IMediaFile)streamed.File!);
	}

	[TestMethod]
	public void Read_ApeHeaderAtTheEnd_IsNotAnApeFooter ()
	{
		// 32 bytes with the APE header bit (29) set, sized as if they were a whole tag. A header
		// has a footer's layout but is not one, so nothing before it is an appended tag.
		var header = new byte[32];
		"APETAGEX"u8.CopyTo (header);
		header[8] = 0xD0;
		header[9] = 0x07;
		header[12] = 32;
		header[23] = 0x20;
		var data = Nesting.Concat (ProgramStream (), Appended ("Hidden"), header);

		TaglessFixtures.AssertStoresNoTag (MpegPsFile.Read (data).File!);
	}

	[TestMethod]
	public void Read_FooterWithoutTheFooterFlag_IsStreamData ()
	{
		// Header flag d (3.1) says a footer is present; a "3DI" copy of a header without it is not a footer.
		var tag = Appended ("Flagless");
		tag[5] = 0x00;
		tag[^5] = 0x00;
		var data = Nesting.Concat (ProgramStream (), tag);

		TaglessFixtures.AssertStoresNoTag (MpegPsFile.Read (data).File!);
	}

	[TestMethod]
	public void Read_FooterReachingIntoThePrependedTag_IsIgnored ()
	{
		// A prepended tag whose PRIV frame holds bytes that look like an appended tag's header,
		// and a footer at the end of the file that measures back to them. The appended tag may
		// not start before the stream, so the footer is stream data.
		var stream = ProgramStream ();
		byte[] owner = [(byte)'x', 0x00];
		var frameSize = owner.Length + TestConstants.Id3v2.HeaderSize;
		var frameHeader = TestBuilders.Id3v2.CreateFrameHeader ("PRIV", frameSize, 4);
		var bodySize = frameHeader.Length + frameSize;
		var tagHeader = TestBuilders.Id3v2.CreateHeader (4, 0, 0, (uint)bodySize);
		var fakeAt = tagHeader.Length + frameHeader.Length + owner.Length;
		var length = tagHeader.Length + bodySize + stream.Length + 10;
		var size = length - fakeAt - 20;
		var fake = TestBuilders.Id3v2.CreateHeader (4, 0, 0x10, (uint)size);
		var footer = TestBuilders.Id3v2.CreateFooter (4, 0, 0x10, (uint)size);
		var data = Nesting.Concat (tagHeader, frameHeader, owner, fake, stream, footer);
		Assert.AreEqual (length, data.Length);

		var result = MpegPsFile.Read (data);
		var streamed = MediaFile.Read (new MemoryStream (data), "clip.mpg");

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual (TimeSpan.FromSeconds (2), result.File!.Duration);
		CollectionAssert.AreEqual (data, result.File.Render (data).ToArray ());
	}

	[TestMethod]
	public void Read_FooterClaimingMoreThanTheFile_IsStreamData ()
	{
		var tag = Appended ("Huge");
		// A syncsafe size of 256 MiB in the footer only.
		for (var i = tag.Length - 4; i < tag.Length; i++)
			tag[i] = 0x7F;
		var data = Nesting.Concat (ProgramStream (), tag);

		var result = MpegPsFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		TaglessFixtures.AssertStoresNoTag (result.File!);
	}

	[TestMethod]
	public void Read_FooterOverlappingThePrependedTag_IsStreamData ()
	{
		// A 3DI footer whose size reaches back into the prepended tag.
		var front = Id3v2 ("Front");
		var footer = Appended ("x").AsSpan (^10).ToArray ();
		var size = front.Length + 4;
		Kit.Syncsafe.Write (footer.AsSpan (6), size);
		var data = Nesting.Concat (front, ProgramStream (), footer);

		var file = MpegPsFile.Read (data).File!;

		Assert.AreEqual ("Front", file.Tag!.Title);
	}

	[TestMethod]
	public void Read_StreamPathsAgreeWithTheSpan ()
	{
		var ape = TestBuilders.Ape.CreateTag (title: "Ape");
		foreach (var data in new[] {
			Nesting.Concat (ProgramStream (), Appended ("A"), TestBuilders.Id3v1.CreateTag ("F")),
			Nesting.Concat (ProgramStream (), Appended ("B"), ape, TestBuilders.Id3v1.CreateTag ("F")),
			Nesting.Concat (Id3v2 ("Front"), ProgramStream (), Appended ("C"))
		}) {
			var span = MpegPsFile.Read (data).File!;
			var streamed = (MpegPsFile)MediaFile.Read (new MemoryStream (data), "clip.mpg").File!;
			var asyncRead = (MpegPsFile)MediaFile.ReadAsync (new MemoryStream (data), "clip.mpg").GetAwaiter ().GetResult ().File!;

			Assert.AreEqual (span.Tag!.Title, streamed.Tag!.Title);
			Assert.AreEqual (span.Tag.Title, asyncRead.Tag!.Title);
			Assert.AreEqual (span.Duration, streamed.Duration);
			Assert.AreEqual (span.Duration, asyncRead.Duration);
			CollectionAssert.AreEqual (span.Render (data).ToArray (), streamed.Render (data).ToArray ());
			CollectionAssert.AreEqual (span.Render (data).ToArray (), asyncRead.Render (data).ToArray ());
		}
	}

	[TestMethod]
	public async Task ReadFromFile_AppendedTag_IsTheId3v2Tag ()
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/clip.mpg", Nesting.Concat (ProgramStream (), Appended ("Disk"), TestBuilders.Id3v1.CreateTag ("F")));

		Assert.AreEqual ("Disk", MpegPsFile.ReadFromFile ("/clip.mpg", fs).File!.Tag!.Title);
		Assert.AreEqual ("Disk", (await MpegPsFile.ReadFromFileAsync ("/clip.mpg", fs)).File!.Tag!.Title);
	}

	[TestMethod]
	public void Render_ChangedAppendedTag_IsRewrittenInPlaceAsTheOnlyTag ()
	{
		var stream = ProgramStream ();
		var data = Nesting.Concat (stream, Appended ("Old"), TestBuilders.Id3v1.CreateTag ("Old"));
		var file = MpegPsFile.Read (data).File!;

		file.Tag!.Title = "New";
		var rendered = file.Render (data).ToArray ();

		Assert.AreEqual (1, Count (rendered, "ID3"u8), "one ID3v2 tag");
		Assert.AreEqual (1, Count (rendered, "3DI"u8), "with its footer");
		CollectionAssert.AreEqual (stream, rendered.AsSpan (0, stream.Length).ToArray ());
		var reread = MpegPsFile.Read (rendered).File!;
		Assert.AreEqual ("New", reread.Id3v2Tag!.Title);
		Assert.AreEqual ("New", reread.Id3v1Tag!.Title);
		Assert.AreEqual (0, reread.Id3v2Size);
	}

	[TestMethod]
	public void Render_ChangedAppendedTagBeforeApe_KeepsTheApeTagAfterIt ()
	{
		var stream = ProgramStream ();
		var ape = TestBuilders.Ape.CreateTag (title: "Ape");
		var data = Nesting.Concat (stream, Appended ("Old"), ape, TestBuilders.Id3v1.CreateTag ("Old"));
		var file = MpegPsFile.Read (data).File!;

		file.Id3v2Tag!.Title = "New";
		var rendered = file.Render (data).ToArray ();

		var expectedTag = file.Id3v2Tag.Render (0, withFooter: true).ToArray ();
		CollectionAssert.AreEqual (Nesting.Concat (stream, expectedTag, ape, TestBuilders.Id3v1.CreateTag ("Old")), rendered);
		// The tag written out by hand (id3v2.4.0-structure §3.1 and §3.4, id3v2.4.0-frames §4.2): a header with the footer
		// flag 0x10, one TIT2 in UTF-8 (encoding $03) and the footer, with no padding, which a tag with a footer cannot have.
		var title = TestBuilders.Id3v2.CreateFrame ("TIT2", [3, .. "New"u8], 4);
		CollectionAssert.AreEqual (
			Nesting.Concat (
				TestBuilders.Id3v2.CreateHeader (4, 0, 0x10, (uint)title.Length),
				title,
				TestBuilders.Id3v2.CreateFooter (4, 0, 0x10, (uint)title.Length)),
			expectedTag);
	}

	[TestMethod]
	public void Render_UnchangedForeignAppendedTag_KeepsItsBytes ()
	{
		var data = Nesting.Concat (ProgramStream (), ForeignAppended, TestBuilders.Id3v1.CreateTag ("Footer"));
		var file = MpegPsFile.Read (data).File!;
		Assert.AreEqual ("Foot", file.Id3v2Tag!.Title);
		Assert.IsFalse (file.Id3v2Tag.Render (0, withFooter: true).Span.SequenceEqual (ForeignAppended), "renders differently");

		CollectionAssert.AreEqual (data, file.Render (data).ToArray ());
	}

	[TestMethod]
	public void Render_PrependedAndAppended_AppendedSupersedesAndOneTagIsWritten ()
	{
		// Section 5: for every new tag found the old one is discarded unless the update flag is set.
		var stream = ProgramStream ();
		var data = Nesting.Concat (Id3v2 ("Front"), stream, Appended ("Back"));
		var file = MpegPsFile.Read (data).File!;
		Assert.AreEqual ("Back", file.Tag!.Title);
		CollectionAssert.AreEqual (data, file.Render (data).ToArray (), "an unchanged save keeps both");

		file.Tag.Title = "Changed";
		var rendered = file.Render (data).ToArray ();

		Assert.AreEqual (1, Count (rendered, "ID3"u8));
		CollectionAssert.AreEqual (stream, rendered.AsSpan (0, stream.Length).ToArray ());
		Assert.AreEqual ("Changed", MpegPsFile.Read (rendered).File!.Tag!.Title);
	}

	[TestMethod]
	public void Read_AppendedUpdateTag_FallsBackToThePrependedTag ()
	{
		var front = new Id3v2Tag (Id3v2Version.V24) { Title = "Front", Album = "Front Album" }.Render ().ToArray ();
		var update = UpdateTag ("Back");
		var data = Nesting.Concat (front, ProgramStream (), update);
		var file = MpegPsFile.Read (data).File!;

		Assert.AreEqual ("Back", file.Tag!.Title);
		Assert.AreEqual ("Front Album", file.Tag.Album);

		file.Tag.Artist = "Both";
		var reread = MpegPsFile.Read (file.Render (data).ToArray ()).File!;

		Assert.AreEqual ("Back", reread.Tag!.Title);
		Assert.AreEqual ("Front Album", reread.Tag.Album);
		Assert.AreEqual ("Both", reread.Tag.Artist);
	}

	// The prepended tag holds only the title the edit clears, the appended update tag (ID3v2.4 structure §3.2) only an
	// album. The emptied prepended tag is left out (#269), and with no tag before it the appended one is no update:
	// the file starts with the program stream, and its one tag still reads the album.
	[TestMethod]
	public void Render_EmptiedPrependedTagBeforeAnUpdateTag_IsLeftOut ()
	{
		var front = new Id3v2Tag (Id3v2Version.V24) { Title = "Front" }.Render ().ToArray ();
		var data = Nesting.Concat (front, ProgramStream (), UpdateTagOf (new Id3v2Tag (Id3v2Version.V24) { Album = "Back" }));
		var file = MpegPsFile.Read (data).File!;

		file.Tag!.Title = null;

		var rendered = file.Render (data).ToArray ();
		CollectionAssert.AreEqual (ProgramStream ().AsSpan (0, 4).ToArray (), rendered.AsSpan (0, 4).ToArray (), "a tag is still in front");
		Assert.AreEqual (1, Count (rendered, "ID3"u8) + Count (rendered, "3DI"u8) - 1, "one tag, header and footer");
		Assert.AreEqual ("Back", MpegPsFile.Read (rendered).File!.Tag!.Album);
	}

	[TestMethod]
	public void Render_AppendedTagReplacedByV23_MovesToTheFront ()
	{
		var stream = ProgramStream ();
		var data = Nesting.Concat (stream, Appended ("Old"), TestBuilders.Id3v1.CreateTag ("F"));
		var file = MpegPsFile.Read (data).File!;

		// A v2.3 tag has no footer, so it cannot be found at the end (section 3.4).
		file.Id3v2Tag = new Id3v2Tag (Id3v2Version.V23) { Title = "Three" };
		var rendered = file.Render (data).ToArray ();

		Assert.AreEqual (1, Count (rendered, "ID3"u8));
		Assert.AreEqual (0, Count (rendered, "3DI"u8));
		var reread = MpegPsFile.Read (rendered).File!;
		Assert.AreEqual ("Three", reread.Id3v2Tag!.Title);
		Assert.IsTrue (reread.Id3v2Size > 0);
		CollectionAssert.AreEqual (stream, rendered.AsSpan (reread.Id3v2Size, stream.Length).ToArray ());
	}

	[TestMethod]
	public void Render_AppendedTagRemoved_LeavesNoId3v2 ()
	{
		var stream = ProgramStream ();
		var data = Nesting.Concat (Id3v2 ("Front"), stream, Appended ("Back"), TestBuilders.Id3v1.CreateTag ("F"));
		var file = MpegPsFile.Read (data).File!;

		file.Id3v2Tag = null;
		var rendered = file.Render (data).ToArray ();

		CollectionAssert.AreEqual (Nesting.Concat (stream, TestBuilders.Id3v1.CreateTag ("F")), rendered);
	}

	// An edit that empties the update tag leaves the tag it updated (ID3v2.4 §5): the save drops the empty update tag
	// (#269) and writes the tag in front as it was, as main did; exiftool reads that tag's title from the input.
	[TestMethod]
	public void SaveToFile_EmptiedUpdateTag_KeepsTheTagInFront ()
	{
		var fs = new MockFileSystem ();
		var front = new Id3v2Tag (Id3v2Version.V24) { Title = "Front" }.Render ().ToArray ();
		fs.AddFile ("/clip.mpg", Nesting.Concat (front, ProgramStream (), UpdateTagOf (new Id3v2Tag (Id3v2Version.V24) { Album = "Back" })));
		var file = MpegPsFile.ReadFromFile ("/clip.mpg", fs).File!;

		file.Tag!.Album = null;
		Assert.IsTrue (file.SaveToFile ().IsSuccess);
		var first = fs.ReadAllBytes ("/clip.mpg");
		Assert.IsTrue (file.SaveToFile ().IsSuccess);
		var second = fs.ReadAllBytes ("/clip.mpg");

		CollectionAssert.AreEqual (Nesting.Concat (front, ProgramStream ()), first, "the tag in front as it was, then the stream");
		Assert.AreEqual ("Front", file.Id3v2Tag?.Title, "the object holds the tag a fresh read of the saved file holds");
		CollectionAssert.AreEqual (first, second, "a second save with no edit writes what the first wrote");
	}

	// A tag read empty in front of an update tag is written back (#269), on every save: after a save over the source the
	// object reads the tag in front as a fresh read of the saved file does, empty as read, not emptied by an edit.
	[TestMethod]
	public void SaveToFile_TwiceWithNoEdit_KeepsAnEmptyTagInFrontOfAnUpdateTag ()
	{
		var fs = new MockFileSystem ();
		byte[] emptyFront = [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 0, 0];
		fs.AddFile ("/clip.mpg", Nesting.Concat (emptyFront, ProgramStream (), UpdateTag ("Back")));
		var file = MpegPsFile.ReadFromFile ("/clip.mpg", fs).File!;

		Assert.IsTrue (file.SaveToFile ().IsSuccess);
		var first = fs.ReadAllBytes ("/clip.mpg");
		Assert.IsTrue (file.SaveToFile ().IsSuccess);
		var second = fs.ReadAllBytes ("/clip.mpg");

		CollectionAssert.AreEqual ("ID3"u8.ToArray (), first.AsSpan (0, 3).ToArray (), "the first save keeps the tag in front");
		CollectionAssert.AreEqual (first, second, "a second save with no edit writes what the first wrote");
		Assert.AreEqual ("Back", MpegPsFile.Read (second).File!.Tag!.Title);
	}

	[TestMethod]
	public void SaveToFile_AppendedTag_WritesOneTag ()
	{
		var fs = new MockFileSystem ();
		var stream = ProgramStream ();
		fs.AddFile ("/clip.mpg", Nesting.Concat (stream, Appended ("Old"), TestBuilders.Id3v1.CreateTag ("Old")));
		var file = MpegPsFile.ReadFromFile ("/clip.mpg", fs).File!;
		file.EnsureId3v2Tag ().Title = "Saved";

		Assert.IsTrue (file.SaveToFile ().IsSuccess);

		var written = fs.ReadAllBytes ("/clip.mpg");
		Assert.AreEqual (1, Count (written, "ID3"u8));
		Assert.AreEqual ("Saved", MpegPsFile.Read (written).File!.Tag!.Title);
	}

	internal static byte[] Appended (string title) =>
		new Id3v2Tag (Id3v2Version.V24) { Title = title }.Render (0, withFooter: true).ToArray ();

	// A v2.4 tag with a footer and a TIT2 "Foot" whose read-only status flag is set (4.1.1 flag c),
	// which this library renders with the flags cleared.
	static readonly byte[] ForeignAppended = Nesting.Concat (
		TestBuilders.Id3v2.CreateHeader (4, 0, 0x10, 15),
		TestBuilders.Id3v2.CreateFrame ("TIT2", [0, .. "Foot"u8], 4, statusFlags: 0x20),
		TestBuilders.Id3v2.CreateFooter (4, 0, 0x10, 15));

	// A v2.4 tag with a footer and an extended header whose "tag is an update" flag is set
	// (ID3v2.4 structure 3.2: size 7 including itself, one flag byte %0b000000, flag data length $00).
	internal static byte[] UpdateTag (string title, int flagBytes = 1, byte flags = 0x40) =>
		UpdateTagOf (new Id3v2Tag (Id3v2Version.V24) { Title = title }, flagBytes, flags);

	internal static byte[] UpdateTagOf (Id3v2Tag tag, int flagBytes = 1, byte flags = 0x40)
	{
		var plain = tag.Render (0, withFooter: true).ToArray ();
		var body = plain.AsSpan (10, plain.Length - 20).ToArray ();
		var extended = TestBuilders.Id3v2.CreateExtendedHeader ((byte)flagBytes, flags);
		var size = (uint)(extended.Length + body.Length);
		return Nesting.Concat (TestBuilders.Id3v2.CreateHeader (4, 0, 0x50, size), extended, body, TestBuilders.Id3v2.CreateFooter (4, 0, 0x50, size));
	}

	internal static int Count (byte[] data, ReadOnlySpan<byte> needle) => TagLibSharp2.Tests.Kit.Bytes.Count (data, needle);
}
