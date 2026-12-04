// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// A URL frame holds ISO-8859-1 text (https://id3.org/id3v2.4.0-frames §4.3; https://id3.org/id3v2.3.0 §4.3). A URL
/// with characters outside it is written with each of those characters percent-encoded as UTF-8, as an IRI maps to a
/// URI (RFC 3987 §3.1), where each was written as '?' (issue #266). A URL that fits is written as given, and a read
/// gives back exactly the text written.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2UrlTextTests
{
	// Each URL and the text written for it.
	static readonly (string Url, string Written)[] Urls = [
		("http://a.example/path?q=1", "http://a.example/path?q=1"),
		("http://café.example/ü", "http://café.example/ü"),
		("http://a.example/%41%2F", "http://a.example/%41%2F"),
		("http://例え.jp/パス", "http://%E4%BE%8B%E3%81%88.jp/%E3%83%91%E3%82%B9"),
		("http://a.example/\U0001F3B5?x=éÿ", "http://a.example/%F0%9F%8E%B5?x=éÿ"),
	];

	static readonly Id3v2Version[] Versions = [Id3v2Version.V23, Id3v2Version.V24];
	static readonly string[] Frames = ["WOAR", "WXXX"];
	static readonly bool[] ViaFile = [false, true];

	public static IEnumerable<object[]> Rows =>
		from frame in Frames
		from version in Versions
		from url in Urls
		from viaFile in ViaFile
		select new object[] { frame, version, url.Url, url.Written, viaFile };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Save_Url_WritesIso88591WithOtherCharactersPercentEncoded (string frameId, Id3v2Version version, string url, string written, bool viaFile)
	{
		void Set (Id3v2Tag tag)
		{
			if (frameId == "WXXX")
				tag.SetUserUrl ("site", url);
			else
				tag.SetUrl (frameId, url);
		}

		byte[] saved;
		if (viaFile) {
			byte[] mp3 = [.. TestBuilders.Id3v2.CreateHeader ((byte)version, 16), .. new byte[16], .. new byte[256]];
			var file = Mp3File.Read (mp3).File!;
			Set (file.Id3v2Tag!);
			saved = file.Render (mp3).ToArray ();
		} else {
			var tag = new Id3v2Tag (version);
			Set (tag);
			saved = tag.Render ().ToArray ();
		}

		var body = Id3v2WrittenEncodingTests.WrittenFrames (saved).Single (f => f.Id == frameId).Body;
		// WXXX: encoding $00, the description "site", its terminator, then the URL.
		var urlBytes = frameId == "WXXX" ? body[6..] : body;
		CollectionAssert.AreEqual (System.Text.Encoding.Latin1.GetBytes (written), urlBytes);
		var reread = Mp3File.Read ([.. saved.AsSpan (0, (int)Id3v2Header.Read (saved).Header.TotalSize), .. new byte[256]]).File!.Id3v2Tag!;
		Assert.AreEqual (written, frameId == "WXXX" ? reread.GetUserUrl ("site") : reread.GetUrl (frameId));
	}

	// A lone surrogate is one character UTF-8 cannot hold, written as U+FFFD; the character after it is its own.
	[TestMethod]
	public void RenderContent_UrlWithLoneSurrogate_EncodesItAloneAsReplacementCharacter ()
	{
		var frame = new UrlFrame ("WOAR", "http://a/\uD800b\uDC00");

		CollectionAssert.AreEqual ("http://a/%EF%BF%BDb%EF%BF%BD"u8.ToArray (), frame.RenderContent ().ToArray ());
	}

	// A frame's own RenderContent () writes the same text, and its Url keeps what the caller set.
	[TestMethod]
	public void RenderContent_UrlOutsideLatin1_PercentEncodes ()
	{
		var url = new UrlFrame ("WOAR", "http://a/日");
		var userUrl = new UserUrlFrame ("http://a/日", "d", TextEncodingType.Latin1);

		CollectionAssert.AreEqual ("http://a/%E6%97%A5"u8.ToArray (), url.RenderContent ().ToArray ());
		byte[] expected = [0, .. "d"u8, 0, .. "http://a/%E6%97%A5"u8];
		CollectionAssert.AreEqual (expected, userUrl.RenderContent ().ToArray ());
		Assert.AreEqual ("http://a/日", url.Url);
	}
}
