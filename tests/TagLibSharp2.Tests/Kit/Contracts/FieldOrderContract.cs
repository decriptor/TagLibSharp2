// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// An edit keeps the order of a tag's fields: a file given a title, artist, album, comment, genre and a custom field and
/// saved, then given a new artist and saved again, holds its fields in the same order, the edited one where it was (the
/// rule #252 and #257 set for MP4 and ASF, held for every tag). The order is read from the saved bytes where the format's
/// layout is simple to walk (ID3v2 frames, APEv2 items, MP4 ilst items, ASF descriptors, Matroska tag names), and from
/// the library's own ordered lists where it is not (Vorbis comment fields, RIFF INFO fields).
/// </summary>
[TestClass]
[TestCategory ("Contract")]
public sealed class FieldOrderContract
{
	public static IEnumerable<object[]> Rows () =>
		from fixture in FormatRegistry.Built
		where fixture.FileType is not null && fixture.Peek (file => file.Tag is not null) && !NoOrder.ContainsKey (fixture.Name)
		select new object[] { fixture.Name };

	/// <summary>The fixtures whose tag has no field order to keep, each with why.</summary>
	internal static readonly Dictionary<string, string> NoOrder = new (StringComparer.Ordinal) {
		["mp3.v1"] = "an ID3v1 tag is a fixed layout of fields (ID3v1.1)",
		["aa"] = "an Audible tag is a dictionary the file lays out itself",
		["aa.bare"] = "an Audible tag is a dictionary the file lays out itself",
		["gif"] = "a GIF holds one comment extension, the only member it maps",
		["jpg"] = "a JPEG holds a comment segment and the Exif ImageDescription, each one field",
		["png"] = "the members a PNG maps are tEXt chunks the save writes in a fixed order of keywords",
	};

	[TestMethod]
	public void NoOrder_NamesFixturesWithATag () =>
		CollectionAssert.IsSubsetOf (NoOrder.Keys.ToList (), FormatRegistry.Built.Select (fixture => fixture.Name).ToList ());

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (287, "aac|aac.bare|aif|aif.id3|dff|dff.bare|dsf|dsf.bare|flac|flac.bare|flac.picture|mp3.bare|mp3.v23|mp3.v24|mp3.v24+v1|mpg|mpg.bare|oga|ogg|ogg.empty|opus|opus.empty|wav|wav.id3v23",
		Expect = "an edit of the artist changed the order of the fields", Why = "an edit moves the edited field out of its place among the ID3v2 frames or Vorbis comment fields")]
	[KnownFailure (298, "opus.chained", Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void EditOfAField_KeepsTheOrderOfTheFields (string fixtureName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var first = Saved (fixture.Bytes, fixture.Extension, tag => {
			tag.Title = "T";
			tag.Artist = "A";
			tag.Album = "B";
			tag.Comment = "C";
			tag.Genre = "Rock";
			tag.SetCustomField ("MYFIELD", "m");
		});
		var before = Order (first, fixture.Extension);
		Assert.IsGreaterThanOrEqualTo (2, before.Count, $"{fixtureName} holds {before.Count} field(s) the order can be read of: [{string.Join (", ", before)}]");

		var second = Saved (first, fixture.Extension, tag => tag.Artist = "Changed");
		var after = Order (second, fixture.Extension);

		Assert.AreEqual (string.Join (", ", before), string.Join (", ", after), "an edit of the artist changed the order of the fields");
	}

	static byte[] Saved (byte[] bytes, string extension, Action<Tag> edit)
	{
		var (result, saved) = new ContractFixture ("order", extension, () => bytes).SaveElsewhere (file => edit (file.Tag!));
		Assert.IsTrue (result.IsSuccess, "the save failed: " + result.Error);
		return saved!;
	}

	/// <summary>The fields of <paramref name="file"/>'s main tag, in file order.</summary>
	internal static List<string> Order (byte[] file, string extension)
	{
		var span = file.AsSpan ();
		if (Id3v2At (span) is { } id3 && id3 >= 0)
			return Id3v2Frames (file, id3);
		if (span.IndexOf ("APETAGEX"u8) >= 0)
			return ApeItems (file);
		if (span.IndexOf ("ilst"u8) is var ilst and >= 4)
			return IlstItems (file, ilst - 4);
		if (span.IndexOf (AsfExtendedContentDescription) is var asf and >= 0)
			return AsfDescriptors (file, asf);
		if (span.IndexOf (TagNameId) >= 0 && span.IndexOf (TagsId) >= 0)
			return MatroskaTagNames (file);
		using var reread = (IMediaFile)MediaFile.ReadFromData (file, "/x" + extension).File!;
		var comment = reread.GetType ().GetProperty ("VorbisComment")?.GetValue (reread) as VorbisComment;
		if (comment is not null)
			return [.. comment.Fields.Select (field => field.Name.ToUpperInvariant ())];
		if (reread is WavFile { InfoTag: { } info })
			return [.. info.FieldIds];
		if (reread is AviFile avi)
			return [.. avi.InfoTag.FieldIds];
		return [];
	}

	static readonly byte[] AsfExtendedContentDescription = new Guid ("D2D0A440-E307-11D2-97F0-00A0C95EA850").ToByteArray ();
	static readonly byte[] TagsId = [0x12, 0x54, 0xC3, 0x67];
	static readonly byte[] TagNameId = [0x45, 0xA3];

	static int? Id3v2At (ReadOnlySpan<byte> span)
	{
		for (var at = span.IndexOf ("ID3"u8); at >= 0 && at + 10 <= span.Length;) {
			if (span[at + 3] is 3 or 4 && span[at + 4] == 0)
				return at;
			var next = span[(at + 1)..].IndexOf ("ID3"u8);
			at = next < 0 ? -1 : at + 1 + next;
		}
		return null;
	}

	// ID3v2.3/2.4 (structure 4): 10-byte frame headers, a 32-bit size in v2.3 and a syncsafe one in v2.4, to the padding.
	static List<string> Id3v2Frames (byte[] file, int at)
	{
		var version = file[at + 3];
		var end = at + 10 + Syncsafe.Read (file.AsSpan (at + 6, 4));
		var frames = new List<string> ();
		for (var p = at + 10; p + 10 <= Math.Min (end, file.Length) && file[p] != 0;) {
			var size = version == 4 ? Syncsafe.Read (file.AsSpan (p + 4, 4)) : (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (p + 4));
			frames.Add (Encoding.ASCII.GetString (file, p, 4));
			p += 10 + size;
		}
		return frames;
	}

	// APEv2: the footer's tag size counts the items and the footer; each item is a value size, flags, a key and a NUL.
	static List<string> ApeItems (byte[] file)
	{
		var footer = file.AsSpan ().LastIndexOf ("APETAGEX"u8);
		var size = (int)BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (footer + 12));
		var count = (int)BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (footer + 16));
		var keys = new List<string> ();
		for (var p = footer + 32 - size; keys.Count < count && p + 8 < footer;) {
			var valueSize = (int)BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (p));
			var key = file.AsSpan (p + 8).IndexOf ((byte)0);
			keys.Add (Encoding.ASCII.GetString (file, p + 8, key).ToUpperInvariant ());
			p += 8 + key + 1 + valueSize;
		}
		return keys;
	}

	// ISO/IEC 14496-12 boxes: the ilst's children, by type.
	static List<string> IlstItems (byte[] file, int ilst)
	{
		var end = ilst + (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (ilst));
		var items = new List<string> ();
		for (var p = ilst + 8; p + 8 <= end;) {
			items.Add (Encoding.Latin1.GetString (file, p + 4, 4));
			p += Math.Max (8, (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (p)));
		}
		return items;
	}

	// ASF Extended Content Description (ASF 3.11): a count, then each descriptor's name length, UTF-16 name, value type,
	// value length and value.
	static List<string> AsfDescriptors (byte[] file, int at)
	{
		var count = BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (at + 24));
		var names = new List<string> ();
		for (int p = at + 26, i = 0; i < count; i++) {
			var nameLength = BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (p));
			names.Add (Encoding.Unicode.GetString (file, p + 2, nameLength).TrimEnd ('\0'));
			p += 2 + nameLength + 2;
			p += 2 + BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (p));
		}
		return names;
	}

	// Matroska TagName elements (RFC 9559 5.1.8.1.2.1) in file order: the ID, a one-octet size, then UTF-8 text.
	static List<string> MatroskaTagNames (byte[] file)
	{
		var names = new List<string> ();
		var span = file.AsSpan ();
		for (var at = span.IndexOf (TagNameId); at >= 0 && at + 3 <= file.Length;) {
			if ((file[at + 2] & 0x80) != 0 && at + 3 + (file[at + 2] & 0x7F) <= file.Length)
				names.Add (Encoding.UTF8.GetString (file, at + 3, file[at + 2] & 0x7F));
			var next = span[(at + 1)..].IndexOf (TagNameId);
			at = next < 0 ? -1 : at + 1 + next;
		}
		return names;
	}
}
