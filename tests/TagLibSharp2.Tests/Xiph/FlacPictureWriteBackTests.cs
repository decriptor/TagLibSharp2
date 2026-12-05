// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Ogg;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

/// <summary>
/// The FLAC view's pictures (<see cref="FlacTag"/>, over a FLAC file's PICTURE blocks or an Ogg FLAC file's PICTURE
/// packets, and the comment's METADATA_BLOCK_PICTURE fields) are every picture the file holds: two pictures that
/// differ in any field, the description and the dimensions included, are two pictures, and only a picture in the
/// comment that is the same in every field as a PICTURE block is shown once. Writing back the list read, by a set or
/// a <see cref="Tag.CopyTo"/> into the same tag, changes neither store (rule 5, #284 review).
/// </summary>
[TestClass]
[TestCategory ("Xiph")]
public sealed class FlacPictureWriteBackTests
{
	static readonly BinaryData Image = new ([0xFF, 0xD8, 0xFF, 1, 2, 3, 4]);
	static readonly FlacPicture One = new ("image/jpeg", PictureType.FrontCover, "one", Image, 0, 0, 0, 0);
	static readonly FlacPicture Two = new ("image/jpeg", PictureType.FrontCover, "two", Image, 0, 0, 0, 0);
	static readonly FlacPicture Large = new ("image/jpeg", PictureType.FrontCover, "one", Image, 600, 600, 24, 0);
	static readonly FlacPicture Other = new ("image/png", PictureType.BackCover, "back", new BinaryData ([0x89, 0x50, 7]), 1, 1, 24, 0);

	// (blocks, comment, pictures the view shows)
	static readonly Dictionary<string, (FlacPicture[] Blocks, FlacPicture[] Comment, int Shown)> Cases = new () {
		["descriptions"] = ([One, Two], [], 2),
		["dimensions"] = ([One, Large], [], 2),
		["twins"] = ([One, One], [], 2),
		["comment"] = ([], [One], 1),
		["both"] = ([One], [Other], 2),
		["duplicate"] = ([One], [One], 1),
		["near-duplicate"] = ([One], [Two], 2),
	};

	static readonly string[] Formats = ["flac", "oga"];
	static readonly string[] Hows = ["set", "copyto"];
	static readonly string[] AddedOrder = ["one", "two", "back"];

	public static IEnumerable<object[]> Rows () =>
		from format in Formats
		from name in Cases.Keys
		from how in Hows
		select new object[] { format, name, how };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void WritingBackThePicturesRead_ChangesNothing (string format, string name, string how)
	{
		var (blocks, comment, shown) = Cases[name];
		var bytes = Make (format, blocks, comment);
		var expected = Render (Read (format, bytes), bytes);
		var file = Read (format, bytes);
		var tag = ((IMediaFile)file).Tag!;
		Assert.HasCount (shown, tag.Pictures, "the pictures the view shows");

		if (how == "set")
			tag.Pictures = tag.Pictures;
		else
			tag.CopyTo (tag, TagCopyOptions.Pictures);

		CollectionAssert.AreEqual (expected, Render (file, bytes), $"{format} {name}: writing back the pictures read changed the file");
		if (format == "oga")
			CollectionAssert.AreEqual (bytes, expected, "an Ogg FLAC save with no edit changes no byte");
	}

	[TestMethod]
	[DataRow ("flac")]
	[DataRow ("oga")]
	public void ASetThatDropsOnePicture_DropsItFromItsOwnStoreOnly (string format)
	{
		var bytes = Make (format, [One], [Other]);

		var keepComment = Read (format, bytes);
		((IMediaFile)keepComment).Tag!.Pictures = [.. ((IMediaFile)keepComment).Tag!.Pictures.Where (p => p.Description == "back")];
		var (blocks, comment) = Stores (format, Render (keepComment, bytes));
		Assert.AreEqual (0, blocks);
		Assert.AreEqual (1, comment);

		var keepBlock = Read (format, bytes);
		((IMediaFile)keepBlock).Tag!.Pictures = [.. ((IMediaFile)keepBlock).Tag!.Pictures.Where (p => p.Description == "one")];
		(blocks, comment) = Stores (format, Render (keepBlock, bytes));
		Assert.AreEqual (1, blocks);
		Assert.AreEqual (0, comment);
	}

	// A field the getter hid behind an equal PICTURE block, set on its own, stays in the comment; the block goes.
	[TestMethod]
	[DataRow ("flac")]
	[DataRow ("oga")]
	public void AFieldSetOnItsOwn_StaysInTheComment (string format)
	{
		var bytes = Make (format, [One], [One]);
		var file = Read (format, bytes);
		var field = file switch {
			OggFlacFile ogg => ogg.VorbisComment!.PictureBlocks[0],
			FlacFile flac => flac.VorbisComment!.PictureBlocks[0],
			_ => throw new ArgumentOutOfRangeException (nameof (format)),
		};
		((IMediaFile)file).Tag!.Pictures = [field];

		Assert.AreEqual ((0, 1), Stores (format, Render (file, bytes)));
	}

	[TestMethod]
	[DataRow ("flac")]
	[DataRow ("oga")]
	public void ANewPicture_IsWrittenAsAPictureBlock (string format)
	{
		var bytes = Make (format, [One], [Other]);
		var file = Read (format, bytes);
		var tag = ((IMediaFile)file).Tag!;
		tag.Pictures = [.. tag.Pictures, Two];

		var saved = Render (file, bytes);

		Assert.AreEqual ((2, 1), Stores (format, saved));
		CollectionAssert.AreEqual (AddedOrder, ((IMediaFile)Read (format, saved)).Tag!.Pictures.Select (p => p.Description).ToArray ());
	}

	static byte[] Make (string format, FlacPicture[] blocks, FlacPicture[] comment)
	{
		if (format == "oga")
			return OggFlacPictureTests.Build (blocks, comment, "Title");

		var original = TestBuilders.Flac.CreateMinimal ();
		var file = FlacFile.Read (original).File!;
		var vorbis = new VorbisComment ("test vendor") { Title = "Title" };
		file.VorbisComment = vorbis;
		foreach (var picture in blocks)
			file.AddPicture (picture);
		vorbis.Pictures = comment;
		return file.Render (original).ToArray ();
	}

	static object Read (string format, byte[] bytes) =>
		format == "oga" ? OggFlacFile.Read (bytes).File! : FlacFile.Read (bytes).File!;

	static byte[] Render (object file, byte[] bytes) => file switch {
		OggFlacFile ogg => ogg.Render (bytes),
		FlacFile flac => flac.Render (bytes).ToArray (),
		_ => throw new ArgumentOutOfRangeException (nameof (file)),
	};

	// How many pictures each store of the saved file holds: PICTURE blocks or packets, and METADATA_BLOCK_PICTURE fields.
	static (int Blocks, int Comment) Stores (string format, byte[] saved) => Read (format, saved) switch {
		OggFlacFile ogg => (ogg.MetadataBlockPayloads (6).Count, ogg.VorbisComment?.PictureBlocks.Count ?? 0),
		FlacFile flac => (flac.Pictures.Count, flac.VorbisComment?.PictureBlocks.Count ?? 0),
		_ => throw new ArgumentOutOfRangeException (nameof (format)),
	};
}
