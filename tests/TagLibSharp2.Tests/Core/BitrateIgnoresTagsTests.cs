// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// #285: <c>AudioProperties.Bitrate</c> is the audio over the duration, never the file over it. The same audio under no
/// tag, a small tag or a 60 KB tag or picture reports the same bitrate, on every entry point, and the bitrate is the
/// one an independent count of the audio bytes gives. The formats here took the whole file size as the audio: Opus
/// (RFC 7845 §3: OpusHead and OpusTags come before the audio pages), Ogg FLAC (the Ogg mapping puts the metadata
/// packets, PICTURE among them, before the audio), WavPack, Monkey's Audio and Musepack (APEv2, Lyrics3 and ID3v1 follow
/// the audio and are no part of it).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class BitrateIgnoresTagsTests
{
	const uint Serial = 0x5EED;
	const int AudioPages = 20;
	const int PageAudioBytes = 1200;
	const int LargeTag = 60_000;

	static readonly string[] Formats = ["opus", "oggflac", "wavpack", "ape", "ape-old", "mpc-sv7", "mpc-sv8", "mpc-sv8-chapters"];

	static readonly string[] Entries = ["span", "stream", "stream-skip-pictures", "forward-only-stream", "path"];

	static readonly string[] Tags = ["none", "small", "large", "picture", "small-id3v1", "large-id3v1"];

	// What a fixture holds: the file, the bytes of its audio, and the seconds the audio lasts.
	readonly record struct Fixture (byte[] File, long AudioBytes, double Seconds, string Extension);

	public static IEnumerable<object[]> Rows () =>
		from format in Formats
		from tag in Tags
		from entry in Entries
		where Applies (format, tag)
		select new object[] { format, tag, entry };

	// The Ogg codecs keep their tags in the comment packet, and Ogg FLAC also in a PICTURE block; ID3v1 follows the audio
	// of the APE carriers alone.
	static bool Applies (string format, string tag) => tag switch {
		"picture" => format is "opus" or "oggflac",
		"small-id3v1" or "large-id3v1" => format is not ("opus" or "oggflac"),
		_ => true,
	};

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Bitrate_IsTheAudioOverTheDuration_AndIsTheSameUnderEveryTag (string format, string tag, string entry)
	{
		var fixture = Build (format, tag, AudioPages * PageAudioBytes);
		var untagged = Build (format, "none", AudioPages * PageAudioBytes);

		var bitrate = BitrateOf (fixture, entry);
		var untaggedBitrate = BitrateOf (untagged, "span");

		var expected = fixture.AudioBytes * 8 / fixture.Seconds / 1000;
		Assert.AreEqual (expected, bitrate, expected * 0.03 + 1, $"{format} {tag} {entry}: an independent count of the audio gives {expected:F1} kbps");
		// The bitrate is in whole kilobits a second, cut not rounded (BitRatePastIntTests.KbpsOfRealBitsPerSecond), so
		// the count gives it exactly. The allowance above let through a duration that was off by a twentieth.
		Assert.AreEqual ((int)expected, bitrate, $"{format} {tag} {entry}: an independent count of the audio gives {expected:F3} kbps");
		Assert.AreEqual (untaggedBitrate, bitrate, $"{format} {tag} {entry}: the tag changed the bitrate");
	}

	[TestMethod]
	[DynamicData (nameof (FormatRows))]
	public void Bitrate_AgreesAcrossSpanStreamAndPath (string format)
	{
		var fixture = Build (format, "large", AudioPages * PageAudioBytes);

		var bitrates = Entries.Select (entry => BitrateOf (fixture, entry)).Distinct ().ToArray ();

		Assert.HasCount (1, bitrates, $"{format}: {string.Join (", ", Entries.Select (entry => $"{entry} {BitrateOf (fixture, entry)}"))}");
	}

	public static IEnumerable<object[]> FormatRows () => Formats.Select (format => new object[] { format });

	// A stream read goes on reading only the headers, the tail and the page the duration is in: a bitrate over the audio
	// does not take the audio into memory.
	[TestMethod]
	[DynamicData (nameof (FormatRows))]
	public void StreamRead_DoesNotReadTheAudio (string format)
	{
		const int Audio = 2_000_000;
		var fixture = Build (format, "small", Audio, pagePackets: 40);
		using var counted = new CountingStream (new MemoryStream (fixture.File));

		var result = MediaFile.Read (counted, fixture.Extension);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsGreaterThan (0, ((IMediaFile)result.File!).AudioProperties!.Bitrate, format);
		Assert.IsLessThan (fixture.File.Length / 4, counted.BytesRead, $"{format}: read {counted.BytesRead} of {fixture.File.Length}");
	}

	// The sizes and offsets the audio length is taken from (Ogg header ends, the APE descriptor, the WavPack block, Musepack
	// packets, the tag location) are read from bytes that may be cut or changed: no read throws, on any entry point.
	static readonly string[] HostileEntries = ["span", "stream", "forward-only-stream"];

	public static IEnumerable<object[]> HostileRows () =>
		from format in Formats
		from entry in HostileEntries
		select new object[] { format, entry };

	[TestMethod]
	[DynamicData (nameof (HostileRows))]
	[Timeout (120_000)]
	public void Read_OfCutOrChangedBytes_DoesNotThrow (string format, string entry)
	{
		var fixture = Build (format, format is "opus" or "oggflac" ? "small" : "small-id3v1", 3 * PageAudioBytes);

		void Read (byte[] bytes) => BitrateOf (fixture with { File = bytes }, entry, requireSuccess: false);

		Hostile.EveryTruncation (fixture.File, Read);
		Hostile.ByteFlips (fixture.File, Read);
	}

	static int BitrateOf (Fixture fixture, string entry, bool requireSuccess = true)
	{
		MediaFileResult result;
		var name = "song." + fixture.Extension;
		switch (entry) {
			case "span":
				result = MediaFile.ReadFromData (fixture.File, name);
				break;
			case "stream":
				result = MediaFile.Read (new MemoryStream (fixture.File, writable: false), name);
				break;
			case "stream-skip-pictures":
				result = MediaFile.Read (new MemoryStream (fixture.File, writable: false), new MediaReadOptions { SkipPictures = true }, name);
				break;
			case "forward-only-stream":
				result = MediaFile.Read (new ForwardOnly (fixture.File), name);
				break;
			default:
				var files = new MockFileSystem ();
				files.AddFile ("/music/" + name, fixture.File);
				result = MediaFile.Read ("/music/" + name, files);
				break;
		}

		if (!requireSuccess)
			return 0;
		Assert.IsTrue (result.IsSuccess, $"{entry}: {result.Error}");
		return ((IMediaFile)result.File!).AudioProperties!.Bitrate;
	}

	static Fixture Build (string format, string tag, int audioBytes, int pagePackets = 1) => format switch {
		"opus" => Opus (tag, audioBytes, pagePackets),
		"oggflac" => OggFlac (tag, audioBytes, pagePackets),
		// WavPack's first block header is the audio's own; the other headers come before it.
		"wavpack" => Apev2Carrier (TestBuilders.WavPack.CreateMinimal (), headerIsAudio: true, tag, audioBytes, "wv", seconds: 1),
		"ape" => Apev2Carrier (TestBuilders.MonkeysAudio.CreateMinimal (), headerIsAudio: false, tag, audioBytes, "ape", seconds: 1),
		"ape-old" => Apev2Carrier (TestBuilders.MonkeysAudio.CreateMinimal (version: 3950), headerIsAudio: false, tag, audioBytes, "ape", seconds: 1),
		"mpc-sv7" => Apev2Carrier (Sv7Header (), headerIsAudio: false, tag, audioBytes, "mpc", seconds: 38 * 1152 / 44100.0),
		"mpc-sv8" => Musepack8 (tag, audioBytes, chapterBytes: 0),
		// A chapter (CT) packet, larger than a stream read keeps, between the seek table offset and the audio.
		_ => Musepack8 (tag, audioBytes, chapterBytes: 5000),
	};

	// The audio of an APEv2 carrier: the bytes after its header (WavPack's too) up to its tags.
	static Fixture Apev2Carrier (byte[] header, bool headerIsAudio, string tag, int audioBytes, string extension, double seconds)
	{
		var audio = new byte[audioBytes];
		for (var i = 0; i < audio.Length; i++)
			audio[i] = (byte)(i * 31 + 7);
		return new Fixture ([.. header, .. audio, .. ApeTail (tag)], audioBytes + (headerIsAudio ? header.Length : 0), seconds, extension);
	}

	static byte[] ApeTail (string tag)
	{
		var tail = new List<byte> ();
		if (tag.Contains ("none", StringComparison.Ordinal))
			return [];
		var large = tag.StartsWith ("large", StringComparison.Ordinal);
		tail.AddRange (large
			? TestBuilders.Ape.CreateTagFromItems ([TestBuilders.Ape.CreateItem ("Cover Art (Front)", new string ('A', LargeTag))])
			: TestBuilders.Ape.CreateTag ("Title"));
		if (tag.EndsWith ("id3v1", StringComparison.Ordinal)) {
			var id3 = new byte[128];
			"TAG"u8.CopyTo (id3);
			tail.AddRange (id3);
		}

		return [.. tail];
	}

	static byte[] Sv7Header ()
	{
		var header = new byte[24];
		"MP+"u8.CopyTo (header);
		header[3] = 0x17;
		BinaryPrimitives.WriteUInt32LittleEndian (header.AsSpan (4), 38);
		return header;
	}

	// The SH, SO, AP, ST and SE packets, in the order the Musepack files in the wild hold them (SO holds the offset of ST
	// from its own start); the audio is the AP packet.
	static Fixture Musepack8 (string tag, int audioBytes, int chapterBytes)
	{
		byte[] sh = [0, 0, 0, 0, 8, .. MpcVarInt (44100), .. MpcVarInt (0), 0x00, 0x10];
		var audio = new byte[audioBytes];
		for (var i = 0; i < audio.Length; i++)
			audio[i] = (byte)(i * 31 + 7);
		var ap = MpcPacket ("AP", audio);
		var chapters = chapterBytes > 0 ? MpcPacket ("CT", new byte[chapterBytes]) : [];
		var so = MpcPacket ("SO", MpcVarInt (0));
		// SO's own size depends on the offset it holds, which is its size and the packets up to ST.
		for (var pass = 0; pass < 3; pass++)
			so = MpcPacket ("SO", MpcVarInt (so.Length + chapters.Length + ap.Length));
		byte[] file = [.. "MPCK"u8, .. MpcPacket ("SH", sh), .. MpcPacket ("RG", new byte[10]), .. so, .. chapters, .. ap, .. MpcPacket ("ST", new byte[8]), .. MpcPacket ("SE", []), .. ApeTail (tag)];
		return new Fixture (file, ap.Length, 1, "mpc");
	}

	// SV8's variable-length integer: seven bits to a byte, the most significant group first, the high bit set while more
	// follow.
	static byte[] MpcVarInt (long value)
	{
		var groups = new List<byte> { (byte)(value & 0x7F) };
		for (value >>= 7; value > 0; value >>= 7)
			groups.Insert (0, (byte)(0x80 | (value & 0x7F)));
		return [.. groups];
	}

	// A packet is its key, its size (which counts the key and the size itself) and its payload.
	static byte[] MpcPacket (string key, byte[] payload)
	{
		for (var sizeBytes = 1; ; sizeBytes++) {
			var total = 2 + sizeBytes + payload.Length;
			var size = MpcVarInt (total);
			if (size.Length == sizeBytes)
				return [.. Encoding.ASCII.GetBytes (key), .. size, .. payload];
		}
	}

	// A pre-skip as real Opus files carry one: 312 is what opusenc writes.
	const int OpusPreSkip = 312;

	// Each packet starts with the TOC byte 0xFC: configuration 31, a 20 ms CELT frame, and code 0, one frame in the
	// packet (RFC 6716 section 3.1), so a packet is 960 samples at 48 kHz and a page's granule position rises by that
	// for each of its packets. The stream plays for its last granule position less the pre-skip (RFC 7845 section 4.3).
	static Fixture Opus (string tag, int audioBytes, int pagePackets)
	{
		var head = OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusHeadPacket (preSkip: OpusPreSkip)], OggPageFlags.BeginOfStream, 0, Serial, 0);
		var (tagPages, next) = OggPageHelper.BuildMultiPagePacket ([.. "OpusTags"u8, .. VorbisCommentBody (tag)], OggPageFlags.None, 0, Serial, 1);
		var (audio, _) = AudioPagesOf (0xFC, audioBytes, pagePackets, next, granulePerPage: 960 * pagePackets);
		var seconds = (960.0 * pagePackets * audio.Count - OpusPreSkip) / 48000;
		return new Fixture ([.. head, .. tagPages.SelectMany (page => page), .. audio.SelectMany (page => page)], audio.Sum (page => (long)page.Length), seconds, "opus");
	}

	// The Ogg FLAC mapping: the first packet holds STREAMINFO (one second) and declares the metadata packets after it.
	static Fixture OggFlac (string tag, int audioBytes, int pagePackets)
	{
		var identification = OggPageHelper.ExtractHeaderPackets (TestBuilders.OggFlac.CreateWithMetadata ("Title"), maxPackets: 2).Packets[0];
		var picture = tag == "picture";
		BinaryPrimitives.WriteUInt16BigEndian (identification.AsSpan (7), (ushort)(picture ? 2 : 1));
		var packets = new List<byte[]> {
			Block (picture ? (byte)4 : (byte)0x84, VorbisCommentBody (picture ? "none" : tag)),
		};
		if (picture)
			packets.Add (Block (0x86, PictureBody ()));

		var first = OggPageHelper.BuildOggPage ([identification], OggPageFlags.BeginOfStream, 0, Serial, 0);
		var pages = new List<byte[]> ();
		var sequence = 1u;
		foreach (var packet in packets) {
			var (built, nextSequence) = OggPageHelper.BuildMultiPagePacket (packet, OggPageFlags.None, 0, Serial, sequence);
			pages.AddRange (built);
			sequence = nextSequence;
		}

		var (audio, _) = AudioPagesOf (0xFF, audioBytes, pagePackets, sequence, granulePerPage: 44100 / AudioPages);
		return new Fixture ([.. first, .. pages.SelectMany (page => page), .. audio.SelectMany (page => page)], audio.Sum (page => (long)page.Length), 1, "oga");
	}

	static byte[] Block (byte typeAndLast, byte[] body) =>
		[typeAndLast, (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body];

	static byte[] PictureBody ()
	{
		var data = new byte[LargeTag];
		return [.. UInt32BE (3), .. UInt32BE (10), .. "image/jpeg"u8, .. UInt32BE (0), .. UInt32BE (1), .. UInt32BE (1), .. UInt32BE (24), .. UInt32BE (0), .. UInt32BE ((uint)data.Length), .. data];
	}

	static byte[] UInt32BE (uint value)
	{
		var bytes = new byte[4];
		BinaryPrimitives.WriteUInt32BigEndian (bytes, value);
		return bytes;
	}

	// The audio pages: pagePackets packets of PageAudioBytes to a page, granules rising, the last page ends the stream.
	static (List<byte[]> Pages, double Seconds) AudioPagesOf (byte first, int audioBytes, int pagePackets, uint sequence, int granulePerPage)
	{
		var pages = new List<byte[]> ();
		var count = Math.Max (1, audioBytes / (PageAudioBytes * pagePackets));
		for (var page = 0; page < count; page++) {
			var packets = new byte[pagePackets][];
			for (var packet = 0; packet < pagePackets; packet++) {
				packets[packet] = new byte[PageAudioBytes];
				packets[packet][0] = first;
				if (first == 0xFF)
					packets[packet][1] = 0xF8;
				for (var i = 2; i < PageAudioBytes; i++)
					packets[packet][i] = (byte)(page * 37 + i);
			}

			var flags = page == count - 1 ? OggPageFlags.EndOfStream : OggPageFlags.None;
			pages.Add (OggPageHelper.BuildOggPage (packets, flags, (ulong)granulePerPage * (ulong)(page + 1), Serial, sequence + (uint)page));
		}

		return (pages, (double)granulePerPage * count / (first == 0xFC ? 48000 : 44100));
	}

	// A Vorbis comment: vendor, then a title and a COMMENT field as large as the tag shape says.
	static byte[] VorbisCommentBody (string tag)
	{
		var fields = new List<string> ();
		if (tag != "none")
			fields.Add ("TITLE=Title");
		if (tag is "large" or "picture")
			fields.Add ("COMMENT=" + new string ('x', LargeTag));
		var body = new List<byte> ();
		var vendor = Encoding.UTF8.GetBytes ("TagLibSharp2");
		body.AddRange (BitConverter.GetBytes ((uint)vendor.Length));
		body.AddRange (vendor);
		body.AddRange (BitConverter.GetBytes ((uint)fields.Count));
		foreach (var field in fields) {
			var bytes = Encoding.UTF8.GetBytes (field);
			body.AddRange (BitConverter.GetBytes ((uint)bytes.Length));
			body.AddRange (bytes);
		}

		return [.. body];
	}

	sealed class ForwardOnly (byte[] data) : Stream
	{
		readonly MemoryStream _inner = new (data, writable: false);

		public override bool CanRead => true;

		public override bool CanSeek => false;

		public override bool CanWrite => false;

		public override long Length => throw new NotSupportedException ();

		public override long Position {
			get => throw new NotSupportedException ();
			set => throw new NotSupportedException ();
		}

		public override void Flush ()
		{
		}

		public override int Read (byte[] buffer, int offset, int count) => _inner.Read (buffer, offset, count);

		public override long Seek (long offset, SeekOrigin origin) => throw new NotSupportedException ();

		public override void SetLength (long value) => throw new NotSupportedException ();

		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}
}
