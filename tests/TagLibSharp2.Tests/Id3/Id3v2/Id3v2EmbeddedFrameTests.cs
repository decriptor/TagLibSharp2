// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.IO.Compression;

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// The frames embedded in CHAP and CTOC (ID3v2 Chapter Frame Addendum §3.1, §3.2: "zero or more frames, using the
/// same frame header format as the tag") are written and read with their tag's frame header: a big-endian size in
/// ID3v2.3 (https://id3.org/id3v2.3.0 §3.3) and a syncsafe one in ID3v2.4 (https://id3.org/id3v2.4.0-structure §4),
/// and each version's frame flags (issue #261).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2EmbeddedFrameTests
{
	public enum Holder
	{
		Chapter,
		TableOfContents,
	}

	static void Add (Id3v2Tag tag, Holder holder, string title)
	{
		if (holder == Holder.Chapter) {
			tag.AddChapter (new ChapterFrame ("ch1", 0, 1000) { Title = title });
			return;
		}
		var toc = new TableOfContentsFrame ("toc") { Title = title, IsTopLevel = true };
		toc.AddChildElement ("ch1");
		tag.AddTableOfContents (toc);
	}

	static string? Title (Id3v2Tag tag, Holder holder) =>
		holder == Holder.Chapter ? tag.GetChapter ("ch1")?.Title : tag.GetTableOfContents ()?.Title;

	static readonly Id3v2Version[] Versions = [Id3v2Version.V23, Id3v2Version.V24];

	// TIT2 body sizes on each side of the largest size one and two syncsafe bytes hold.
	static readonly int[] BodySizes = [127, 128, 16383, 16384];

	static readonly bool[] ViaFile = [false, true];

	public static IEnumerable<object[]> SizeMatrix =>
		from holder in Enum.GetValues<Holder> ()
		from version in Versions
		from bodySize in BodySizes
		from viaFile in ViaFile
		select new object[] { holder, version, bodySize, viaFile };

	[TestMethod]
	[DynamicData (nameof (SizeMatrix))]
	public void Save_EmbeddedTitle_WritesTheTagVersionsSizeAndReadsBack (Holder holder, Id3v2Version version, int bodySize, bool viaFile)
	{
		// An ASCII title: the TIT2 body is the encoding byte and one byte a character in either version.
		var title = new string ('t', bodySize - 1);
		var tag = new Id3v2Tag (version);
		Add (tag, holder, title);

		byte[] written;
		Id3v2Tag reread;
		if (viaFile) {
			byte[] mp3 = [.. TestBuilders.Id3v2.CreateHeader ((byte)version, 16), .. new byte[16], .. new byte[256]];
			var file = Mp3File.Read (mp3).File!;
			Add (file.Id3v2Tag!, holder, title);
			written = file.Render (mp3).ToArray ();
			reread = Mp3File.Read (written).File!.Id3v2Tag!;
		} else {
			written = tag.Render ().ToArray ();
			reread = Id3v2Tag.Read (written).Tag!;
		}

		var at = written.AsSpan ().IndexOf ("TIT2"u8);
		var size = written.AsSpan (at + 4, 4).ToArray ();
		byte[] expected = version == Id3v2Version.V24
			? [(byte)((bodySize >> 21) & 0x7F), (byte)((bodySize >> 14) & 0x7F), (byte)((bodySize >> 7) & 0x7F), (byte)(bodySize & 0x7F)]
			: [(byte)(bodySize >> 24), (byte)(bodySize >> 16), (byte)(bodySize >> 8), (byte)bodySize];
		CollectionAssert.AreEqual (expected, size, "embedded TIT2 size");
		Assert.AreEqual (title, Title (reread, holder));
	}

	/// <summary>A tag holding one CHAP or CTOC whose sub-frames are <paramref name="subFrames"/>.</summary>
	static byte[] TagWith (Holder holder, byte version, byte[] subFrames)
	{
		byte[] fixedPart = holder == Holder.Chapter
			? [.. "ch1"u8, 0, 0, 0, 0, 0, 0, 0, 0x03, 0xE8, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]
			: [.. "toc"u8, 0, 0x03, 1, .. "ch1"u8, 0];
		var frame = TestBuilders.Id3v2.CreateFrame (holder == Holder.Chapter ? "CHAP" : "CTOC", [.. fixedPart, .. subFrames], version);
		return [.. TestBuilders.Id3v2.CreateHeader (version, (uint)frame.Length), .. frame];
	}

	static byte[] SubFrameHeader (string id, int size, byte version, byte format) =>
		[.. System.Text.Encoding.ASCII.GetBytes (id),
		.. version == 4
			? new[] { (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F) }
			: new[] { (byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size },
		0, format];

	static readonly byte[] TitleBody = [0, .. "Intro"u8];

	static byte[] Deflate (byte[] data)
	{
		using var output = new MemoryStream ();
		using (var zlib = new ZLibStream (output, CompressionLevel.Optimal))
			zlib.Write (data);
		return output.ToArray ();
	}

	/// <summary>
	/// An embedded TIT2 with each version's format flags: v2.3 grouping (0x20) and compression (0x80, a 4-byte
	/// decompressed size first), v2.4 grouping (0x40), data length indicator (0x01), unsynchronisation with it
	/// (0x03) and compression with it (0x09). The same rules as a top-level frame.
	/// </summary>
	public static IEnumerable<object[]> FlagRows ()
	{
		var deflated = Deflate (TitleBody);
		var rows = new (string Name, byte Version, byte Format, byte[] Body)[] {
			("v2.3 grouping", 3, 0x20, [0x07, .. TitleBody]),
			("v2.3 compression", 3, 0x80, [0, 0, 0, (byte)TitleBody.Length, .. deflated]),
			("v2.4 grouping", 4, 0x40, [0x07, .. TitleBody]),
			("v2.4 data length", 4, 0x01, [0, 0, 0, (byte)TitleBody.Length, .. TitleBody]),
			("v2.4 unsync", 4, 0x03, [0, 0, 0, (byte)TitleBody.Length, .. TitleBody]),
			("v2.4 compression", 4, 0x09, [0, 0, 0, (byte)TitleBody.Length, .. deflated]),
		};
		foreach (var holder in Enum.GetValues<Holder> ()) {
			foreach (var row in rows)
				yield return [holder, row.Name, row.Version, row.Format, row.Body];
		}
	}

	[TestMethod]
	[DynamicData (nameof (FlagRows))]
	public void Read_EmbeddedTitleWithFrameFlags_ReadsTheTitle (Holder holder, string name, byte version, byte format, byte[] body)
	{
		var data = TagWith (holder, version, [.. SubFrameHeader ("TIT2", body.Length, version, format), .. body]);

		var tag = Id3v2Tag.Read (data).Tag!;

		Assert.AreEqual ("Intro", Title (tag, holder), name);
	}

	// A v2.3 tag this library wrote before #261 gave a TIT2 of 128 bytes or more a syncsafe size. The frame walk reads
	// a v2.3 size that does not fit, but whose bytes could be syncsafe, as syncsafe (iTunes writes them), so it reads.
	[TestMethod]
	[DataRow (Holder.Chapter)]
	[DataRow (Holder.TableOfContents)]
	public void Read_V23EmbeddedTitleWithSyncsafeSize_ReadsTheTitle (Holder holder)
	{
		var title = new string ('t', 199);
		byte[] body = [0, .. System.Text.Encoding.ASCII.GetBytes (title)];
		var data = TagWith (holder, 3, [.. SubFrameHeader ("TIT2", body.Length, 4, 0), .. body]);

		Assert.AreEqual (title, Title (Id3v2Tag.Read (data).Tag!, holder));
	}

	// A sub-frame before the title, of another ID, is stepped over by its size in the tag's version.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.Chapter, (byte)4)]
	[DataRow (Holder.TableOfContents, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void Read_EmbeddedTitleAfterLargeSubFrame_ReadsTheTitle (Holder holder, byte version)
	{
		var other = new byte[300];
		var data = TagWith (holder, version, [
			.. SubFrameHeader ("TIT3", other.Length, version, 0), .. other,
			.. SubFrameHeader ("TIT2", TitleBody.Length, version, 0), .. TitleBody]);

		Assert.AreEqual ("Intro", Title (Id3v2Tag.Read (data).Tag!, holder));
	}

	// Only a TIT2 is the title: another text frame after it is not read as one.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.Chapter, (byte)4)]
	[DataRow (Holder.TableOfContents, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void Read_EmbeddedTitleBeforeAnotherTextFrame_ReadsTheTitle (Holder holder, byte version)
	{
		byte[] subtitle = [0, .. "Sub"u8];
		var data = TagWith (holder, version, [
			.. SubFrameHeader ("TIT2", TitleBody.Length, version, 0), .. TitleBody,
			.. SubFrameHeader ("TIT3", subtitle.Length, version, 0), .. subtitle]);

		Assert.AreEqual ("Intro", Title (Id3v2Tag.Read (data).Tag!, holder));
	}

	// Two TIT2 sub-frames, which the addendum does not forbid: the last one that reads is the title, as before #261.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void Read_TwoEmbeddedTitles_ReadsTheLast (Holder holder, byte version)
	{
		byte[] second = [0, .. "Outro"u8];
		var data = TagWith (holder, version, [
			.. SubFrameHeader ("TIT2", TitleBody.Length, version, 0), .. TitleBody,
			.. SubFrameHeader ("TIT2", second.Length, version, 0), .. second]);

		Assert.AreEqual ("Outro", Title (Id3v2Tag.Read (data).Tag!, holder));
	}

	// The embedded walk takes sizes and flags from the file: no cut or changed byte makes a read or a save throw.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.Chapter, (byte)4)]
	[DataRow (Holder.TableOfContents, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void ReadAndRender_DamagedEmbeddedFrames_DoNotThrow (Holder holder, byte version)
	{
		var data = TagWith (holder, version, [
			.. SubFrameHeader ("TIT3", 3, version, 0), 0, (byte)'a', (byte)'b',
			.. SubFrameHeader ("TIT2", 5, version, version == 4 ? (byte)0x01 : (byte)0x20), 0, 0, 0, 1, 0]);

		static void ReadAndRender (byte[] bytes)
		{
			if (Id3v2Tag.Read (bytes).Tag is { } tag)
				tag.Render ();
		}

		Assert.IsGreaterThan (0, Hostile.EveryTruncation (data, ReadAndRender));
		Assert.IsGreaterThan (0, Hostile.ByteFlips (data, ReadAndRender));
	}
}
