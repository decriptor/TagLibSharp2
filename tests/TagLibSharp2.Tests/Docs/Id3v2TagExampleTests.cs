// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;

namespace TagLibSharp2.Tests.Docs;

/// <summary>
/// The <c>&lt;example&gt;</c> on <see cref="Id3v2Tag"/> (#255). The Markdown sample runner does not see XML doc examples,
/// so this runs that example and reads the picture back.
/// </summary>
[TestClass]
[TestCategory ("Docs")]
public sealed class Id3v2TagExampleTests
{
	[TestMethod]
	public void Id3v2TagClassExample_RunsAndReadsBack ()
	{
		byte[] coverArtBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0xFF, 0xD9];
		byte[] bytes = [.. TestBuilders.Id3v2.CreateHeader (3, 32), .. new byte[32], .. new byte[256]];
		var mp3File = Mp3File.Read (bytes).File!;
		var sourceTag = new Id3v2Tag (Id3v2Version.V24) { Title = "Copied" };
		var destinationTag = mp3File.Id3v2Tag!;

		// Reading basic metadata
		var tag = mp3File.Id3v2Tag!;
		Console.WriteLine ($"Title: {tag.Title}");
		Console.WriteLine ($"Artist: {tag.Artist}");
		Console.WriteLine ($"Album: {tag.Album}");
		// Accessing pictures
		foreach (var picture in tag.Pictures) {
			Console.WriteLine ($"Type: {picture.PictureType}, Size: {picture.PictureData.Length}");
		}
		// Add a new picture
		tag.Pictures = [.. tag.Pictures, new PictureFrame ("image/jpeg", PictureType.FrontCover, "", coverArtBytes)];
		// Read custom tag
		var customTag = tag.UserTextFrames.FirstOrDefault (f => f.Description == "CUSTOM_FIELD");
		// Add/update custom tag
		tag.SetUserText ("CUSTOM_FIELD", "custom value");
		// Add a comment
		tag.AddComment (new CommentFrame ("My comment text", "eng", "Comment description"));
		// Copy all metadata from source to destination
		sourceTag.CopyTo (destinationTag);

		Assert.IsNull (customTag);
		var again = Mp3File.Read (mp3File.Render (bytes).Span).File!.Id3v2Tag!;
		Assert.AreEqual (3, again.Version);
		Assert.AreEqual ("Copied", again.Title);
		Assert.HasCount (1, again.Pictures);
		CollectionAssert.AreEqual (coverArtBytes, again.Pictures[0].PictureData.ToArray ());
		Assert.AreEqual ("custom value", again.GetUserText ("CUSTOM_FIELD"));
		Assert.AreEqual ("Comment description=My comment text", again.Comments[0].Description + "=" + again.Comments[0].Text);
	}
}
