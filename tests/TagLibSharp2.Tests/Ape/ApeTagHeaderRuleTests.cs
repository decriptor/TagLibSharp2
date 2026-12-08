// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Reflection;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Mpeg;
using TagLibSharp2.WavPack;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// An APEv2 tag has a header only when the footer sets bit 31 ("Tag contains a header") and the 32 bytes in front
/// of the items start with "APETAGEX". The span read, the stream read of every carrier and the MPEG-PS trailer
/// search apply that one rule, so a footer whose bit 31 is set with no header in front reads the same everywhere.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public sealed class ApeTagHeaderRuleTests
{
	static readonly string[] Extensions = [".ape", ".wv", ".mpc", ".aac"];
	static readonly int[] Paddings = [0, 4096];
	static readonly bool[] Flags = [false, true];

	public static IEnumerable<object[]> Cases =>
		from ext in Extensions
		from padding in Paddings
		from flag in Flags
		select new object[] { ext, padding, flag };

	/// <summary>
	/// The path read of a file whose tag claims a header it does not have shows what the span read shows: the same
	/// tag and the same audio properties. A tag that starts less than 32 bytes after the audio header is the case
	/// where taking the claim at its word reads audio as tag, or finds no room for the tag at all.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void PathRead_FooterClaimsAHeaderItDoesNotHave_ReadsWhatTheSpanReadReads (string ext, int padding, bool flag)
	{
		var data = Nesting.Concat (Audio (ext), new byte[padding], FooterOnly ("Title", flag));

		var span = MediaFile.ReadFromData (data, "x" + ext);
		var fs = new MockFileSystem ();
		fs.AddFile ("/in" + ext, data);
		var path = MediaFile.Read ("/in" + ext, fs);

		Assert.IsTrue (span.IsSuccess, span.Error);
		Assert.IsTrue (path.IsSuccess, path.Error);
		Assert.AreEqual ("Title", span.Tag?.Title, "span");
		Assert.AreEqual ("Title", path.Tag?.Title, "path");
		AssertSameProperties (((IMediaFile)span.File!).AudioProperties, ((IMediaFile)path.File!).AudioProperties);
	}

	/// <summary>
	/// An appended ID3v2 tag before an APEv2 tag that ends the file is found when that tag's footer claims a header
	/// it does not have (ID3v2.4 section 5: a tag appended "before tags from other tagging systems").
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void MpegPs_AppendedTagBeforeApeThatClaimsAHeader_IsTheId3v2Tag (bool flag)
	{
		var data = Nesting.Concat (MpegPsTestBuilder.ProgramStream (), MpegPsAppendedTagTests.Appended ("Before Ape"), FooterOnly ("Ape", flag));

		var span = MpegPsFile.Read (data).File!;
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.mpg", data);
		var path = (MpegPsFile)MediaFile.Read ("/in.mpg", fs).File!;

		Assert.AreEqual ("Before Ape", span.Id3v2Tag?.Title, "span");
		Assert.AreEqual ("Before Ape", path.Id3v2Tag?.Title, "path");
	}

	/// <summary>
	/// An APEv2 tag cannot start before the stream does, so a header it claims cannot either. Fewer than 32 bytes of
	/// stream sit between the prepended tag and an APE tag whose footer claims a header, and the 8 bytes where that
	/// header would start, inside the prepended tag, are "APETAGEX". The tag is the items and the footer, and the
	/// stream ends where it starts.
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void MpegPs_ClaimedHeaderInsideThePrependedTag_IsNotCounted (bool claimHeader)
	{
		const int floor = 64;
		const int stream = 8;
		var tag = FooterOnly ("Ape", claimHeader);
		var data = Nesting.Concat (new byte[floor], new byte[stream], tag);
		ApeTagFooter.Magic.CopyTo (data.AsSpan (floor + stream - ApeTagFooter.Size));

		var trailer = new MpegPsFile.TrailerLocator (data.Length, floor);
		while (trailer.Next (out var offset, out var count))
			trailer.Supply (count > 0 ? data.AsSpan ((int)offset, count) : []);

		Assert.AreEqual (floor + stream, trailer.StreamEnd);
	}

	/// <summary>
	/// The AAC twin: the ID3v2 tag in front of the frames ends with "APETAGEX" in its padding, where the header of the
	/// APE tag after them would start. That header would start inside the ID3v2 tag, so the APE tag has none and is read.
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Aac_ClaimedHeaderInsideTheId3v2Tag_IsNotCounted (bool claimHeader)
	{
		// "APETAGEX" in the last 8 bytes of the ID3v2 padding, after the zero that ends its frames.
		var id3 = AacTestBuilder.Id3v2Bytes ("Front");
		var magicAt = id3.Length - ApeTagFooter.Magic.Length;
		ApeTagFooter.Magic.CopyTo (id3.AsSpan (magicAt));
		var frames = AacTestBuilder.Adts (1, length: magicAt + ApeTagFooter.Size - id3.Length);
		var data = Nesting.Concat (id3, frames, FooterOnly ("Title", claimHeader));
		Assert.IsTrue (frames.Length is > 7 and < ApeTagFooter.Size, $"fixture: {frames.Length} bytes of frames");

		var file = TagLibSharp2.Aac.AacFile.Read (data);

		Assert.IsTrue (file.IsSuccess, file.Error);
		Assert.AreEqual ("Title", file.File!.ApeTag?.Title);
	}

	/// <summary>
	/// A path or stream read parses the header bytes it keeps (the descriptor and header, the first block, the
	/// packets up to SH) joined to the tag it reads from the end. Those header bytes end with "APETAGEX" 32 bytes
	/// before their end, and the footer claims a header the file does not hold. The read decides on the file's bytes
	/// in front of the items, as the span read does, not on the header bytes in front of them in the joined copy.
	/// The no-edit save of a full path read writes what the span read's save writes (a footer-only tag, as the file
	/// holds no header); a skip read's tag is the full read's without pictures.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (ApeCarrierFixtures.Cases), typeof (ApeCarrierFixtures))]
	public async Task Read_HeaderBytesEndLikeAnApeHeader_ReadsWhatTheSpanReadReads (string ext, bool skip, ApeCarrierFixtures.Entry entry)
	{
		var prefix = ApeCarrierFixtures.HeaderBytesEndingWith (ext, ApeTagFooter.Magic.ToArray (), ApeTagFooter.Size);
		var data = Nesting.Concat (prefix, new byte[4096], FooterOnly ("Title", claimHeader: true, cover: true));

		var span = MediaFile.ReadFromData (data, "x" + ext);
		Assert.IsTrue (span.IsSuccess, span.Error);
		var expected = ApeCarrierFixtures.ApeOf (span.File!)!;
		Assert.IsFalse (HasHeader (expected.Render ().ToArray ()), "fixture: the span read finds no header");
		if (skip)
			expected.Pictures = [];

		var fs = new MockFileSystem ();
		var read = await ApeCarrierFixtures.ReadAsync (entry, data, ext, new MediaReadOptions { SkipPictures = skip }, fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		CollectionAssert.AreEqual (expected.Render ().ToArray (), ApeCarrierFixtures.ApeOf (read.File!)!.Render ().ToArray (), "the tag the read holds");

		if (skip || entry == ApeCarrierFixtures.Entry.Stream)
			return;
		CollectionAssert.AreEqual (ApeCarrierFixtures.SpanSave (span.File!, data), ApeCarrierFixtures.PathSave (read.File!, ext, fs), "a save with no edit");
	}

	/// <summary>
	/// The SV8 size counts the key and the size byte, so the stream-end packet stays after the header fields.
	/// </summary>
	[TestMethod]
	public void MusepackHeader_KeepsTheStreamEndPacket ()
	{
		var prefix = ApeCarrierFixtures.HeaderBytesEndingWith (".mpc", [0xAB], 1);

		var end = prefix.AsSpan ().IndexOf ("SE"u8);
		Assert.IsGreaterThan (4, end, Convert.ToHexString (prefix));
		var read = MusepackFile.Read (prefix);
		Assert.IsTrue (read.IsSuccess, read.Error);
	}

	static bool HasHeader (byte[] tag) => tag.AsSpan (0, 8).SequenceEqual (ApeTagFooter.Magic) && tag.Length > ApeTagFooter.Size * 2;

	/// <summary>A footer-only tag, with bit 31 set in its footer when <paramref name="claimHeader"/>.</summary>
	static byte[] FooterOnly (string title, bool claimHeader, bool cover = false)
	{
		var ape = new ApeTag { Title = title };
		if (cover)
			ape.Pictures = [new ApePicture ("image/jpeg", PictureType.FrontCover, "cover.jpg", new BinaryData (new byte[64]))];
		var tag = ape.RenderWithOptions (includeHeader: false).ToArray ();
		if (claimHeader) {
			var flags = tag.AsSpan (tag.Length - ApeTagFooter.Size + 20);
			BinaryPrimitives.WriteUInt32LittleEndian (flags, BinaryPrimitives.ReadUInt32LittleEndian (flags) | 0x80000000);
		}
		return tag;
	}

	static byte[] Audio (string ext) => ext switch {
		".ape" => TestBuilders.MonkeysAudio.CreateMinimal (),
		".wv" => TestBuilders.WavPack.CreateMinimal (),
		".mpc" => TestBuilders.Musepack.CreateMinimal (),
		_ => AacTestBuilder.Adts (30, length: 90),
	};

	static void AssertSameProperties (IMediaProperties? span, IMediaProperties? path)
	{
		Assert.IsNotNull (span);
		Assert.IsNotNull (path);
		foreach (var property in span.GetType ().GetProperties (BindingFlags.Public | BindingFlags.Instance))
			Assert.AreEqual (property.GetValue (span), property.GetValue (path), property.Name);
	}
}
