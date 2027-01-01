// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// Tests for Apple proprietary ID3v2.3 frames.
/// </summary>
/// <remarks>
/// Apple uses several non-standard frames in iTunes:
/// - WFED: Podcast feed URL
/// - MVNM: Movement name (classical music)
/// - MVIN: Movement index/total (e.g., "2/4")
/// </remarks>
[TestClass]
public class Id3v2AppleFrameTests
{
	[TestMethod]
	public void UrlFrame_IsUrlFrameId_RecognizesWfed ()
	{
		Assert.IsTrue (UrlFrame.IsUrlFrameId ("WFED"), "WFED should be recognized as a URL frame ID");
	}

	[TestMethod]
	public void Read_WfedFrame_ParsesCorrectly ()
	{
		var url = "https://example.com/podcast.xml";
		var data = TestBuilders.Id3v2.CreateTagWithUrlFrame ("WFED", url, TestConstants.Id3v2.Version3);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		var wfedFrame = result.Tag!.UrlFrames.FirstOrDefault (f => f.Id == "WFED");
		Assert.IsNotNull (wfedFrame, "WFED frame should be parsed");
		Assert.AreEqual (url, wfedFrame.Url);
	}

	[TestMethod]
	public void Tag_PodcastFeedUrl_ReturnsWfedValue ()
	{
		var url = "https://example.com/podcast.rss";
		var data = TestBuilders.Id3v2.CreateTagWithUrlFrame ("WFED", url, TestConstants.Id3v2.Version3);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (url, result.Tag!.PodcastFeedUrl, "PodcastFeedUrl should return WFED value");
	}

	[TestMethod]
	public void Read_MvnmFrame_ParsesCorrectly ()
	{
		var movementName = "Allegro con brio";
		var data = TestBuilders.Id3v2.CreateTagWithTextFrame ("MVNM", movementName, TestConstants.Id3v2.Version3);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (movementName, result.Tag!.GetTextFrame ("MVNM"));
	}

	[TestMethod]
	public void Tag_Movement_ReturnsMvnmValue ()
	{
		var movementName = "Adagio sostenuto";
		var data = TestBuilders.Id3v2.CreateTagWithTextFrame ("MVNM", movementName, TestConstants.Id3v2.Version3);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (movementName, result.Tag!.Movement, "Movement should return MVNM value");
	}

	[TestMethod]
	public void Read_MvinFrame_ParsesCorrectly ()
	{
		// MVIN uses the same format as TRCK: "index/total" or just "index"
		var data = TestBuilders.Id3v2.CreateTagWithTextFrame ("MVIN", "2/4", TestConstants.Id3v2.Version3);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("2/4", result.Tag!.GetTextFrame ("MVIN"));
	}

	[TestMethod]
	public void Tag_MovementNumber_ReturnsMvinIndex ()
	{
		var data = TestBuilders.Id3v2.CreateTagWithTextFrame ("MVIN", "3/6", TestConstants.Id3v2.Version3);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (3u, result.Tag!.MovementNumber, "MovementNumber should return index from MVIN");
	}

	[TestMethod]
	public void Tag_MovementTotal_ReturnsMvinTotal ()
	{
		var data = TestBuilders.Id3v2.CreateTagWithTextFrame ("MVIN", "3/6", TestConstants.Id3v2.Version3);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (6u, result.Tag!.MovementTotal, "MovementTotal should return total from MVIN");
	}

	[TestMethod]
	public void Tag_MovementNumber_WithoutTotal_ReturnsIndex ()
	{
		var data = TestBuilders.Id3v2.CreateTagWithTextFrame ("MVIN", "5", TestConstants.Id3v2.Version3);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (5u, result.Tag!.MovementNumber, "MovementNumber should return index even without total");
		Assert.IsNull (result.Tag!.MovementTotal, "MovementTotal should be null when not specified");
	}

	// Two WFED frames, as a file written by two tools can hold. The setter shows the first, so a change has to
	// leave one frame: a second would show its old URL to a reader that takes the last, and after a clear.
	static Id3v2Tag TwoFeedFrames (byte version) => Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version,
		TestBuilders.Id3v2.CreateUrlFrame ("WFED", "https://one.example.org/feed", version),
		TestBuilders.Id3v2.CreateUrlFrame ("WFED", "https://two.example.org/feed", version))).Tag!;

	static string FeedFrames (Id3v2Tag tag) => string.Join (" | ",
		Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!.UrlFrames.Where (f => f.Id == "WFED").Select (f => f.Url));

	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void PodcastFeedUrl_TwoFrames_ASetLeavesOne (byte version)
	{
		var tag = TwoFeedFrames (version);

		tag.PodcastFeedUrl = "https://new.example.org/feed";

		Assert.AreEqual ("https://new.example.org/feed", FeedFrames (tag));
	}

	[TestMethod]
	[DataRow ((byte)3, null)]
	[DataRow ((byte)4, null)]
	[DataRow ((byte)3, "")]
	[DataRow ((byte)4, "")]
	public void PodcastFeedUrl_TwoFrames_AClearLeavesNone (byte version, string? cleared)
	{
		var tag = TwoFeedFrames (version);

		tag.PodcastFeedUrl = cleared;

		Assert.IsNull (tag.PodcastFeedUrl);
		Assert.AreEqual ("", FeedFrames (tag));
	}

	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void PodcastFeedUrl_TwoFrames_WritingBackTheValueReadKeepsBoth (byte version)
	{
		var tag = TwoFeedFrames (version);

		tag.PodcastFeedUrl = tag.PodcastFeedUrl;

		Assert.AreEqual ("https://one.example.org/feed | https://two.example.org/feed", FeedFrames (tag));
	}

	[TestMethod]
	public void PodcastFeedUrl_TwoFrames_ACopyLeavesOne ()
	{
		var tag = TwoFeedFrames (4);

		new TagLibSharp2.Xiph.VorbisComment { PodcastFeedUrl = "https://new.example.org/feed" }.CopyTo (tag);

		Assert.AreEqual ("https://new.example.org/feed", FeedFrames (tag));
	}

	[TestMethod]
	public void PodcastFeedUrl_ASet_LeavesTheOtherUrlFrames ()
	{
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (4,
			TestBuilders.Id3v2.CreateUrlFrame ("WOAR", "https://a.example.org", 4),
			TestBuilders.Id3v2.CreateUrlFrame ("WFED", "https://one.example.org/feed", 4),
			TestBuilders.Id3v2.CreateUrlFrame ("WOAR", "https://b.example.org", 4),
			TestBuilders.Id3v2.CreateUrlFrame ("WFED", "https://two.example.org/feed", 4))).Tag!;

		tag.PodcastFeedUrl = "https://new.example.org/feed";

		var urls = string.Join (" | ", Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!.UrlFrames.Select (f => f.Id + " " + f.Url));
		Assert.AreEqual ("WOAR https://a.example.org | WFED https://new.example.org/feed | WOAR https://b.example.org", urls);
	}

	// A WFED frame of one NUL reads as an empty URL. Ahead of a frame that holds one, it names no feed.
	static Id3v2Tag BlankThenFeed (byte version) => Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version,
		TestBuilders.Id3v2.CreateFrame ("WFED", [0], version),
		TestBuilders.Id3v2.CreateUrlFrame ("WFED", "https://two.example.org/feed", version))).Tag!;

	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void PodcastFeedUrl_BlankFrameFirst_ReadsTheFrameThatHoldsAUrl (byte version)
	{
		Assert.AreEqual ("https://two.example.org/feed", BlankThenFeed (version).PodcastFeedUrl);
	}

	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void PodcastFeedUrl_BlankFrameFirst_ACopyCarriesTheUrl (byte version)
	{
		var target = new TagLibSharp2.Xiph.VorbisComment { PodcastFeedUrl = "https://old.example.org/feed" };

		BlankThenFeed (version).CopyTo (target);

		Assert.AreEqual ("https://two.example.org/feed", target.PodcastFeedUrl);
	}

	[TestMethod]
	[DataRow ((byte)3, null)]
	[DataRow ((byte)4, null)]
	[DataRow ((byte)3, "")]
	[DataRow ((byte)4, "")]
	public void PodcastFeedUrl_BlankFrameFirst_AClearLeavesNone (byte version, string? cleared)
	{
		var tag = BlankThenFeed (version);

		tag.PodcastFeedUrl = cleared;

		Assert.AreEqual ("", FeedFrames (tag));
	}

	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void PodcastFeedUrl_BlankFrameFirst_ASetLeavesOne (byte version)
	{
		var tag = BlankThenFeed (version);

		tag.PodcastFeedUrl = "https://new.example.org/feed";

		Assert.AreEqual ("https://new.example.org/feed", FeedFrames (tag));
	}
}
