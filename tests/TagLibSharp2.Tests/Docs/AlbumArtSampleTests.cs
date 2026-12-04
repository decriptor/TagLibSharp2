// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Id3.Id3v2;

namespace TagLibSharp2.Tests.Docs;

/// <summary>
/// The "add album art" samples of the QuickStart, the Cookbook and the migration guide, run on an MP3 with no tag and
/// with an ID3v2.2, 2.3 and 2.4 tag: the pictures they add read back from the saved file (issue #255), and every
/// encoding byte written is one the tag's version defines. The file system is a mock; otherwise the code is the
/// sample's.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
public class AlbumArtSampleTests
{
	static readonly byte[] CoverJpg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 0xFF, 0xD9];
	static readonly byte[] BackJpg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 2, 0xFF, 0xD9];

	public enum Sample
	{
		QuickStart,
		Cookbook,
		Migration,
	}

	public static IEnumerable<object?[]> Rows =>
		from sample in Enum.GetValues<Sample> ()
		from version in new Id3v2Version?[] { null, Id3v2Version.V22, Id3v2Version.V23, Id3v2Version.V24 }
		select new object?[] { sample, version };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void AddAlbumArtSample_SavedPicturesReadBack (Sample sample, Id3v2Version? sourceTag)
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("song.mp3", Mp3 (sourceTag));

		var result = Mp3File.ReadFromFile ("song.mp3", fs);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var mp3 = result.File!;
		var imageBytes = CoverJpg;
		switch (sample) {
			case Sample.QuickStart: {
					// docs/QuickStart.md, "Adding Album Art"
					var picture = new PictureFrame (
						"image/jpeg",
						PictureType.FrontCover,
						"Album Cover",
						imageBytes);

					var id3v2 = mp3.Id3v2Tag ??= new Id3v2Tag ();
					id3v2.AddPicture (picture);
					break;
				}
			case Sample.Cookbook: {
					// docs/Cookbook.md, "Add Album Art to MP3"
					var id3v2 = mp3.Id3v2Tag ??= new Id3v2Tag ();
					var picture = new PictureFrame (
						"image/jpeg",
						PictureType.FrontCover,
						"Album Cover",
						imageBytes);

					id3v2.AddPicture (picture);

					var backCover = new PictureFrame (
						"image/jpeg",
						PictureType.BackCover,
						"Back Cover",
						BackJpg);
					id3v2.AddPicture (backCover);
					break;
				}
			default: {
					// docs/MIGRATION-FROM-TAGLIB.md, album art, "TagLibSharp2 (ID3v2)"
					var picture = new PictureFrame (
						"image/jpeg",
						PictureType.FrontCover,
						"Album Art",
						new BinaryData (imageBytes));

					var id3v2 = mp3.Id3v2Tag ??= new Id3v2Tag ();
					id3v2.AddPicture (picture);
					break;
				}
		}
		Assert.IsTrue (mp3.SaveToFile (fs).IsSuccess);

		var saved = fs.ReadAllBytes ("song.mp3");
		var reread = Mp3File.ReadFromFile ("song.mp3", fs).File!;
		var pictures = reread.Id3v2Tag!.Pictures;
		var expected = sample switch {
			Sample.QuickStart => "FrontCover:Album Cover:" + CoverJpg.Length,
			Sample.Cookbook => "FrontCover:Album Cover:" + CoverJpg.Length + "|BackCover:Back Cover:" + BackJpg.Length,
			_ => "FrontCover:Album Art:" + CoverJpg.Length,
		};
		Assert.AreEqual (expected, string.Join ("|", pictures.Select (p => $"{p.PictureType}:{p.Description}:{p.PictureData.Length}")));
		CollectionAssert.AreEqual (CoverJpg, pictures[0].PictureData.ToArray ());
		var defined = saved[3] == 4 ? 3 : 1;
		foreach (var (id, body) in Id3v2WrittenEncodingTests.WrittenFrames (saved).Where (f => f.Id == "APIC"))
			Assert.IsLessThanOrEqualTo (defined, (int)body[0], $"{id} encoding byte in a v2.{saved[3]} tag");
	}

	// An MP3 with an ID3v2 tag of the version, holding only padding, or with no tag at all.
	static byte[] Mp3 (Id3v2Version? version) =>
		version is { } v
			? [.. TestBuilders.Id3v2.CreateHeader ((byte)v, 64), .. new byte[64], .. new byte[256]]
			: new byte[256];
}
