// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// An Ogg FLAC file's PICTURE metadata packets (RFC 9639 §8.8, carried one block per packet by the Ogg mapping) are its
/// pictures, as a native FLAC file's PICTURE blocks are (#284): every read entry point shows them in
/// <see cref="Tag.Pictures"/>, a set replaces them, and a clear or an empty set removes them, so no reader is left showing
/// an old cover. A save with no edit writes the file as it was.
/// </summary>
[TestClass]
[TestCategory ("Ogg")]
public sealed class OggFlacPictureTests
{
	const string Source = "/source.oga";
	const string Target = "/out.oga";

	static readonly FlacPicture Front = new ("image/png", PictureType.FrontCover, "front", new BinaryData ([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]), 1, 1, 24, 0);
	static readonly FlacPicture Back = new ("image/jpeg", PictureType.BackCover, "back", new BinaryData ([0xFF, 0xD8, 0xFF, 9, 8, 7]), 2, 2, 24, 0);
	static readonly FlacPicture Embedded = new ("image/gif", PictureType.Artist, "in comment", new BinaryData ([0x47, 0x49, 0x46, 5, 5]), 3, 3, 8, 0);

	static readonly int[] PicturesInPlace = [4, 2, 6, 6, 1];
	static readonly int[] CommentPicturePadding = [4, 6, 1];
	static readonly int[] PicturesAfterComment = [4, 6, 2, 1];
	static readonly int[] ApplicationThenPicture = [4, 2, 6, 1];

	static readonly string[] Entries = ["data", "stream", "noseek", "path", "async-path", "format-span", "format-path"];
	static readonly string[] Edits = ["read", "add", "replace", "remove", "clear", "noop", "title", "comment-only"];

	public static IEnumerable<object[]> Rows () =>
		Entries.SelectMany (entry => Edits.Select (edit => new object[] { entry, edit }));

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void PicturePackets_AreThePictures (string entry, string edit)
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original");
		using var file = Open (original, entry, out var files);
		var tag = file.Tag!;
		CollectionAssert.AreEqual (new[] { Describe (Front) }, tag.Pictures.Select (Describe).ToArray (), "read");
		if (edit == "read")
			return;

		FlacPicture[] expected = edit switch {
			"add" => [Front, Back],
			"replace" => [Back],
			"remove" or "clear" => [],
			_ => [Front],
		};
		switch (edit) {
			case "add":
				tag.Pictures = [.. tag.Pictures, Back];
				break;
			case "replace":
				tag.Pictures = [Back];
				break;
			case "remove":
				tag.Pictures = [];
				break;
			case "clear":
				tag.Clear ();
				break;
			case "title":
				tag.Title = "Changed";
				break;
			case "comment-only":
				tag.Album = "Album";
				break;
		}

		var result = file.SaveToFile (Target, original, files);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var saved = files.ReadAllBytes (Target);
		if (edit == "noop") {
			CollectionAssert.AreEqual (original, saved, "a save with no edit changed the file");
			return;
		}

		AssertWritten (saved, expected);
		var reread = OggFlacFile.Read (saved);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		CollectionAssert.AreEqual (expected.Select (Describe).ToArray (), reread.File!.Tag!.Pictures.Select (Describe).ToArray (), "reread");
		Assert.AreEqual (edit == "clear" ? null : edit == "title" ? "Changed" : "Original", reread.File.Tag!.Title);
		Assert.AreEqual (0, reread.File.VorbisComment?.Pictures.Length ?? 0, "a picture was written into the comment");
	}

	[TestMethod]
	[DataRow ("data")]
	[DataRow ("path")]
	public void BothStores_ReadMerged_AndASetKeepsEachPictureInItsStore (string entry)
	{
		var original = Build (pictures: [Front], commentPictures: [Embedded], title: "Original");
		using var file = Open (original, entry, out var files);
		CollectionAssert.AreEqual (new[] { Describe (Front), Describe (Embedded) }, file.Tag!.Pictures.Select (Describe).ToArray ());

		// The field read stays a field; the new picture is a PICTURE packet and replaces the packet left out.
		file.Tag.Pictures = [Back, file.Tag.Pictures[1]];
		Assert.IsTrue (file.SaveToFile (Target, original, files).IsSuccess);
		var saved = files.ReadAllBytes (Target);
		var packets = MetadataPackets (saved).Where (p => (p[0] & 0x7F) == 6).Select (p => Describe (FlacPicture.Read (p.AsSpan (4)).Picture!)).ToArray ();
		CollectionAssert.AreEqual (new[] { Describe (Back) }, packets);
		var reread = OggFlacFile.Read (saved).File!;
		CollectionAssert.AreEqual (new[] { Describe (Embedded) }, reread.VorbisComment!.Pictures.Select (Describe).ToArray ());
		CollectionAssert.AreEqual (new[] { Describe (Back), Describe (Embedded) }, reread.Tag!.Pictures.Select (Describe).ToArray ());
	}

	[TestMethod]
	public void BothStores_Clear_RemovesEveryPicture ()
	{
		var original = Build (pictures: [Front], commentPictures: [Embedded], title: "Original");
		using var file = OggFlacFile.Read (original).File!;
		file.Tag!.Clear ();
		var saved = file.Render (original);
		AssertWritten (saved, []);
		Assert.IsEmpty (OggFlacFile.Read (saved).File!.Tag!.Pictures);
	}

	[TestMethod]
	public void APictureOnAFileWithNone_IsWrittenAsAPicturePacket ()
	{
		var original = Build (pictures: [], commentPictures: [], title: "Original");
		using var file = OggFlacFile.Read (original).File!;
		file.Tag!.Pictures = [Front];
		var saved = file.Render (original);
		AssertWritten (saved, [Front]);
	}

	[TestMethod]
	public void ACommentCreatedByTheView_CountsInTheHeaderPackets ()
	{
		// The mapping's first packet counts the header packets after it; a save that adds or drops one keeps it true.
		var original = Build (pictures: [], commentPictures: [], title: null, withComment: false);
		Assert.AreEqual (1, DeclaredHeaderPackets (original));
		using var file = OggFlacFile.Read (original).File!;
		file.Tag!.Title = "New";
		var saved = file.Render (original);
		Assert.AreEqual (2, MetadataPackets (saved).Count);
		Assert.AreEqual (2, DeclaredHeaderPackets (saved));

		// The mapping needs a VORBIS_COMMENT first, so the emptied comment is written empty, not dropped.
		file.Tag.Title = null;
		var emptied = file.Render (saved);
		Assert.AreEqual (2, MetadataPackets (emptied).Count);
		Assert.AreEqual (2, DeclaredHeaderPackets (emptied));
	}

	// Ogg FLAC mapping: "The first of these [header packets] must be a VORBIS_COMMENT block." A file with no comment
	// (one removed, or read without one) is written with an empty comment first, and the count covers it.
	[TestMethod]
	[DataRow (true, "remove")]
	[DataRow (false, "none")]
	public void AFileWithoutAComment_IsWrittenWithACommentFirst (bool withComment, string how)
	{
		var original = Build (pictures: [], commentPictures: [], title: "Original", withComment: withComment);
		using var file = OggFlacFile.Read (original).File!;
		if (how == "remove")
			file.RemoveVorbisComment ();
		file.Tag!.Pictures = [Front];

		var saved = file.Render (original);

		var packets = MetadataPackets (saved);
		CollectionAssert.AreEqual (CommentPicturePadding, packets.Select (p => p[0] & 0x7F).ToArray ());
		Assert.AreEqual (3, DeclaredHeaderPackets (saved));
		Assert.IsNull (file.VorbisComment, "the render stored the comment it wrote");
		AssertWritten (saved, [Front]);
	}

	// The mapping's first packet is at least 51 bytes: 0x7F "FLAC", the version, the count, "fLaC", a block header and
	// the 34-byte STREAMINFO. A shorter one, in bytes a span save is given or a file read, fails without throwing.
	[TestMethod]
	[DataRow (1)]
	[DataRow (8)]
	[DataRow (9)]
	[DataRow (50)]
	public void AFirstPacketShorterThanTheMappingHeader_FailsWithoutThrowing (int length)
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original");
		var bad = WithShortFirstPacket (original, length);
		Assert.HasCount (original.Length, bad);
		using var file = OggFlacFile.Read (original).File!;
		file.Tag!.Title = "Changed";

		Assert.IsEmpty (file.Render (bad));
		var files = new MockFileSystem ();
		var result = file.SaveToFile (Target, bad, files);
		Assert.IsFalse (result.IsSuccess);
		Assert.IsFalse (files.FileExists (Target));
		Assert.IsFalse (OggFlacFile.Read (bad).IsSuccess);
		Assert.IsFalse (MediaFile.Read (new MemoryStream (bad, writable: false), "x.oga").IsSuccess);
		Assert.IsFalse (MediaFile.Read (new NoSeek (bad), "x.oga").IsSuccess);
	}

	// The first page with its packet cut to length bytes, and zeros at the end so the bytes are as long as the file.
	static byte[] WithShortFirstPacket (byte[] original, int length) => WithFirstPacket (original, Packets (original)[0][..length]);

	// The file with packet as its first packet, in a well-formed first page (lacing and CRC), so a walk reaches it; zeros
	// at the end keep a shorter result as long as the file, as a span save needs.
	static byte[] WithFirstPacket (byte[] original, byte[] packet)
	{
		var firstPage = 27 + original[26] + original.AsSpan (27, original[26]).ToArray ().Sum (b => b);
		var page = OggPageHelper.BuildOggPage ([packet], OggPageFlags.BeginOfStream, 0, 0x1234, 0);
		return [.. page, .. original.AsSpan (firstPage), .. new byte[Math.Max (0, firstPage - page.Length)]];
	}

	// Every cut and every changed byte of the mapping's first packet, in a page a walk accepts: a read, a render and a
	// span save of each fail or succeed, and never throw.
	[TestMethod]
	public void HostileFirstPackets_NeverThrow ()
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original");
		var header = Packets (original)[0];
		void Run (byte[] packet)
		{
			var bytes = WithFirstPacket (original, packet);
			_ = OggFlacFile.Read (bytes);
			_ = MediaFile.Read (new MemoryStream (bytes, writable: false), "x.oga");
			using var f = OggFlacFile.Read (original).File!;
			f.Tag!.Pictures = [Back];
			f.Render (bytes);
			f.SaveToFile (Target, bytes, new MockFileSystem ());
		}

		Kit.Hostile.EveryTruncation (header, Run);
		Kit.Hostile.ByteFlips (header, Run);
	}

	// A count the file gives wrongly, or 0 (not given), is kept while a save writes as many packets as it read, so a
	// save that changes no packet changes no byte; a save that writes another number writes it, unless it was 0.
	[TestMethod]
	[DataRow (5, 5, 2)]
	[DataRow (0, 0, 0)]
	public void AHeaderCountTheFileGives_IsKeptUntilThePacketsChange (int declared, int afterTitle, int afterRemove)
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original", declaredPackets: (ushort)declared);
		using var file = OggFlacFile.Read (original).File!;
		file.Tag!.Title = "Changed";
		var titled = file.Render (original);
		Assert.AreEqual (afterTitle, DeclaredHeaderPackets (titled));

		file.Tag.Pictures = [];
		Assert.AreEqual (afterRemove, DeclaredHeaderPackets (file.Render (original)));
	}

	// After a save over its source the object describes the file it wrote, so a second save counts against that file's
	// packets, as a fresh read of it does: a count the original gave wrongly (5 for 3 packets) was made true by the first
	// save (4), and the second, back to 3 packets, writes 3, not the original's 5 it would keep against the original's
	// own 3 packets (#284).
	[TestMethod]
	[DataRow ("format-path", false)]
	[DataRow ("format-path", true)]
	[DataRow ("path", false)]
	[DataRow ("async-path", true)]
	[DataRow ("data", false)]
	[DataRow ("data", true)]
	[DataRow ("format-span", false)]
	[DataRow ("format-span", true)]
	public void ASecondSaveOverTheSource_CountsAgainstTheFileTheFirstWrote (string entry, bool async)
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original", declaredPackets: 5);
		Assert.HasCount (3, MetadataPackets (original));
		using var held = Open (original, entry, out var files);
		held.Tag!.Pictures = [Front, Back];
		Assert.IsTrue (SaveOver (held, files, async).IsSuccess, "first save");
		var afterFirst = files.ReadAllBytes (Source);
		Assert.AreEqual (4, DeclaredHeaderPackets (afterFirst));

		held.Tag.Pictures = [Front];
		Assert.IsTrue (SaveOver (held, files, async).IsSuccess, "second save");

		using var fresh = Open (afterFirst, entry, out var freshFiles);
		fresh.Tag!.Pictures = [Front];
		Assert.IsTrue (SaveOver (fresh, freshFiles, async).IsSuccess, "fresh save");
		var saved = files.ReadAllBytes (Source);
		Assert.AreEqual (MetadataPackets (saved).Count, DeclaredHeaderPackets (saved));
		CollectionAssert.AreEqual (freshFiles.ReadAllBytes (Source), saved);
	}

	static FileWriteResult SaveOver (OggFlacFile file, MockFileSystem files, bool async) =>
		async ? file.SaveToFileAsync (Source, files).GetAwaiter ().GetResult () : file.SaveToFile (Source, files);

	// A save that leaves no picture leaves the file no PICTURE packet, so a picture set after it goes where a fresh read
	// of that file puts one, after the comment, not where the file once held one.
	[TestMethod]
	[DataRow ("format-path")]
	[DataRow ("path")]
	[DataRow ("data")]
	[DataRow ("format-span")]
	[DataRow ("async-path")]
	public void APictureSetAfterASaveThatRemovedThem_GoesWhereAFreshReadPutsIt (string entry)
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original", application: true);
		CollectionAssert.AreEqual (ApplicationThenPicture, MetadataPackets (original).Select (p => p[0] & 0x7F).ToArray ());
		using var held = Open (original, entry, out var files);
		held.Tag!.Pictures = [];
		Assert.IsTrue (held.SaveToFile (Source, files).IsSuccess, "first save");
		var afterFirst = files.ReadAllBytes (Source);
		held.Tag.Pictures = [Back];
		Assert.IsTrue (held.SaveToFile (Source, files).IsSuccess, "second save");

		using var fresh = Open (afterFirst, entry, out var freshFiles);
		fresh.Tag!.Pictures = [Back];
		Assert.IsTrue (fresh.SaveToFile (Source, freshFiles).IsSuccess, "fresh save");
		CollectionAssert.AreEqual (freshFiles.ReadAllBytes (Source), files.ReadAllBytes (Source));
	}

	// A save elsewhere leaves the source's PICTURE packet where it was, so a picture set after it goes into that slot on
	// a save over the source, as a fresh read of the source puts it.
	[TestMethod]
	[DataRow ("format-path")]
	[DataRow ("path")]
	[DataRow ("data")]
	[DataRow ("format-span")]
	[DataRow ("async-path")]
	public void APictureSetAfterASaveElsewhereThatRemovedThem_GoesWhereAFreshReadOfTheSourcePutsIt (string entry)
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original", application: true);
		using var held = Open (original, entry, out var files);
		held.Tag!.Pictures = [];
		Assert.IsTrue (held.SaveToFile (Target, original, files).IsSuccess, "save elsewhere");
		held.Tag.Pictures = [Back];
		Assert.IsTrue (held.SaveToFile (Source, original, files).IsSuccess, "save over the source");

		using var fresh = Open (original, entry, out var freshFiles);
		fresh.Tag!.Pictures = [Back];
		Assert.IsTrue (fresh.SaveToFile (Source, original, freshFiles).IsSuccess, "fresh save");
		var saved = files.ReadAllBytes (Source);
		CollectionAssert.AreEqual (ApplicationThenPicture, MetadataPackets (saved).Select (p => p[0] & 0x7F).ToArray ());
		CollectionAssert.AreEqual (freshFiles.ReadAllBytes (Source), saved);
	}

	// A copy with no edit writes the bytes the object holds, so there is nothing to take from it and nothing to read
	// back: the save reads neither file, and the object keeps its walk.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void ACopyWithNoEdit_ReadsNothingBack (bool async)
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original");
		var files = new Kit.CountingFileSystem ();
		files.AddFile (Source, original);
		using var file = OggFlacFile.ReadFromFile (Source, files).File!;
		var read = files.BytesRead;
		var walks = file.PacketWalkCount;

		var result = async ? file.SaveToFileAsync (Target, files).GetAwaiter ().GetResult () : file.SaveToFile (Target, files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (read, files.BytesRead, "bytes read back");
		Assert.AreEqual (walks, file.PacketWalkCount, "walks");
	}

	// A read that holds no copy of the file (a path read through MediaFile streams it) does not start to hold one when a
	// span save over its source writes the file.
	[TestMethod]
	public void AReadThatHoldsNoBytes_HoldsNoneAfterASpanSaveOverTheSource ()
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original");
		var audio = original[^5..];
		using var held = Open (original, "path", out var files);
		Assert.IsNull (Kit.Retention.Find (held, audio), "the path read holds the audio");
		held.Tag!.Title = "Changed";

		Assert.IsTrue (held.SaveToFile (Source, original, files).IsSuccess);

		Assert.IsNull (Kit.Retention.Find (held, audio), "the save left the object holding the file");
	}

	[TestMethod]
	public void ASkipRead_RendersWhatAFullReadWithoutPicturesRenders ()
	{
		var original = Build (pictures: [Front, Back], commentPictures: [Embedded], title: "Original", rawPicture: [1, 2, 3, 4, 5]);
		using var full = OggFlacFile.Read (original).File!;
		full.Tag!.Pictures = [];
		var expected = full.Render (original);

		var skip = MediaFile.ReadFromData (original, new MediaReadOptions { SkipPictures = true }, "x.oga");
		Assert.IsTrue (skip.IsSuccess, skip.Error);
		var skipped = (OggFlacFile)skip.File!;
		Assert.IsEmpty (skipped.Tag!.Pictures);
		CollectionAssert.AreEqual (expected, skipped.Render (original));
	}

	// A PICTURE packet whose fields do not fill it exactly is not a picture (RFC 9639 §8.8 gives every length): too
	// short to parse, or a whole picture followed by bytes the picture does not hold.
	public static IEnumerable<object[]> Unparsed () => [
		[new byte[] { 1, 2, 3, 4, 5 }],
		[(byte[])[.. Front.RenderContent ().ToArray (), 0xAA, 0xBB]],
	];

	[TestMethod]
	[DynamicData (nameof (Unparsed))]
	public void APicturePacketThatDoesNotParse_IsKeptByAnEditThatLeavesThePictures (byte[] raw)
	{
		var original = Build (pictures: [Front], commentPictures: [], title: "Original", rawPicture: raw);
		using var file = OggFlacFile.Read (original).File!;
		Assert.HasCount (1, file.Tag!.Pictures);
		file.Tag.Title = "Changed";
		file.Tag.Pictures = file.Tag.Pictures;
		Assert.AreEqual (2, OggFlacFile.Read (file.Render (original)).File!.MetadataBlockPayloads (6).Count, "an edit that leaves the pictures dropped a PICTURE packet");
		Assert.IsTrue (OggFlacFile.Read (file.Render (original)).File!.MetadataBlockPayloads (6).Exists (kept => kept.AsSpan ().SequenceEqual (raw)));

		// No picture leaves no cover a reader could still find; a clear the same.
		file.Tag.Pictures = [];
		Assert.IsEmpty (OggFlacFile.Read (file.Render (original)).File!.MetadataBlockPayloads (6), "an empty set kept a PICTURE packet");
		var onlyRaw = Build (pictures: [], commentPictures: [], title: "Original", rawPicture: raw);
		using var noPicture = OggFlacFile.Read (onlyRaw).File!;
		noPicture.Tag!.Pictures = [];
		Assert.IsEmpty (OggFlacFile.Read (noPicture.Render (onlyRaw)).File!.MetadataBlockPayloads (6), "an empty set on a file with no picture read kept its PICTURE packet");
		using var cleared = OggFlacFile.Read (original).File!;
		cleared.Tag!.Clear ();
		Assert.IsEmpty (OggFlacFile.Read (cleared.Render (original)).File!.MetadataBlockPayloads (6), "a clear kept a PICTURE packet");
	}

	[TestMethod]
	public void APictureRead_IsWrittenBackAsTheBytesItWasReadFrom ()
	{
		// A description that is not UTF-8 reads with replacement characters; a save that leaves the picture writes its
		// bytes as they were, not the picture rendered again.
		var raw = Front.RenderContent ().ToArray ();
		var at = raw.AsSpan ().IndexOf ("front"u8);
		raw[at] = 0xFF;
		var original = Build (pictures: [], commentPictures: [], title: "Original", rawPicture: raw);
		using var file = OggFlacFile.Read (original).File!;
		Assert.HasCount (1, file.Tag!.Pictures);
		file.Tag.Title = "Changed";
		file.Tag.Pictures = [.. file.Tag.Pictures, Back];

		var packets = MetadataPackets (file.Render (original)).Where (p => (p[0] & 0x7F) == 6).ToList ();

		CollectionAssert.AreEqual (raw, packets[0].AsSpan (4).ToArray ());
	}

	[TestMethod]
	public void Pictures_GoWhereTheFirstPictureWas_OrAfterTheComment ()
	{
		var withPicture = Build (pictures: [Front], commentPictures: [], title: "Original", application: true);
		using (var file = OggFlacFile.Read (withPicture).File!) {
			file.Tag!.Pictures = [Back, Front];
			CollectionAssert.AreEqual (PicturesInPlace, Types (file.Render (withPicture)));
		}

		var without = Build (pictures: [], commentPictures: [], title: "Original", application: true);
		using (var file = OggFlacFile.Read (without).File!) {
			file.Tag!.Pictures = [Back];
			CollectionAssert.AreEqual (PicturesAfterComment, Types (file.Render (without)));
		}

		static int[] Types (byte[] saved) => [.. MetadataPackets (saved).Select (p => p[0] & 0x7F)];
	}

	[TestMethod]
	public void HostileInput_NeverThrows ()
	{
		var original = Build (pictures: [Front], commentPictures: [Embedded], title: "Original");
		Kit.Hostile.EveryTruncation (original, bytes => {
			if (OggFlacFile.Read (bytes).File is { } f) {
				_ = f.Tag!.Pictures;
				f.Tag.Pictures = [Back];
				f.Render (bytes);
			}
		});
		Kit.Hostile.ByteFlips (original, bytes => {
			if (OggFlacFile.Read (bytes).File is { } f) {
				_ = f.Tag!.Pictures;
				f.Render (bytes);
			}
			MediaFile.Read (new MemoryStream (bytes, writable: false), "x.oga");
		});
	}

	// A span save parses the bytes it is given, not the bytes read: every cut and every changed byte of them fails or
	// saves, and never throws.
	[TestMethod]
	public void HostileBytes_GivenToASave_NeverThrow ()
	{
		var original = Build (pictures: [Front], commentPictures: [Embedded], title: "Original");
		Kit.Hostile.EveryTruncation (original, bytes => {
			using var f = OggFlacFile.Read (original).File!;
			f.Tag!.Pictures = [Back];
			f.Render (bytes);
			f.SaveToFile (Target, bytes, new MockFileSystem ());
		});
		Kit.Hostile.ByteFlips (original, bytes => {
			using var f = OggFlacFile.Read (original).File!;
			f.Tag!.Title = "Changed";
			f.SaveToFile (Target, bytes, new MockFileSystem ());
		});
	}

	static string Describe (IPicture picture) =>
		$"{picture.PictureType}/{picture.MimeType}/{picture.Description}/{Convert.ToHexString (picture.PictureData.ToArray ())}";

	// The saved file holds exactly these PICTURE packets, in order, no picture in the comment, the last packet flagged
	// last, and a first packet that counts the header packets after it.
	static void AssertWritten (byte[] saved, FlacPicture[] expected)
	{
		var packets = MetadataPackets (saved);
		var pictures = packets.Where (p => (p[0] & 0x7F) == 6).Select (p => FlacPicture.Read (p.AsSpan (4)).Picture!).ToArray ();
		CollectionAssert.AreEqual (expected.Select (Describe).ToArray (), pictures.Select (Describe).ToArray (), "PICTURE packets");
		for (var i = 0; i < packets.Count; i++)
			Assert.AreEqual (i == packets.Count - 1, (packets[i][0] & 0x80) != 0, $"last-block flag of packet {i}");
		Assert.AreEqual (packets.Count, DeclaredHeaderPackets (saved), "the first packet's header packet count");
		var decoded = OggFlacFile.Read (saved);
		Assert.IsTrue (decoded.IsSuccess, decoded.Error);
	}

	static int DeclaredHeaderPackets (byte[] file) => BinaryPrimitives.ReadUInt16BigEndian (Packets (file)[0].AsSpan (7, 2));

	static List<byte[]> MetadataPackets (byte[] file) =>
		[.. Packets (file).Skip (1).TakeWhile (p => p.Length > 0 && p[0] != 0xFF)];

	static List<byte[]> Packets (byte[] file)
	{
		var packets = new List<byte[]> ();
		var open = new List<byte> ();
		var position = 0;
		while (position + 27 <= file.Length) {
			Assert.IsTrue (file.AsSpan (position, 4).SequenceEqual ("OggS"u8), $"page at {position}");
			int segments = file[position + 26];
			var body = position + 27 + segments;
			for (var i = 0; i < segments; i++) {
				int lace = file[position + 27 + i];
				open.AddRange (file.AsSpan (body, lace).ToArray ());
				body += lace;
				if (lace < 255) {
					packets.Add ([.. open]);
					open.Clear ();
				}
			}
			position = body;
		}

		return packets;
	}

	static OggFlacFile Open (byte[] bytes, string entry, out MockFileSystem files)
	{
		files = new MockFileSystem ();
		files.AddFile (Source, bytes);
		if (entry == "format-span")
			return OggFlacFile.Read (bytes).File!;
		if (entry == "format-path")
			return OggFlacFile.ReadFromFile (Source, files).File!;
		var result = entry switch {
			"data" => MediaFile.ReadFromData (bytes, "x.oga"),
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), "x.oga"),
			"noseek" => MediaFile.Read (new NoSeek (bytes), "x.oga"),
			"path" => MediaFile.Read (Source, files),
			_ => MediaFile.ReadAsync (Source, files).GetAwaiter ().GetResult (),
		};
		Assert.IsTrue (result.IsSuccess, result.Error);
		return (OggFlacFile)result.File!;
	}

	/// <summary>
	/// An Ogg FLAC file: the mapping's first packet, a VORBIS_COMMENT packet unless <paramref name="withComment"/> is false (with <paramref name="commentPictures"/> as
	/// METADATA_BLOCK_PICTURE fields), an APPLICATION packet when <paramref name="application"/> is set, one PICTURE packet
	/// per picture, an optional PICTURE packet given as its bytes, a
	/// PADDING packet flagged last, and one audio page.
	/// </summary>
	internal static byte[] Build (FlacPicture[] pictures, FlacPicture[] commentPictures, string? title, byte[]? rawPicture = null, bool withComment = true, bool application = false, ushort? declaredPackets = null)
	{
		var blocks = new List<(byte Type, byte[] Data)> ();
		var comment = new VorbisComment ("test vendor") { Title = title };
		foreach (var picture in commentPictures)
			comment.AddPicture (picture);
		if (withComment)
			blocks.Add ((4, comment.Render ().ToArray ()));
		if (application)
			blocks.Add ((2, [(byte)'t', (byte)'e', (byte)'s', (byte)'t', 1, 2]));
		foreach (var picture in pictures)
			blocks.Add ((6, picture.RenderContent ().ToArray ()));
		if (rawPicture is not null)
			blocks.Add ((6, rawPicture));
		blocks.Add ((1, new byte[16]));

		using var output = new MemoryStream ();
		const uint serial = 0x1234;
		var header = HeaderPacket (declaredPackets ?? (ushort)blocks.Count);
		var first = OggPageHelper.BuildOggPage ([header], OggPageFlags.BeginOfStream, 0, serial, 0);
		output.Write (first);
		uint sequence = 1;
		for (var i = 0; i < blocks.Count; i++) {
			var (type, data) = blocks[i];
			var packet = new byte[4 + data.Length];
			packet[0] = (byte)(type | (i == blocks.Count - 1 ? 0x80 : 0));
			packet[1] = (byte)(data.Length >> 16);
			packet[2] = (byte)(data.Length >> 8);
			packet[3] = (byte)data.Length;
			data.CopyTo (packet, 4);
			var (pages, next) = OggPageHelper.BuildMultiPagePacket (packet, OggPageFlags.None, 0, serial, sequence);
			foreach (var page in pages)
				output.Write (page);
			sequence = next;
		}

		var audio = OggPageHelper.BuildOggPage ([[0xFF, 0xF8, 0xC9, 0x12, 0x00]], OggPageFlags.EndOfStream, 4096, serial, sequence);
		output.Write (audio);
		return output.ToArray ();
	}

	static byte[] HeaderPacket (ushort headerPackets)
	{
		using var ms = new MemoryStream ();
		ms.WriteByte (0x7F);
		ms.Write ("FLAC"u8);
		ms.WriteByte (1);
		ms.WriteByte (0);
		ms.WriteByte ((byte)(headerPackets >> 8));
		ms.WriteByte ((byte)headerPackets);
		ms.Write ("fLaC"u8);
		ms.Write ([0x00, 0, 0, 34]);
		ms.Write ([0x10, 0x00, 0x10, 0x00]);
		ms.Write (new byte[6]);
		var packed = ((ulong)44100 << 44) | ((ulong)1 << 41) | ((ulong)15 << 36) | 4096UL;
		for (var i = 7; i >= 0; i--)
			ms.WriteByte ((byte)(packed >> (i * 8)));
		ms.Write (new byte[16]);
		return ms.ToArray ();
	}

	[TestMethod]
	public void FailedRender_LeavesEmptiedCreatedCommentAsItWas ()
	{
		var bytes = TagLibSharp2.Tests.Core.TaglessFixtures.All["oga"].Build ();
		using var oga = OggFlacFile.Read (bytes).File!;
		oga.Tag!.Title = "T";
		oga.VorbisComment!.Title = null;
		Assert.IsNotNull (oga.VorbisComment);

		var rendered = oga.Render (ReadOnlySpan<byte>.Empty);
		Assert.IsEmpty (rendered);
		Assert.IsNotNull (oga.VorbisComment);
	}

	sealed class NoSeek (byte[] data) : MemoryStream (data, writable: false)
	{
		public override bool CanSeek => false;

		public override long Length => throw new NotSupportedException ();

		public override long Position {
			get => throw new NotSupportedException ();
			set => throw new NotSupportedException ();
		}

		public override long Seek (long offset, SeekOrigin loc) => throw new NotSupportedException ();
	}

	static readonly byte[] MappingSignature = [0x7F, (byte)'F', (byte)'L', (byte)'A', (byte)'C'];

	// RFC 9639 §8.1: a metadata block header's top bit is set on the last metadata block only. A header-only Ogg FLAC
	// stream whose STREAMINFO is flagged last gets a VORBIS_COMMENT on save (the mapping requires one), so STREAMINFO,
	// at byte 13 of the mapping's first packet, is no longer last, and the comment is.
	[TestMethod]
	public void SynthesizedComment_TakesTheLastBlockFlagFromStreamInfo ()
	{
		var ident = TestBuilders.OggFlac.CreateIdentificationPacket (44100, 2, 16, 0, headerPacketCount: 0, lastMetadataBlock: true);
		var original = OggPageHelper.BuildOggPage ([ident], OggPageFlags.BeginOfStream | OggPageFlags.EndOfStream, 0, 0x8001, 0);
		var file = OggFlacFile.Read (original).File!;
		file.Tag!.Title = "X";

		var saved = file.Render (original).ToArray ();
		var mapping = saved.AsSpan ().IndexOf (MappingSignature);
		var comment = saved.AsSpan (mapping + 13 + 4 + 34).ToArray ().AsSpan ().IndexOf ((byte)0x84);

		Assert.AreEqual (0x00, saved[mapping + 13], "STREAMINFO still flagged last");
		Assert.IsGreaterThanOrEqualTo (0, comment, "no last-flagged VORBIS_COMMENT (0x84)");
	}
}
