// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using TagLibSharp2.Aiff;
using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Matroska;
using TagLibSharp2.Mp4;
using TagLibSharp2.Ogg;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Audible;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Riff;
using TagLibSharp2.Xiph;
using MpegPsTestBuilder = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// One built file with a cover for every format and carrier a skip read covers, the mutations that have sent a
/// skip read down a fallback, and the reads and renders the skip tests compare.
/// </summary>
internal static class SkipPicturesFixtures
{
	/// <summary>A JPEG with a distinctive body, so a render that still holds the cover is found by a byte search.</summary>
	public static readonly byte[] Jpeg = [
		0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F',
		0x00, 0x01, 0xA5, 0x5A, 0x3C, 0xC3, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xFF, 0xD9
	];

	/// <summary>The six ways <see cref="MediaFile"/> reads a file.</summary>
	public static readonly string[] Entries = ["path", "stream", "noseek", "data", "async-path", "async-stream"];

	/// <summary>
	/// A cover of 60,000 bytes that starts like <see cref="Jpeg"/>: under the 64 KB an ASF descriptor value can hold, and
	/// large enough that a read which copies it allocates measurably more than one that does not.
	/// </summary>
	public static readonly byte[] LargeJpeg = LargeCover ();

	static readonly object BuildLock = new ();
	static readonly Lazy<Dictionary<string, (string Ext, byte[] Bytes)>> Built = new (() => Build (Jpeg));
	static readonly Lazy<Dictionary<string, (string Ext, byte[] Bytes)>> BuiltLarge = new (() => Build (LargeJpeg));
	static byte[] s_cover = Jpeg;

	/// <summary>Every fixture by name.</summary>
	public static IReadOnlyDictionary<string, (string Ext, byte[] Bytes)> All => Built.Value;

	/// <summary>Every fixture with <see cref="LargeJpeg"/> as its cover.</summary>
	public static IReadOnlyDictionary<string, (string Ext, byte[] Bytes)> Large => BuiltLarge.Value;

	static byte[] LargeCover ()
	{
		var cover = new byte[60_000];
		Jpeg.AsSpan (0, Jpeg.Length - 2).CopyTo (cover);
		new Random (157).NextBytes (cover.AsSpan (Jpeg.Length - 2, cover.Length - Jpeg.Length));
		cover[^2] = 0xFF;
		cover[^1] = 0xD9;
		return cover;
	}

	/// <summary>
	/// Fixtures whose full-read render keeps a cover that <see cref="Tag.Pictures"/> does not hold, so the
	/// cleared full read is not the render oracle: Ogg FLAC keeps PICTURE metadata blocks as raw blocks, and ASF
	/// keeps Metadata Library records as raw records. A skip read leaves both out of its render.
	/// </summary>
	public static bool RenderKeepsHiddenCover (string fixture) => fixture is "ogg-flac-block" or "ogg-flac-ff-midpage" or "ogg-flac-many-packets" or "asf-library";

	/// <summary>
	/// How many pictures a full read of each fixture returns. A non-base64 picture comment is text, a descriptor cut
	/// short fails its object, and Ogg FLAC PICTURE blocks and ASF Metadata Library records are not in
	/// <see cref="Tag.Pictures"/>; a skip read still leaves their bytes out.
	/// </summary>
	public static int FullReadPictures (string fixture) =>
		fixture is "mp3-ext-short-v23" or "mp3-ext-short-v24" or "flac-mbp-not-base64" or "vorbis-mbp-not-base64" or "asf-cut-descriptor" or "asf-library" or "ogg-flac-block" or "ogg-flac-ff-midpage" or "ogg-flac-many-packets" ? 0 : 1;

	// The builders below read the cover from s_cover, set here under a lock for one build.
	static Dictionary<string, (string Ext, byte[] Bytes)> Build (byte[] cover)
	{
		lock (BuildLock) {
			s_cover = cover;
			try {
				return BuildAll ();
			} finally {
				s_cover = Jpeg;
			}
		}
	}

	static Dictionary<string, (string Ext, byte[] Bytes)> BuildAll ()
	{
		var picture = Picture ();
		return new Dictionary<string, (string, byte[])> (StringComparer.Ordinal) {
			["flac"] = (".flac", FlacNative ()),
			["flac-comment"] = (".flac", FlacComment ()),
			["flac-mbp-not-base64"] = (".flac", FlacWithFields (("TITLE", "Hostile"), ("METADATA_BLOCK_PICTURE", "bad!"), ("ARTIST", "Artist"))),
			["mp4"] = (".m4a", TestBuilders.Mp4.CreateWithCoverArt (s_cover, 13)),
			["qt-keys"] = (".mov", QuickTimeKeys ()),
			["qt-keys-movie"] = (".mov", QuickTimeKeys (inMovie: true)),
			["mp4-deep"] = (".m4a", DeepUdta (40)),
			["mp4-stray-covr"] = (".m4a", InMoov (TestBuilders.Mp4.CreateBox ("covr", s_cover))),
			["mp4-overrun-child"] = (".m4a", InMoov (OverrunningUdta ())),
			["vorbis"] = (".ogg", CommentFile (true, VorbisWithCover ())),
			["vorbis-mbp-not-base64"] = (".ogg", VorbisWithFields (("TITLE", "Hostile"), ("METADATA_BLOCK_PICTURE", "bad!"), ("ARTIST", "Artist"))),
			["opus"] = (".opus", CommentFile (false, VorbisWithCover ())),
			["ogg-flac"] = (".oga", OggFlacPicture ()),
			["ogg-flac-block"] = (".oga", OggFlacPictureBlock ()),
			["ogg-flac-ff-midpage"] = (".oga", OggFlacPictureBlock (audioAfterComment: true)),
			["ogg-flac-many-packets"] = (".oga", OggFlacPictureBlock (emptyPackets: 40 * 255)),
			["vorbis-junk-after-long-comment"] = (".ogg", VorbisJunkAfterLongComment ()),
			["mp3"] = (".mp3", Concat (Id3 (picture).Render ().ToArray (), AacTestBuilder.Mp3Frames (2))),
			["mp3-v22"] = (".mp3", Concat (PictureV22 (), AacTestBuilder.Mp3Frames (2))),
			["mp3-unsync"] = (".mp3", Unsync ()),
			["mp3-ext-v23"] = (".mp3", Concat (ExtendedHeaderTag (3), AacTestBuilder.Mp3Frames (2))),
			["mp3-xing"] = (".mp3", XingFile (Id3 (picture).Render ().ToArray ())),
			["mp3-v1-in-tag"] = (".mp3", Id3v1InsideTag ()),
			["mp3-ext-v24"] = (".mp3", Concat (ExtendedHeaderTag (4), AacTestBuilder.Mp3Frames (2))),
			["mp3-ext-short-v23"] = (".mp3", Concat (ExtendedHeaderTag (3, [0xFF, 0xFF, 0xFF, 0xFD]), AacTestBuilder.Mp3Frames (2))),
			["mp3-ext-short-v24"] = (".mp3", Concat (ExtendedHeaderTag (4, [0, 0, 0, 2]), AacTestBuilder.Mp3Frames (2))),
			["wav"] = (".wav", Id3Carrier (TestBuilders.Wav.CreateMinimal (), ".wav")),
			["aiff"] = (".aif", Id3Carrier (TestBuilders.Aiff.CreateMinimal (), ".aif")),
			["dsf"] = (".dsf", Id3Carrier (TestBuilders.Dsf.CreateMinimal (), ".dsf")),
			["dff"] = (".dff", Id3Carrier (TestBuilders.Dff.CreateMinimal (), ".dff")),
			["avi"] = (".avi", new AviTestBuilder { ChunkBeforeJunk = ("id3 ", Id3 (picture).Render ().ToArray ()), WithMovi = false }.Build ()),
			["aac"] = (".aac", Concat (Id3 (picture).Render ().ToArray (), AacTestBuilder.Adts (1))),
			["aac-ape"] = (".aac", Concat (AacTestBuilder.Adts (1), ApeMixedTag ())),
			["mpg-leading"] = (".mpg", Concat (new Id3v2Tag (Id3v2Version.V24) { Title = "Hostile", Artist = "Artist", Pictures = [picture] }.Render ().ToArray (), Program ())),
			["mpg-appended"] = (".mpg", Concat (Program (), new Id3v2Tag (Id3v2Version.V24) { Title = "Hostile", Artist = "Artist", Pictures = [picture] }.Render (0, withFooter: true).ToArray ())),
			["ape"] = (".ape", ApeAudio (ApeCoverTag ())),
			["ape-text-keys"] = (".ape", ApeAudio (ApeMixedTag ())),
			["wavpack"] = (".wv", Concat (TestBuilders.WavPack.CreateMinimal (), ApeMixedTag ())),
			["musepack"] = (".mpc", Concat (TestBuilders.Musepack.CreateMinimal (), ApeMixedTag ())),
			["asf"] = (".wma", AsfPicture (library: false)),
			["asf-library"] = (".wma", AsfPicture (library: true)),
			["asf-cut-descriptor"] = (".wma", AsfCutDescriptor ()),
			["mkv"] = (".mkv", Matroska ()),
			["aa"] = (".aa", AudibleTestBuilder.Create (cover: s_cover)),
		};
	}

	/// <summary>
	/// The mutations of a fixture that reach a fallback or a second walker: odd ID3 flags and sizes, a second tag
	/// type beside the first, trailing bytes, a non-base64 picture comment and truncations, each named.
	/// </summary>
	public static IEnumerable<(string Name, byte[] Bytes)> Mutations (string fixture, byte[] bytes)
	{
		yield return ("identity", bytes);
		yield return ("trailing", Concat (bytes, new byte[16]));
		yield return ("truncated-3/4", bytes.AsSpan (0, bytes.Length * 3 / 4).ToArray ());
		var cover = bytes.AsSpan ().IndexOf (Jpeg.AsSpan (0, 12));
		if (cover > 0)
			yield return ("truncated-in-cover", bytes.AsSpan (0, cover + 8).ToArray ());

		var id3 = bytes.AsSpan ().IndexOf ("ID3"u8);
		if (id3 >= 0 && id3 + 10 <= bytes.Length) {
			yield return ("id3-extended-flag", WithByte (bytes, id3 + 5, (byte)(bytes[id3 + 5] | 0x40)));
			yield return ("id3-unsync-flag", WithByte (bytes, id3 + 5, (byte)(bytes[id3 + 5] | 0x80)));
			yield return ("id3-footer-flag", WithByte (bytes, id3 + 5, (byte)(bytes[id3 + 5] | 0x10)));
			yield return ("id3-size-long", WithByte (bytes, id3 + 8, (byte)(bytes[id3 + 8] | 0x7F)));
			yield return ("id3-size-short", WithByte (bytes, id3 + 9, (byte)(bytes[id3 + 9] / 2)));
		}

		var ape = bytes.AsSpan ().LastIndexOf ("APETAGEX"u8);
		if (ape >= 0 && ape + 32 <= bytes.Length) {
			var count = BinaryPrimitives.ReadUInt32LittleEndian (bytes.AsSpan (ape + 16));
			yield return ("ape-count-low", WithU32 (bytes, ape + 16, count - 1));
			yield return ("ape-count-high", WithU32 (bytes, ape + 16, count + 1));
			// The most items the 11-byte budget allows: more than are there, so the items must fill the region.
			var itemsSize = BinaryPrimitives.ReadUInt32LittleEndian (bytes.AsSpan (ape + 12)) - 32;
			yield return ("ape-count-budget", WithU32 (bytes, ape + 16, itemsSize / 11));
			yield return ("ape-then-id3v1", Concat (bytes, Id3v1 ()));
		}

		if (fixture is "aac" or "mp3" or "mp3-v22")
			yield return ("ape-beside-id3", Concat (bytes, ApeMixedTag ()));

		if (fixture is "vorbis" or "opus" && OpenComment (bytes) is { } open)
			yield return ("truncated-open-comment", open);

		var mbp = bytes.AsSpan ().IndexOf ("METADATA_BLOCK_PICTURE="u8);
		if (mbp >= 0) {
			var value = mbp + "METADATA_BLOCK_PICTURE="u8.Length;
			yield return ("mbp-not-base64", WithBytes (bytes, value, "bad!"u8));
			yield return ("mbp-lowercase-name", WithBytes (bytes, mbp, "metadata_block_picture"u8));
		}
	}

	// The file cut after the first page of a comment packet that spans pages, then bytes that are not a page, then a
	// short audio page: the header pages end with the comment packet open, and a reader that appends the last page of
	// the file (the duration) runs it on into that page.
	static byte[]? OpenComment (byte[] bytes)
	{
		var pages = new List<int> ();
		for (var at = 0; at + 27 <= bytes.Length && bytes.AsSpan (at).StartsWith ("OggS"u8);) {
			pages.Add (at);
			var segments = bytes[at + 26];
			var body = 0;
			for (var i = 0; i < segments; i++)
				body += bytes[at + 27 + i];
			at += 27 + segments + body;
		}

		// The identification page, then at least two pages of the comment packet.
		if (pages.Count < 3 || bytes[pages[2] + 5] != (byte)OggPageFlags.Continuation)
			return null;
		var audio = OggPageHelper.BuildOggPage ([new byte[10]], OggPageFlags.None, 960, 1, 99);
		return Concat (bytes.AsSpan (0, pages[2]).ToArray (), new byte[100], audio);
	}

	/// <summary>
	/// Reads <paramref name="bytes"/> through one <see cref="MediaFile"/> entry point. A path entry reads them from
	/// <paramref name="files"/> when given, so the caller can save the file to that file system.
	/// </summary>
	public static MediaFileResult Read (byte[] bytes, string name, string entry, bool skip, MockFileSystem? files = null)
	{
		var options = new MediaReadOptions { SkipPictures = skip };
		switch (entry) {
			case "path": {
					files ??= new MockFileSystem ();
					files.AddFile ("/" + name, bytes);
					return skip ? MediaFile.Read ("/" + name, options, files) : MediaFile.Read ("/" + name, files);
				}
			case "stream":
				return skip
					? MediaFile.Read (new MemoryStream (bytes, writable: false), options, name)
					: MediaFile.Read (new MemoryStream (bytes, writable: false), name);
			case "noseek":
				return skip ? MediaFile.Read (new OneShot (bytes), options, name) : MediaFile.Read (new OneShot (bytes), name);
			case "data":
				return skip ? MediaFile.ReadFromData (bytes, options, name) : MediaFile.ReadFromData (bytes, name);
			case "async-path": {
					files ??= new MockFileSystem ();
					files.AddFile ("/" + name, bytes);
					return (skip ? MediaFile.ReadAsync ("/" + name, options, files) : MediaFile.ReadAsync ("/" + name, files))
						.GetAwaiter ().GetResult ();
				}
			case "async-stream":
				return (skip
						? MediaFile.ReadAsync (new MemoryStream (bytes, writable: false), options, name)
						: MediaFile.ReadAsync (new MemoryStream (bytes, writable: false), name))
					.GetAwaiter ().GetResult ();
			default:
				throw new ArgumentOutOfRangeException (nameof (entry), entry, "unknown entry point");
		}
	}

	/// <summary>The bytes the file's <c>Render</c> writes, or null when the type has no render of the original.</summary>
	public static byte[]? Render (object file, byte[] original)
	{
		var type = file.GetType ();
		var span = type.GetMethod ("Render", [typeof (ReadOnlySpan<byte>)]);
		if (span?.ReturnType == typeof (BinaryData))
			return span.CreateDelegate<RenderData> (file) (original).ToArray ();
		if (span?.ReturnType == typeof (byte[]))
			return span.CreateDelegate<RenderBytes> (file) (original);
		var plain = type.GetMethod ("Render", Type.EmptyTypes);
		return plain?.Invoke (file, null) switch {
			BinaryData data => data.ToArray (),
			byte[] bytes => bytes,
			_ => null
		};
	}

	/// <summary>
	/// Clears the pictures of every tag a full read holds, the way a caller would: <see cref="Tag.Pictures"/> set
	/// empty, except an APE tag, where only the binary "Cover Art" items go. The APE <c>Pictures</c> setter also
	/// removes text and locator items with that prefix, which are not pictures.
	/// </summary>
	public static void ClearPictures (object file)
	{
		foreach (var property in file.GetType ().GetProperties (BindingFlags.Public | BindingFlags.Instance)) {
			if (property.Name == "Tag" || !typeof (Tag).IsAssignableFrom (property.PropertyType) || property.GetIndexParameters ().Length > 0)
				continue;
			Clear (property.GetValue (file) as Tag);
		}

		if (file is IMediaFile media)
			Clear (media.Tag);
	}

	static void Clear (Tag? tag)
	{
		switch (tag) {
			case null or CombinedTag:
				break;
			case ApeTag ape:
				foreach (var key in ApePictureKeys (ape))
					ape.Remove (key);
				break;
			default:
				tag.Pictures = [];
				break;
		}
	}

	// Every binary item whose key starts with "Cover Art" (APEv2 item types and the cover keys,
	// https://wiki.hydrogenaud.io/index.php?title=APE_Tag_Item). ApeTag has no public item list, so the test reads
	// its dictionary.
	static List<string> ApePictureKeys (ApeTag tag)
	{
		var items = (System.Collections.Generic.Dictionary<string, ApeTagItem>)typeof (ApeTag)
			.GetField ("_items", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue (tag)!;
		return items.Where (item => item.Value.ItemType == ApeItemType.Binary && item.Key.StartsWith ("Cover Art", StringComparison.OrdinalIgnoreCase))
			.Select (item => item.Key).ToList ();
	}

	static PictureFrame Picture () => new ("image/jpeg", PictureType.FrontCover, "Front", new BinaryData (s_cover));

	static Id3v2Tag Id3 (PictureFrame picture) => new () { Title = "Hostile", Artist = "Artist", Pictures = [picture] };

	// A text field that arrives in many pieces (Ogg lacing segments of 255 bytes, 8 KB stream reads) before the
	// picture field, so a comment walk must keep its field count across pieces.
	static readonly string LongText = new ('x', 20_000);

	static FlacPicture FlacCover () => new ("image/jpeg", PictureType.FrontCover, "", new BinaryData (s_cover), 1, 1, 24, 0);

	static byte[] FlacNative ()
	{
		var seed = TestBuilders.Flac.CreateWithVorbisComment ("Hostile", "Artist");
		var file = FlacFile.Read (seed).File!;
		file.AddPicture (FlacCover ());
		return file.Render (seed).ToArray ();
	}

	static byte[] FlacComment ()
	{
		var seed = TestBuilders.Flac.CreateWithVorbisComment ("Hostile", "Artist");
		var file = FlacFile.Read (seed).File!;
		file.VorbisComment!.Comment = LongText;
		file.VorbisComment.Pictures = [FlacCover ()];
		return file.Render (seed).ToArray ();
	}

	// Built by hand: VorbisComment.Render leaves out every METADATA_BLOCK_PICTURE field, so a render cannot write
	// one that does not decode.
	static byte[] FlacWithFields (params (string Name, string Value)[] fields)
	{
		var seed = TestBuilders.Flac.CreateMinimal ();
		seed[4] &= 0x7F;
		return Concat (seed, FlacBlock (4, TestBuilders.VorbisComment.CreateWithFields ("TagLibSharp2", fields), last: true));
	}

	static VorbisComment VorbisWithCover ()
	{
		var comment = new VorbisComment ("TagLibSharp2") { Title = "Hostile", Artist = "Artist", Comment = LongText };
		comment.Pictures = [FlacCover ()];
		return comment;
	}

	// Identification, comment and setup packets on their own pages, the comment built by hand (see FlacWithFields).
	static byte[] VorbisWithFields (params (string Name, string Value)[] fields)
	{
		var comment = Concat ("\u0003vorbis"u8.ToArray (), TestBuilders.VorbisComment.CreateWithFields ("TagLibSharp2", fields), [1]);
		return Concat (
			TestBuilders.Ogg.CreatePage (TestBuilders.Ogg.CreateIdentificationPacket (), 0, OggPageFlags.BeginOfStream),
			TestBuilders.Ogg.CreatePage (comment, 1, OggPageFlags.None),
			TestBuilders.Ogg.CreatePage (TestBuilders.Ogg.CreateSetupPacket (), 2, OggPageFlags.None));
	}

	// Each header packet on its own pages, laced across as many pages as it needs (a cover makes the comment packet
	// longer than one page).
	static byte[] CommentFile (bool vorbis, VorbisComment comment)
	{
		byte[][] packets = vorbis
			? [TestBuilders.Ogg.CreateIdentificationPacket (), TestBuilders.Ogg.CreateCommentPacket (comment), TestBuilders.Ogg.CreateSetupPacket ()]
			: [TestBuilders.Opus.CreateOpusHeadPacket (), TestBuilders.Opus.CreateOpusTagsPacket (comment)];
		var pages = new List<byte[]> ();
		uint sequence = 0;
		for (var i = 0; i < packets.Length; i++) {
			var (built, next) = OggPageHelper.BuildMultiPagePacket (packets[i], i == 0 ? OggPageFlags.BeginOfStream : OggPageFlags.None, 0, 1, sequence);
			pages.AddRange (built);
			sequence = next;
		}

		return Concat ([.. pages]);
	}

	static byte[] OggFlacPicture ()
	{
		var seed = TestBuilders.OggFlac.CreateWithMetadata ("Hostile", "Artist");
		var read = OggFlacFile.Read (seed);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Tag!.Comment = LongText;
		read.File.Tag.Pictures = [FlacCover ()];
		return read.File.Render (seed);
	}

	// flac --ogg --picture: a native PICTURE block (RFC 9639 §8.8) in its own packet between the mapping header and
	// the comment (RFC 9639 §10.1).
	// With audioAfterComment, a packet that starts with 0xFF (a FLAC frame sync, RFC 9639 §9.1) follows the comment on
	// its page: RFC 9639 §10.1 has audio begin a fresh page, and the packet scan fails on one that does not.
	// With emptyPackets, that many empty packets (lacing value 0, which ClosePacket skips) come first, 255 to a page:
	// one page each would be more pages than the packet scan reads (MaxFlacHeaderPages).
	static byte[] OggFlacPictureBlock (bool audioAfterComment = false, int emptyPackets = 0)
	{
		var seed = TestBuilders.OggFlac.CreateWithMetadata ("Hostile", "Artist");
		var ident = seed.AsSpan (0, seed.AsSpan (4).IndexOf ("OggS"u8) + 4).ToArray ();
		var empties = new List<byte[]> ();
		for (var page = 0; page * 255 < emptyPackets; page++) {
			var count = Math.Min (255, emptyPackets - (page * 255));
			empties.Add (OggPageHelper.BuildOggPage ([.. Enumerable.Repeat (Array.Empty<byte> (), count)], OggPageFlags.None, 0, 1, (uint)(10 + page)));
		}

		ident = Concat ([ident, .. empties]);
		var comment = FlacBlock (4, TestBuilders.VorbisComment.CreateCommentsContent ("Hostile", "Artist"), last: true);
		var commentPage = audioAfterComment
			? OggPageHelper.BuildOggPage ([comment, [0xFF, 0xF8, 0x69, 0x08, 0, 0]], OggPageFlags.EndOfStream, 0, 1, 2)
			: TestBuilders.Ogg.CreatePage (comment, 2, OggPageFlags.EndOfStream);
		return Concat (
			ident,
			TestBuilders.Ogg.CreatePage (FlacBlock (6, FlacCover ().RenderContent ().ToArray (), last: false), 1, OggPageFlags.None),
			commentPage);
	}

	/// <summary>
	/// An Ogg FLAC file of exactly <see cref="OggPageHelper.MaxFlacHeaderPages"/> header pages, each of 255 lacing
	/// values: the mapping header and the picture first, then empty PADDING blocks (RFC 9639 §8.3), each a packet of
	/// its own, and the comment last. The packet scan takes them all. Rebuilt with the mapping header alone on its
	/// page, the same packets would take one page more than the scan reads, and the comment would be past it.
	/// </summary>
	public static byte[] OggFlacAtThePageLimit ()
	{
		var seed = TestBuilders.OggFlac.CreateWithMetadata ("Hostile", "Artist");
		var identPage = seed.AsSpan (0, seed.AsSpan (4).IndexOf ("OggS"u8) + 4);
		var mapping = identPage.Slice (27 + identPage[26]).ToArray ();
		var picture = FlacBlock (6, FlacCover ().RenderContent ().ToArray (), last: false);
		var comment = FlacBlock (4, TestBuilders.VorbisComment.CreateCommentsContent ("Hostile", "Artist"), last: true);
		var padding = FlacBlock (1, [], last: false);
		var first = 255 - 1 - ((picture.Length / 255) + 1);
		var pages = new List<byte[]> {
			OggPageHelper.BuildOggPage ([mapping, picture, .. Enumerable.Repeat (padding, first)], OggPageFlags.BeginOfStream, 0, 1, 0),
		};
		byte[][] full = [.. Enumerable.Repeat (padding, 255)];
		const int last = OggPageHelper.MaxFlacHeaderPages - 1;
		for (var sequence = 1u; sequence < last; sequence++)
			pages.Add (OggPageHelper.BuildOggPage (full, OggPageFlags.None, 0, 1, sequence));
		pages.Add (OggPageHelper.BuildOggPage ([.. Enumerable.Repeat (padding, 254), comment], OggPageFlags.EndOfStream, 0, 1, last));
		return Concat ([.. pages]);
	}

	// A comment longer than a page with the cover in it, and on its last page a packet that is not a Vorbis header
	// (first byte 0) before the setup header. Both are mid-page, so the page loop reads on (Vorbis I §4.3.1). The
	// rebuilt pages put the 0 packet first on a fresh page, where the page loop would stop; the packet scan reads
	// the same packets from them as a full read does.
	static byte[] VorbisJunkAfterLongComment ()
	{
		var comment = VorbisWithCover ();
		comment.Description = new string ('d', 70_000);
		var packet = TestBuilders.Ogg.CreateCommentPacket (comment);
		var whole = packet.Length / (255 * 255) * (255 * 255);
		var pages = new List<byte[]> { OggPageHelper.BuildOggPage ([TestBuilders.Ogg.CreateIdentificationPacket ()], OggPageFlags.BeginOfStream, 0, 1, 0) };
		uint sequence = 1;
		for (var at = 0; at < whole; at += 255 * 255) {
			var flags = at == 0 ? OggPageFlags.None : OggPageFlags.Continuation;
			pages.Add (OggPageHelper.BuildMultiPagePacket (Concat (packet.AsSpan (at, 255 * 255).ToArray (), [0]), flags, 0, 1, sequence++).Pages[0]);
		}

		pages.Add (OggPageHelper.BuildOggPage ([packet.AsSpan (whole).ToArray (), [0, 1, 2, 3], TestBuilders.Ogg.CreateSetupPacket ()], OggPageFlags.Continuation, 0, 1, sequence));
		return Concat ([.. pages]);
	}

	static byte[] FlacBlock (byte type, byte[] body, bool last) =>
		Concat ([(byte)(type | (last ? 0x80 : 0)), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length], body);

	// With inMovie, the meta is a moov child in the QuickTime form: a plain container, with no version and flags.
	static byte[] QuickTimeKeys (bool inMovie = false)
	{
		var title = TestBuilders.Mp4.CreateMdtaItem (1, "Hostile");
		var art = TestBuilders.Mp4.CreateMdtaItem (2, Mp4AtomMapping.TypeJpeg, s_cover);
		string[] keys = ["title", "com.apple.quicktime.artwork"];
		return inMovie
			? TestBuilders.Mp4.CreateWithKeyedMeta ("mdta", TestBuilders.Mp4.KeysPayload (keys), [title, art], inMovie: true, udtaExtra: null)
			: TestBuilders.Mp4.CreateWithMdtaIlst (keys, title, art);
	}

	// moov holds udta nested `depth` deep after the ilst that holds the cover.
	static byte[] DeepUdta (int depth)
	{
		var inner = TestBuilders.Mp4.CreateBox ("free", []);
		for (var i = 0; i < depth; i++)
			inner = TestBuilders.Mp4.CreateBox ("udta", inner);
		return InMoov (inner);
	}

	// A udta whose 64-bit size runs past moov, holding a meta with an artist: a box that runs past its parent
	// (ISO/IEC 14496-12 §4.2). What a full read makes of it is what a skip read must make of it.
	static byte[] OverrunningUdta ()
	{
		var data = TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, 1, 0, 0, 0, 0, .. "Second"u8.ToArray ()]);
		var ilst = TestBuilders.Mp4.CreateBox ("ilst", TestBuilders.Mp4.CreateBox ("\u00A9ART", data));
		var hdlr = TestBuilders.Mp4.CreateBox ("hdlr", [.. new byte[8], .. "mdir"u8.ToArray (), .. new byte[13]]);
		var meta = TestBuilders.Mp4.CreateBox ("meta", [.. new byte[4], .. hdlr, .. ilst]);
		var header = new byte[16];
		BinaryPrimitives.WriteUInt32BigEndian (header, 1);
		"udta"u8.CopyTo (header.AsSpan (4));
		BinaryPrimitives.WriteUInt64BigEndian (header.AsSpan (8), 1_000_000);
		return Concat (header, meta);
	}

	// The cover file with one more box at the end of moov. A covr box there is not an ilst item, so it is not a
	// picture to a full read.
	static byte[] InMoov (byte[] inner)
	{
		var covered = TestBuilders.Mp4.CreateWithCoverArt (s_cover, 13);
		var moov = covered.AsSpan ().IndexOf ("moov"u8) - 4;
		var moovSize = (int)BinaryPrimitives.ReadUInt32BigEndian (covered.AsSpan (moov));
		var grown = Concat (covered.AsSpan (0, moov + moovSize).ToArray (), inner, covered.AsSpan (moov + moovSize).ToArray ());
		BinaryPrimitives.WriteUInt32BigEndian (grown.AsSpan (moov), (uint)(moovSize + inner.Length));
		return grown;
	}

	// A tag with an extended header (ID3v2.3 §3.2: size excluding itself, flags, padding size; ID3v2.4 §3.2: syncsafe
	// size including itself, one flag byte), then a title, an artist and the cover.
	// With extended given, the extended header is those bytes alone: a size that is under 4, the size field itself
	// (v2.3 0xFFFFFFFD wraps to 1 once the 4 bytes of the field are added; v2.4 2 includes them).
	static byte[] ExtendedHeaderTag (byte version, byte[]? extended = null)
	{
		extended ??= version == 3 ? [0, 0, 0, 6, 0, 0, 0, 0, 0, 0] : [0, 0, 0, 6, 1, 0];
		var frames = Concat (
			extended,
			TestBuilders.Id3v2.CreateFrame ("TIT2", [0, .. "Hostile"u8.ToArray ()], version),
			TestBuilders.Id3v2.CreateFrame ("TPE1", [0, .. "Artist"u8.ToArray ()], version),
			TestBuilders.Id3v2.CreateFrame ("APIC", PictureBody (), version));
		return Concat (TestBuilders.Id3v2.CreateHeaderWithFlags (version, (uint)frames.Length, 0x40), frames);
	}

	// A tag, then MPEG-1 Layer III frames whose first holds a Xing header (after the 4-byte header and 32 bytes of
	// side information) with a frame count and, as LAME writes it, the size of the whole file. That size fits the
	// file only when the bytes before the audio are counted as stored.
	static byte[] XingFile (byte[] tag)
	{
		var frames = AacTestBuilder.Mp3Frames (8);
		var file = Concat (tag, frames);
		var xing = tag.Length + 36;
		"Xing"u8.CopyTo (file.AsSpan (xing));
		BinaryPrimitives.WriteUInt32BigEndian (file.AsSpan (xing + 4), 3);
		BinaryPrimitives.WriteUInt32BigEndian (file.AsSpan (xing + 8), 1000);
		BinaryPrimitives.WriteUInt32BigEndian (file.AsSpan (xing + 12), (uint)file.Length);
		return file;
	}

	// Sixty bytes of audio after a tag whose picture ends with an ID3v1 block: the last 128 bytes of the file, where a
	// reader looks for ID3v1 (https://id3.org/ID3v1), start inside the ID3v2 tag.
	static byte[] Id3v1InsideTag ()
	{
		var cover = Concat (s_cover, Id3v1 ().AsSpan (0, 68).ToArray ());
		var tag = new Id3v2Tag { Title = "Hostile", Artist = "Artist", Pictures = [new PictureFrame ("image/jpeg", PictureType.FrontCover, "Front", new BinaryData (cover))] };
		var audio = new byte[60];
		AacTestBuilder.Mp3Frames (1).AsSpan (0, 4).CopyTo (audio);
		return Concat (tag.Render ().ToArray (), audio);
	}

	static byte[] PictureV22 ()
	{
		var title = TestBuilders.Id3v2.CreateTextFrameV22 ("TT2", "Hostile");
		var frame = TestBuilders.Id3v2.CreateFrameV22 ("PIC", PictureBody ());
		var frames = Concat (title, frame);
		return Concat (TestBuilders.Id3v2.CreateHeader (2, (uint)frames.Length), frames);
	}

	// Encoding 0, "image/jpeg" NUL, front cover, empty description, then the JPEG: the layout this reader takes
	// for both APIC and v2.2 PIC.
	static byte[] PictureBody () => Concat ([0], "image/jpeg\0"u8.ToArray (), [3, 0], s_cover);

	static byte[] Unsync ()
	{
		var title = TestBuilders.Id3v2.CreateFrame ("TIT2", [0, .. "Hostile"u8.ToArray ()], 3);
		var apic = TestBuilders.Id3v2.CreateFrame ("APIC", PictureBody (), 3);
		var tag = TestBuilders.Id3v2.CreateTagWithUnsynchronization (3, Concat (title, apic));
		return Concat (tag, AacTestBuilder.Mp3Frames (2));
	}

	static byte[] Id3Carrier (byte[] seed, string ext)
	{
		var tag = Id3 (Picture ());
		object file;
		switch (ext) {
			case ".dsf": {
					var read = DsfFile.Read (seed);
					Assert.IsTrue (read.IsSuccess, read.Error);
					read.File!.Id3v2Tag = tag;
					file = read.File;
					break;
				}
			case ".dff": {
					var read = DffFile.Read (seed);
					Assert.IsTrue (read.IsSuccess, read.Error);
					read.File!.Id3v2Tag = tag;
					file = read.File;
					break;
				}
			// A stream read leaves the SSND sound in the stream, so the AIFF seed is read from memory to render it. (The
			// builder's FORM used to end before SSND, so a stream read never reached it.)
			case ".aif": {
					var read = AiffFile.Read (seed);
					Assert.IsTrue (read.IsSuccess, read.Error);
					read.File!.Id3v2Tag = tag;
					file = read.File;
					break;
				}
			default: {
					var read = MediaFile.Read (new MemoryStream (seed, writable: false), "seed" + ext);
					Assert.IsTrue (read.IsSuccess, ext + " " + read.Error);
					((WavFile)read.File!).Id3v2Tag = tag;
					file = read.File!;
					break;
				}
		}

		return Render (file, seed)!;
	}

	static byte[] Program () => MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options {
		VideoFrames = 1,
		AudioFrames = 0,
		AudioKind = MpegPsTestBuilder.Audio.None
	});

	static byte[] ApeAudio (byte[] tag)
	{
		var audio = new byte[180];
		"MAC "u8.CopyTo (audio);
		BinaryPrimitives.WriteUInt16LittleEndian (audio.AsSpan (4), 3990);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (8), 52);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (12), 24);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (24), 1000);
		BinaryPrimitives.WriteUInt16LittleEndian (audio.AsSpan (52), 2000);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (56), 4410);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (60), 4410);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (64), 100);
		BinaryPrimitives.WriteUInt16LittleEndian (audio.AsSpan (68), 16);
		BinaryPrimitives.WriteUInt16LittleEndian (audio.AsSpan (70), 2);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (72), 44100);
		return Concat (audio, tag);
	}

	static byte[] ApeCoverTag ()
	{
		var tag = new ApeTag { Title = "Hostile", Artist = "Artist" };
		tag.Pictures = [new ApePicture ("cover.jpg", PictureType.FrontCover, new BinaryData (s_cover))];
		return tag.RenderWithOptions (includeHeader: true).ToArray ();
	}

	// Title, a text "Cover Art URL", the binary front cover and an external-locator "Cover Art (Back)":
	// APEv2 allows text and locator values under any key, so only the binary item is a picture.
	static byte[] ApeMixedTag () => TestBuilders.Ape.CreateTagFromItems ([
		TestBuilders.Ape.CreateItem ("Title", "Hostile"),
		TestBuilders.Ape.CreateItem ("Cover Art URL", "http://example.test/a"),
		ApeItem ("Cover Art (Front)", Concat ("cover.jpg\0"u8.ToArray (), s_cover), flags: 2),
		ApeItem ("Cover Art (Back)", "http://example.test/b"u8.ToArray (), flags: 4),
	]);

	static byte[] ApeItem (string key, byte[] value, uint flags)
	{
		var keyBytes = Encoding.ASCII.GetBytes (key);
		var item = new byte[8 + keyBytes.Length + 1 + value.Length];
		BinaryPrimitives.WriteUInt32LittleEndian (item, (uint)value.Length);
		BinaryPrimitives.WriteUInt32LittleEndian (item.AsSpan (4), flags);
		keyBytes.CopyTo (item, 8);
		value.CopyTo (item, 9 + keyBytes.Length);
		return item;
	}

	static byte[] Id3v1 ()
	{
		var tag = new byte[128];
		"TAG"u8.CopyTo (tag);
		"Footer"u8.CopyTo (tag.AsSpan (3));
		tag[127] = 255;
		return tag;
	}

	static byte[] AsfPicture (bool library)
	{
		var picture = new AsfPicture ("image/jpeg", PictureType.FrontCover, "Front", new BinaryData (s_cover)).Render ().ToArray ();
		var extra = library
			? AsfMetadataLibraryTests.HeaderExtension (AsfMetadataLibraryTests.Library (AsfMetadataLibraryTests.RawRecord ("WM/Picture", 1, picture)))
			: AsfTestBuilder.CreateExtendedContentDescriptionObject (
				AsfDescriptor.CreateString ("WM/AlbumTitle", "Kept"), AsfDescriptor.CreateBinary ("WM/Picture", picture));
		var header = AsfTestBuilder.CreateHeaderObject (
			AsfTestBuilder.CreateFilePropertiesObject (1000, 128000),
			AsfTestBuilder.CreateAudioStreamPropertiesObject (),
			AsfTestBuilder.CreateContentDescriptionObject ("Hostile", "Artist"),
			extra);
		return Concat (header, AsfTestBuilder.CreateDataObject (0));
	}

	// The Extended Content Description ends inside its second descriptor, after the name: the shape of
	// h2/hostile/o-asf-ecd-cut-descriptor.wma. The Content Description follows it.
	static byte[] AsfCutDescriptor ()
	{
		var album = DescriptorBytes (AsfDescriptor.CreateString ("WM/AlbumTitle", "Kept"));
		var name = AsfTestBuilder.CreateUtf16String ("WM/Picture");
		var cut = new byte[24 + 2 + album.Length + 2 + name.Length];
		AsfGuids.ExtendedContentDescriptionObject.Render ().Span.CopyTo (cut);
		BinaryPrimitives.WriteUInt64LittleEndian (cut.AsSpan (16), (ulong)cut.Length);
		BinaryPrimitives.WriteUInt16LittleEndian (cut.AsSpan (24), 2);
		album.CopyTo (cut, 26);
		BinaryPrimitives.WriteUInt16LittleEndian (cut.AsSpan (26 + album.Length), (ushort)name.Length);
		name.CopyTo (cut, 28 + album.Length);
		var header = AsfTestBuilder.CreateHeaderObject (
			AsfTestBuilder.CreateFilePropertiesObject (1000, 128000),
			AsfTestBuilder.CreateAudioStreamPropertiesObject (),
			cut,
			AsfTestBuilder.CreateContentDescriptionObject ("Hostile", "Artist"));
		return Concat (header, AsfTestBuilder.CreateDataObject (0));
	}

	static byte[] DescriptorBytes (AsfDescriptor descriptor)
	{
		var name = descriptor.RenderName ().ToArray ();
		var value = descriptor.RenderValue ().ToArray ();
		var bytes = new byte[2 + name.Length + 4 + value.Length];
		BinaryPrimitives.WriteUInt16LittleEndian (bytes, (ushort)name.Length);
		name.CopyTo (bytes, 2);
		BinaryPrimitives.WriteUInt16LittleEndian (bytes.AsSpan (2 + name.Length), (ushort)descriptor.Type);
		BinaryPrimitives.WriteUInt16LittleEndian (bytes.AsSpan (4 + name.Length), (ushort)value.Length);
		value.CopyTo (bytes, 6 + name.Length);
		return bytes;
	}

	// A JPEG attachment and a font attachment: only the image is a picture.
	static byte[] Matroska ()
	{
		var cover = Nesting.EbmlElement (0x61A7, Nesting.Concat (
			Nesting.EbmlElement (0x466E, "cover.jpg"u8),
			Nesting.EbmlElement (0x4660, "image/jpeg"u8),
			Nesting.EbmlElement (0x467E, "Front"u8),
			Nesting.EbmlElement (0x465C, s_cover)));
		var font = Nesting.EbmlElement (0x61A7, Nesting.Concat (
			Nesting.EbmlElement (0x466E, "font.ttf"u8),
			Nesting.EbmlElement (0x4660, "font/ttf"u8),
			Nesting.EbmlElement (0x465C, "not an image"u8)));
		var header = Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (0x4282, "matroska"u8));
		var info = Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (MatroskaIds.SegmentTitle, "Hostile"u8));
		return Nesting.Concat (header, Nesting.EbmlElement (MatroskaIds.Segment, Nesting.Concat (
			info, Nesting.EbmlElement (MatroskaIds.Attachments, Nesting.Concat (cover, font)))));
	}

	static byte[] WithByte (byte[] bytes, int at, byte value)
	{
		var copy = (byte[])bytes.Clone ();
		copy[at] = value;
		return copy;
	}

	static byte[] WithU32 (byte[] bytes, int at, uint value)
	{
		var copy = (byte[])bytes.Clone ();
		BinaryPrimitives.WriteUInt32LittleEndian (copy.AsSpan (at), value);
		return copy;
	}

	static byte[] WithBytes (byte[] bytes, int at, ReadOnlySpan<byte> value)
	{
		var copy = (byte[])bytes.Clone ();
		value.CopyTo (copy.AsSpan (at));
		return copy;
	}

	public static byte[] Concat (params byte[][] parts)
	{
		var result = new byte[parts.Sum (part => part.Length)];
		var offset = 0;
		foreach (var part in parts) {
			part.CopyTo (result, offset);
			offset += part.Length;
		}

		return result;
	}

	delegate BinaryData RenderData (ReadOnlySpan<byte> originalData);

	delegate byte[] RenderBytes (ReadOnlySpan<byte> originalData);

	/// <summary>A stream that reads once and cannot seek.</summary>
	public sealed class OneShot (byte[] data) : Stream
	{
		int _at;

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException ();
		public override long Position { get => throw new NotSupportedException (); set => throw new NotSupportedException (); }
		public override void Flush () { }
		public override int Read (byte[] buffer, int offset, int count)
		{
			var n = Math.Min (count, data.Length - _at);
			data.AsSpan (_at, n).CopyTo (buffer.AsSpan (offset));
			_at += n;
			return n;
		}
		public override long Seek (long offset, SeekOrigin origin) => throw new NotSupportedException ();
		public override void SetLength (long value) => throw new NotSupportedException ();
		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}
}
