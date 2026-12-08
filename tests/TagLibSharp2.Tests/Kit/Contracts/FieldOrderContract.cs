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
/// saved, then given a new artist and genre and saved again, holds its fields in the same order, the edited ones where
/// they were (the rule #252 and #257 set for MP4 and ASF, held for every tag). The order is read from the saved bytes where the format's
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
		CollectionAssert.IsSubsetOf (NoOrder.Keys.ToList (), FormatRegistry.Built
			.Where (fixture => fixture.FileType is not null && fixture.Peek (file => file.Tag is not null))
			.Select (fixture => fixture.Name).ToList ());

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (287, "aac|aac.bare|aif|aif.id3|dff|dff.bare|dsf|dsf.bare|flac|flac.bare|flac.picture|mp3.bare|mp3.v23|mp3.v24|mp3.v24+v1|mpg|mpg.bare|oga|oga.headers|ogg|ogg.empty|ogg.headers|opus|opus.empty|opus.chained|wav|wav.id3v23|wma|wma.bare",
		Expect = "an edit changed the order of the fields", Why = "an edit moves the edited field out of its place: an ID3v2 frame, a Vorbis comment field, or an ASF descriptor appended back")]
	[KnownFailure (298, "opus.chained", Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void EditOfAField_KeepsTheOrderOfTheFields (string fixtureName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var problems = new List<string> ();
		var first = Saved (fixture.Bytes, fixture.Extension, tag => {
			tag.Title = "T";
			tag.Artist = "A";
			tag.Album = "B";
			tag.Comment = "C";
			tag.Genre = "Rock";
			tag.SetCustomField (Edit.CustomField (tag), "m");
		}, problems);
		var before = Order (first, fixture.Extension);
		if (before.Count < 2)
			problems.Add ($"{fixtureName} holds {before.Count} field(s) the order can be read of: [{string.Join (", ", before)}]");
		else if (!before.Any (IsGenre))
			problems.Add ($"{fixtureName} does not order the genre field, so editing it would prove nothing: [{string.Join (", ", before)}]");

		var second = Saved (first, fixture.Extension, tag => {
			tag.Artist = "Changed";
			tag.Genre = "Jazz";
		}, problems);
		var after = Order (second, fixture.Extension);
		if (!before.OrderBy (name => name, StringComparer.Ordinal).SequenceEqual (after.OrderBy (name => name, StringComparer.Ordinal), StringComparer.Ordinal))
			problems.Add ($"an edit dropped or repeated a field: [{string.Join (", ", before)}] -> [{string.Join (", ", after)}]");
		else if (!before.SequenceEqual (after, StringComparer.Ordinal))
			problems.Add ($"an edit changed the order of the fields: [{string.Join (", ", before)}] -> [{string.Join (", ", after)}]");
		ContractRows.AssertNone (problems, fixtureName);
	}

	// The genre field's stored name in each layout Order reads. An edit of Genre that misses every one of these changes
	// a field the order check never sees.
	static bool IsGenre (string name) => name is "TCON" or "GENRE" or "WM/Genre" or "IGNR" or "gnre" or "\u00A9gen";

	static byte[] Saved (byte[] bytes, string extension, Action<Tag> edit, List<string> problems)
	{
		var (result, saved) = new ContractFixture ("order", extension, () => bytes).SaveElsewhere (file => edit (file.Tag!), problems);
		if (!result.IsSuccess)
			problems.Add ("the save failed: " + result.Error);
		return saved ?? bytes;
	}

	/// <summary>The fields of <paramref name="file"/>'s main tag, in file order.</summary>
	internal static List<string> Order (byte[] file, string extension)
	{
		var span = file.AsSpan ();
		if (TagSignatures.Id3v2At (span, minVersion: 3) is { } id3)
			return Id3v2Frames (file, id3);
		if (span.IndexOf ("APETAGEX"u8) >= 0)
			return ApeItems (file);
		if (span.IndexOf ("ilst"u8) is var ilst and >= 4)
			return IlstItems (file, ilst - 4);
		if (span.IndexOf (TagSignatures.AsfExtendedContentDescription) is var asf and >= 0)
			return AsfDescriptors (file, asf);
		if (span.IndexOf (TagSignatures.TagsId) >= 0 && EbmlWalker.TryReadId (file, 0, file.Length, out var rootId, out _) && EbmlWalker.Masters.Contains (rootId))
			return MatroskaTagNames (file);
		var read = MediaFile.ReadFromData (file, "/x" + extension);
		if (!read.IsSuccess || read.File is not IMediaFile reread)
			return [];
		using (reread) {
			var comment = reread.GetType ().GetProperty ("VorbisComment")?.GetValue (reread) as VorbisComment;
			if (comment is not null)
				return [.. comment.Fields.Select (field => field.Name.ToUpperInvariant ())];
			if (reread is WavFile { InfoTag: { } info })
				return [.. info.FieldIds];
			if (reread is AviFile avi)
				return [.. avi.InfoTag.FieldIds];
			return [];
		}
	}

	const uint TagNameId = 0x45A3;

	// ID3v2.3/2.4 (structure 4): 10-byte frame headers, a 32-bit size in v2.3 and a syncsafe one in v2.4, to the padding.
	static List<string> Id3v2Frames (byte[] file, int at)
	{
		if (at < 0 || at + 10 > file.Length)
			return [];
		var version = file[at + 3];
		var tagSize = Syncsafe.Read (file.AsSpan (at + 6, 4));
		var end = tagSize < 0 ? file.Length : (int)Math.Min ((long)at + 10 + tagSize, file.Length);
		var frames = new List<string> ();
		for (var p = at + 10; p + 10 <= end && file[p] != 0;) {
			var size = version == 4
				? (long)Syncsafe.Read (file.AsSpan (p + 4, 4))
				: BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (p + 4));
			if (size < 0 || p + 10 + size > end)
				break;
			frames.Add (Encoding.ASCII.GetString (file, p, 4));
			p += 10 + (int)size;
		}
		return frames;
	}

	// APEv2: the footer's tag size counts the items and the footer; each item is a value size, flags, a key and a NUL.
	static List<string> ApeItems (byte[] file)
	{
		var footer = file.AsSpan ().LastIndexOf ("APETAGEX"u8);
		if (footer < 0 || footer + 32 > file.Length)
			return [];
		var size = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (footer + 12));
		var count = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (footer + 16));
		if (size < 32 || (long)footer + 32 - size < 0)
			return [];
		var keys = new List<string> ();
		for (var p = footer + 32 - (int)size; keys.Count < count && p + 8 < footer;) {
			var valueSize = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (p));
			var key = file.AsSpan (p + 8, footer - (p + 8)).IndexOf ((byte)0);
			if (key < 0)
				break;
			keys.Add (Encoding.ASCII.GetString (file, p + 8, key).ToUpperInvariant ());
			var next = (long)p + 8 + key + 1 + valueSize;
			if (next > footer)
				break;
			p = (int)next;
		}
		return keys;
	}

	// ISO/IEC 14496-12 boxes: the ilst's children, by type.
	static List<string> IlstItems (byte[] file, int ilst)
	{
		if (ilst < 0 || ilst + 8 > file.Length)
			return [];
		var declared = BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (ilst));
		var end = (int)Math.Min ((long)ilst + declared, file.Length);
		var items = new List<string> ();
		for (var p = ilst + 8; p + 8 <= end;) {
			var itemSize = BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (p));
			if (itemSize < 8 || (long)p + itemSize > end)
				break;
			items.Add (Encoding.Latin1.GetString (file, p + 4, 4));
			p += (int)itemSize;
		}
		return items;
	}

	// ASF Extended Content Description (ASF 3.11): a count, then each descriptor's name length, UTF-16 name, value type,
	// value length and value.
	static List<string> AsfDescriptors (byte[] file, int at)
	{
		if (at < 0 || at + 26 > file.Length)
			return [];
		var declared = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 16));
		var end = at + (int)Math.Min (declared, (ulong)(file.Length - at));
		var count = BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (at + 24));
		var names = new List<string> ();
		for (int p = at + 26, i = 0; i < count && p + 2 <= end; i++) {
			var nameLength = BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (p));
			if (p + 2 + nameLength + 4 > end)
				break;
			names.Add (Encoding.Unicode.GetString (file, p + 2, nameLength).TrimEnd ('\0'));
			p += 2 + nameLength + 2;
			var valueLength = BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (p));
			if (p + 2 + valueLength > end)
				break;
			p += 2 + valueLength;
		}
		return names;
	}

	// Matroska TagName elements (RFC 9559 5.1.8.1.2.1) in file order, walked through EBML masters.
	static List<string> MatroskaTagNames (byte[] file)
	{
		var names = new List<string> ();
		void Walk (int from, int end, int depth) =>
			EbmlWalker.WalkLevel (file, from, end, depth, (id, size, unknown, dataAt, elementEnd, canDescend) => {
				if (id == TagNameId && !unknown && EbmlWalker.Fits (dataAt, size, end))
					names.Add (Encoding.UTF8.GetString (file, dataAt, (int)size));
				else if (canDescend)
					Walk (dataAt, elementEnd, depth + 1);
			});

		Walk (0, file.Length, 0);
		return names;
	}
}
