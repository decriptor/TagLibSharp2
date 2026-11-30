// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A skip read keeps the text tags and duration, drops picture bytes, and refuses to save.
/// The source file is left unchanged.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SkipPicturesTests
{
	[TestMethod]
	[DataRow ("flac-testbench/subset/50 - Extremely large PICTURE.flac", true)]
	[DataRow ("library/flac/09 Pink Floyd - A New Machine, Pt. 2.flac", true)]
	[DataRow ("ybrid/mpeg-audio/music/music.mp3", true)]
	[DataRow ("taglib-samples/bgo_676934.m4a", true)]
	[DataRow ("taglib-samples/apple_tags.m4a", false)]
	[DataRow ("taglib-samples/sample.wav", true)]
	[DataRow ("library/wma/01 - I'm Yours.wma", true)]
	[DataRow ("wavpack/test_suite/legacy/vers-480.wv", true)]
	[DataRow ("opus/36-11-pictures.opus", true)]
	[DataRow ("dsf/decaud-goldberg-var5-dsd64.dsf", true)]
	[DataRow ("dff/decaud-goldberg-var5-dsd64.dff", true)]
	[DataRow ("taglib-samples/sample.flac", false)]
	[DataRow ("generated-covers/qt-artwork.mov", true)]
	public void SkipPictures_KeepsTagsAndRefusesTheSave (string sample, bool hasPicture)
	{
		var path = Corpus.Sample (sample);
		var source = Hash (path);
		var full = MediaFile.Read (path);
		var skip = MediaFile.Read (path, new MediaReadOptions { SkipPictures = true });
		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.IsTrue (skip.IsSuccess, skip.Error);

		var fullFile = (IMediaFile)full.File!;
		var skipFile = (IMediaFile)skip.File!;
		Assert.IsTrue (fullFile.PicturesLoaded);
		Assert.IsFalse (skipFile.PicturesLoaded);
		Assert.AreEqual (hasPicture, full.Tag!.Pictures.Length > 0, "picture presence");
		Assert.AreEqual (0, skip.Tag!.Pictures.Length);
		Assert.AreEqual (full.Tag.Title, skip.Tag.Title);
		Assert.AreEqual (full.Tag.Album, skip.Tag.Album);
		Assert.AreEqual (full.Tag.Track, skip.Tag.Track);
		Assert.AreEqual (full.Tag.TotalTracks, skip.Tag.TotalTracks);
		Assert.AreEqual (full.Tag.DiscNumber, skip.Tag.DiscNumber);
		Assert.AreEqual (full.Tag.TotalDiscs, skip.Tag.TotalDiscs);
		Assert.AreEqual (full.Tag.Year, skip.Tag.Year);
		Assert.AreEqual (fullFile.AudioProperties?.Duration, skipFile.AudioProperties?.Duration);

		if (hasPicture) {
			var pictureBytes = full.Tag.Pictures.Sum (picture => (long)picture.PictureData.Length);
			var fullBefore = GC.GetAllocatedBytesForCurrentThread ();
			var measuredFull = MediaFile.Read (path);
			var fullAlloc = GC.GetAllocatedBytesForCurrentThread () - fullBefore;
			var skipBefore = GC.GetAllocatedBytesForCurrentThread ();
			var measuredSkip = MediaFile.Read (path, new MediaReadOptions { SkipPictures = true });
			var skipAlloc = GC.GetAllocatedBytesForCurrentThread () - skipBefore;
			Assert.IsTrue (measuredFull.IsSuccess, measuredFull.Error);
			Assert.IsTrue (measuredSkip.IsSuccess, measuredSkip.Error);
			Assert.AreEqual (0, measuredSkip.Tag!.Pictures.Length);
			Assert.IsTrue (fullAlloc - skipAlloc > pictureBytes / 2,
				$"full {fullAlloc} skip {skipAlloc} picture {pictureBytes}");
		}

		var destination = Path.Combine (Path.GetTempPath (), "tls-skip-" + Guid.NewGuid ().ToString ("N"));
		dynamic file = skip.File!;
		FileWriteResult save = file.SaveToFile (destination);
		Assert.IsFalse (save.IsSuccess);
		Assert.AreEqual (PictureSkip.SaveRefused, save.Error);
		Assert.IsFalse (File.Exists (destination));
		Assert.AreEqual (source, Hash (path), "source bytes");
	}

	static string Hash (string path)
	{
		using var sha = SHA256.Create ();
		using var input = File.OpenRead (path);
		return Convert.ToHexString (sha.ComputeHash (input));
	}
}
