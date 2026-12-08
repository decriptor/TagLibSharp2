// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// A run of ID3v2 tags back to back at the start of a file (#195), as more than one tagger leaves it: each tagger writes
/// its own tag in front of the one it found. The tags are read as one, merged: every frame of the first (outer) tag, and
/// each frame of a later tag whose identity no earlier tag holds (<see cref="StackMerge"/>), so a field both hold reads
/// the first tag's value, as ffprobe and TagLib# read it, and every value of the stack is visible. ID3v2.3 §3.0 has a
/// later tag update an earlier one, and ID3v2.4 §5 has it replace it unless it is an update; readers disagree on the
/// order (MediaInfo lets the later one win, exiftool, mutagen and eyeD3 read the outer tag alone), so the carriers write
/// one merged tag in place of the whole stack on a save that changes the tag, and the stack as it is on a save that does
/// not, after which every reader shows the same values. One inflation budget serves the whole read (#275).
/// </summary>
public sealed partial class Id3v2Tag
{
	/// <summary>
	/// The size of the complete ID3v2 tag at <paramref name="at"/> in <paramref name="data"/>, footer included when it
	/// is there, or null when no valid header starts there or the tag runs past the data: the end of a stack.
	/// </summary>
	internal static int? StackedTagSize (ReadOnlySpan<byte> data, long at)
	{
		if (at < 0 || at > data.Length - Id3v2Header.HeaderSize)
			return null;
		var rest = data.Slice ((int)at);
		var header = Id3v2Header.Read (rest);
		if (!header.IsSuccess)
			return null;
		var size = header.Header.TotalSizeIn (rest);
		return size <= (uint)rest.Length ? (int)size : null;
	}

	/// <summary>
	/// The end of the stack of complete ID3v2 tags that follows a first tag ending at <paramref name="firstEnd"/>:
	/// <paramref name="firstEnd"/> itself when no tag follows it. Each step reads one header, and a tag is at least its
	/// 10-byte header, so the walk is linear in the bytes.
	/// </summary>
	internal static long StackEnd (ReadOnlySpan<byte> data, long firstEnd)
	{
		var end = firstEnd;
		while (StackedTagSize (data, end) is int size)
			end += size;
		return end;
	}

	/// <summary>
	/// <see cref="StackEnd(ReadOnlySpan{byte}, long)"/> on a seekable stream of <paramref name="length"/> bytes: only
	/// each header, the footer identifier of a v2.4 tag that flags one, and the 3 bytes after the last tag, are read. The
	/// stream position moves.
	/// </summary>
	internal static long StackEnd (Stream stream, long firstEnd, long length)
	{
		var end = firstEnd;
		var headerBytes = new byte[Id3v2Header.HeaderSize];
		while (end <= length - Id3v2Header.HeaderSize) {
			// The magic first, so a file with one tag reads 3 bytes past it, not a whole header.
			stream.Position = end;
			if (StreamBytes.Read (stream, headerBytes, 0, 3) != 3 || headerBytes[0] != 'I' || headerBytes[1] != 'D' || headerBytes[2] != '3')
				break;
			if (StreamBytes.Read (stream, headerBytes, 3, headerBytes.Length - 3) != headerBytes.Length - 3)
				break;
			var header = Id3v2Header.Read (headerBytes);
			if (!header.IsSuccess)
				break;
			var size = header.Header.TotalSizeIn (stream, end, length);
			if (size > length - end)
				break;
			end += size;
		}

		return end;
	}

	/// <summary>
	/// Reads the tag that starts <paramref name="data"/> and every complete tag stacked after it, merged
	/// (<see cref="StackMerge"/>), inflating within <paramref name="budget"/>, the read's one budget.
	/// <see cref="TagReadResult{T}.BytesConsumed"/> covers the whole stack, and <paramref name="tags"/> is how many tags it
	/// holds. A stacked tag that does not parse ends the stack before it, and its bytes stay the audio's, as without a
	/// stack. A stacked tag with no frame (its body empty, or padding from its first byte) adds nothing and is not parsed.
	/// </summary>
	internal static TagReadResult<Id3v2Tag> ReadStack (ReadOnlySpan<byte> data, InflateBudget budget, out int tags)
	{
		var first = Read (data, budget);
		tags = first.IsSuccess && first.Tag is not null ? 1 : 0;
		if (tags == 0 || !first.HasDuplicateTag)
			return first;

		StackMerge? merge = null;
		Id3v2Tag? scratch = null;
		var consumed = (long)first.BytesConsumed;
		while (StackedTagSize (data, consumed) is int size) {
			var stored = data.Slice ((int)consumed, size);
			if (!HoldsNoFrame (stored)) {
				scratch ??= new Id3v2Tag (Id3v2Version.V24);
				var inner = Read (stored, budget, scratch);
				if (!inner.IsSuccess || inner.Tag is null)
					break;
				merge ??= new StackMerge (first.Tag!, budget);
				merge.Add (inner.Tag);
			}

			consumed += size;
			tags++;
		}

		return tags == 1 ? first : TagReadResult<Id3v2Tag>.Success (first.Tag!, (int)consumed);
	}

	/// <summary>
	/// The merged tag of a stack rendered as read, which a save compares its tag with to keep the stack when nothing
	/// changed; null when its size bound passes what an ID3v2 size holds, so a read never renders a tag a save would
	/// refuse (#275), and a save then writes or refuses the merged tag as any save of a tag that large does.
	/// </summary>
	internal BinaryData? RenderAsRead () => SizeBound () <= Id3v2TagTooLargeException.Limit ? TryRender () : null;

	/// <summary>
	/// The bytes the tag that starts <paramref name="data"/> and every complete tag stacked after it take, from their
	/// headers alone: what <see cref="ReadStack"/> reports as consumed for tags that lie whole in the data, found before any
	/// frame is parsed or inflated. 0 when no tag header starts the data.
	/// </summary>
	internal static int HeadSize (ReadOnlySpan<byte> data)
	{
		var header = Id3v2Header.Read (data);
		if (!header.IsSuccess)
			return 0;
		var first = Math.Min ((long)header.Header.TotalSizeIn (data), data.Length);
		return (int)StackEnd (data, Math.Max (first, Math.Min (Id3v2Header.HeaderSize, data.Length)));
	}

	/// <summary>
	/// Whether another tag header starts where the tag that starts <paramref name="data"/> ends: a stack, found from the
	/// headers alone, before any frame is parsed or inflated.
	/// </summary>
	internal static bool StartsAStack (ReadOnlySpan<byte> data)
	{
		var header = Id3v2Header.Read (data);
		if (!header.IsSuccess)
			return false;
		var end = header.Header.TotalSizeIn (data);
		return end <= (uint)data.Length - 3 && data[(int)end] == 'I' && data[(int)end + 1] == 'D' && data[(int)end + 2] == '3';
	}

	/// <summary>
	/// A tag that holds no frame, found from its first bytes: an empty body, or a body whose first byte is 0, which no
	/// frame ID starts with, so it is padding (id3v2.4.0-structure §3.3). An extended header or whole-tag
	/// unsynchronisation needs the full read.
	/// </summary>
	static bool HoldsNoFrame (ReadOnlySpan<byte> tag)
	{
		var header = Id3v2Header.Read (tag);
		if (!header.IsSuccess)
			return false;
		var parsed = header.Header;
		if (parsed.TagSize == 0)
			return true;
		return !parsed.HasExtendedHeader && !parsed.IsUnsynchronized && tag.Length > Id3v2Header.HeaderSize && tag[Id3v2Header.HeaderSize] == 0;
	}

	/// <summary>
	/// Copies each tag of the stack from the stream position to <paramref name="stackEnd"/> without its pictures, back to
	/// back (<see cref="CopyWithoutPictures"/>): a stack <see cref="ReadStack"/> reads as a full read reads the original,
	/// its pictures left out. <c>Consumed</c> is the bytes of the original stack it covers. The stream position moves.
	/// </summary>
	internal static StrippedId3v2Tag CopyStackWithoutPictures (Stream stream, long stackEnd)
	{
		var start = stream.Position;
		var end = Math.Min (stackEnd, stream.Length);
		using var copies = new MemoryStream ();
		var at = start;
		var dropped = false;
		while (at < end) {
			if (at > start && end - at < Id3v2Header.HeaderSize)
				break;
			stream.Position = at;
			var headerBytes = StreamBytes.ReadAtMost (stream, (int)Math.Min (Id3v2Header.HeaderSize, end - at));
			var headerResult = Id3v2Header.Read (headerBytes);
			if (at > start && !headerResult.IsSuccess)
				break;

			uint expectedSize = 0;
			if (headerResult.IsSuccess) {
				var header = headerResult.Header;
				expectedSize = header.TotalSizeIn (stream, at, end);
				// A stacked inner tag must lie complete within the stream; a truncated one ends the stack before it,
				// matching ReadStack / StackedTagSize.
				if (at > start && (long)expectedSize > end - at)
					break;
			}

			stream.Position = at;
			var copy = CopyWithoutPictures (stream, end);
			if (copy.Consumed <= 0)
				break;
			copies.Write (copy.Bytes, 0, copy.Bytes.Length);
			dropped |= copy.DroppedPictures;
			at += copy.Consumed;

			// If this tag was truncated before its declared end, no valid tag can follow it.
			if (!headerResult.IsSuccess || (ulong)copy.Consumed < expectedSize)
				break;
		}

		return new StrippedId3v2Tag (copies.ToArray (), (int)Math.Min (at - start, int.MaxValue), dropped);
	}

	/// <summary>
	/// <see cref="ReadStack(ReadOnlySpan{byte}, InflateBudget, out int)"/> without pictures, on a seekable stream
	/// positioned at the first tag, for a read that skips them: the stack up to <paramref name="limit"/> is copied without
	/// its pictures (<see cref="CopyStackWithoutPictures"/>) and read under one budget. The stream position moves.
	/// </summary>
	internal static TagReadResult<Id3v2Tag> ReadStackWithoutPictures (Stream stream, long limit, out int tags, out bool droppedPictures)
	{
		var start = stream.Position;
		var headerBytes = StreamBytes.ReadAtMost (stream, Id3v2Header.HeaderSize);
		stream.Position = start;
		if (!Id3v2Header.Read (headerBytes).IsSuccess) {
			tags = 0;
			droppedPictures = false;
			return Read (headerBytes);
		}

		var stripped = CopyStackWithoutPictures (stream, limit);
		droppedPictures = stripped.DroppedPictures;
		var parsed = ReadStack (stripped.Bytes, new InflateBudget (), out tags);
		if (!parsed.IsSuccess || parsed.Tag is null)
			return parsed;
		parsed.Tag.ClearPlaced (parsed.Tag._pictures);
		return TagReadResult<Id3v2Tag>.Success (parsed.Tag, stripped.Consumed);
	}

	/// <summary>
	/// Merges the tags of a stack into the first, in order. Each later tag is first written as the first tag's version
	/// (<see cref="ConvertToVersion"/>). Then a frame of it is added when no frame of the tags before it has its identity, the key
	/// the ID3v2.4 frames specification (id3v2.4.0-frames, §4) makes unique in a tag: the frame ID for the frames a tag may
	/// hold once (text, URL, involved people, and most frames this library does not read), the description for TXXX, WXXX
	/// and GEOB, language and description for COMM, USLT and SYLT, the owner for UFID, AENC and ENCR, owner and data for
	/// PRIV, owner and symbol for GRID, the e-mail for POPM, the URL for WCOM and WOAR, the element ID for CHAP and CTOC,
	/// the identification for RVA2 and EQU2, the language for USER, and the whole frame for LINK, SIGN, COMR and a frame
	/// of an ID the specifications do not define. A picture (APIC) is unique by its description, and the 32x32 icon and
	/// the other file icon (types 1 and 2) once each. The ID3v2.3 date frames (TYER, TDAT, TIME, TRDA) are one field with
	/// the ID3v2.4 TDRC, and TORY with TDOR, so a tag with a date of either form keeps it whole. Frames of one tag are
	/// checked against the tags before it only, so a frame that tag repeats (two RVA2s, TYER with TDAT and TIME) stays.
	/// The keys are kept in a comparison-based set, so a merge takes O(n log n) in the frames (#248).
	/// </summary>
	sealed class StackMerge
	{
		readonly Id3v2Tag _tag;
		readonly InflateBudget _budget;
		readonly SortedSet<string> _keys = new (StringComparer.Ordinal);
		readonly List<string> _added = [];

		public StackMerge (Id3v2Tag first, InflateBudget budget)
		{
			_tag = first;
			_budget = budget;
			Note (first);
		}

		public void Add (Id3v2Tag inner)
		{
			ConvertToVersion (inner, _tag.WrittenVersion, _budget);
			Take (inner._frames, _tag._frames, f => Single (f.Id));
			Take (inner._pictures, _tag._pictures, PictureKeys);
			Take (inner._comments, _tag._comments, f => ["COMM:" + f.Language + "\0" + f.Description]);
			Take (inner._userTextFrames, _tag._userTextFrames, UserTextKeys);
			Take (inner._lyricsFrames, _tag._lyricsFrames, f => ["USLT:" + f.Language + "\0" + f.Description]);
			Take (inner._uniqueFileIdFrames, _tag._uniqueFileIdFrames, f => ["UFID:" + f.Owner]);
			Take (inner._involvedPeopleFrames, _tag._involvedPeopleFrames, f => Single (f.Id));
			Take (inner._popularimeterFrames, _tag._popularimeterFrames, f => ["POPM:" + f.Email]);
			Take (inner._urlFrames, _tag._urlFrames, UrlKeys);
			Take (inner._userUrlFrames, _tag._userUrlFrames, f => ["WXXX:" + f.Description]);
			Take (inner._syncLyricsFrames, _tag._syncLyricsFrames, f => ["SYLT:" + f.Language + "\0" + f.Description]);
			Take (inner._generalObjectFrames, _tag._generalObjectFrames, f => ["GEOB:" + f.Description]);
			Take (inner._privateFrames, _tag._privateFrames, PrivateKeys);
			Take (inner._chapterFrames, _tag._chapterFrames, f => ["CHAP:" + f.ElementId]);
			Take (inner._tableOfContentsFrames, _tag._tableOfContentsFrames, f => ["CTOC:" + f.ElementId]);
			Take (inner._unreadFrames, _tag._unreadFrames, UnreadKeys);

			// This tag's keys hold for the tags after it.
			foreach (var key in _added)
				_keys.Add (key);
			_added.Clear ();
			_tag._performersRoleCacheValid = false;
		}

		void Note (Id3v2Tag tag)
		{
			Remember (tag._frames, f => Single (f.Id));
			Remember (tag._pictures, PictureKeys);
			Remember (tag._comments, f => ["COMM:" + f.Language + "\0" + f.Description]);
			Remember (tag._userTextFrames, UserTextKeys);
			Remember (tag._lyricsFrames, f => ["USLT:" + f.Language + "\0" + f.Description]);
			Remember (tag._uniqueFileIdFrames, f => ["UFID:" + f.Owner]);
			Remember (tag._involvedPeopleFrames, f => Single (f.Id));
			Remember (tag._popularimeterFrames, f => ["POPM:" + f.Email]);
			Remember (tag._urlFrames, UrlKeys);
			Remember (tag._userUrlFrames, f => ["WXXX:" + f.Description]);
			Remember (tag._syncLyricsFrames, f => ["SYLT:" + f.Language + "\0" + f.Description]);
			Remember (tag._generalObjectFrames, f => ["GEOB:" + f.Description]);
			Remember (tag._privateFrames, PrivateKeys);
			Remember (tag._chapterFrames, f => ["CHAP:" + f.ElementId]);
			Remember (tag._tableOfContentsFrames, f => ["CTOC:" + f.ElementId]);
			Remember (tag._unreadFrames, UnreadKeys);
		}

		void Remember<T> (List<T> frames, Func<T, string[]> keys)
		{
			foreach (var frame in frames)
				foreach (var key in keys (frame))
					_keys.Add (key);
		}

		// A frame is taken when none of its keys is held by the tags before this one; its keys then hold for the tags after.
		void Take<T> (List<T> from, List<T> into, Func<T, string[]> keys) where T : class
		{
			foreach (var frame in from) {
				var frameKeys = keys (frame);
				var held = false;
				foreach (var key in frameKeys)
					held |= _keys.Contains (key);
				if (held)
					continue;
				_tag.AddPlaced (into, frame);
				_added.AddRange (frameKeys);
			}

			from.Clear ();
		}

		// The frames a tag holds once are keyed by ID; the v2.3 date and sort frames by their v2.4 counterparts.
		static string[] Single (string id) => [
			"ID:" + id switch {
				"TYER" or "TDAT" or "TIME" or "TRDA" => "TDRC",
				"TORY" => "TDOR",
				"IPLS" => "TIPL",
				"XSOA" => "TSOA",
				"XSOP" => "TSOP",
				"XSOT" => "TSOT",
				_ => id
			}];

		static string[] UserTextKeys (UserTextFrame f) =>
			CanonicalV24IdForUserText (f.Description) is { } v24Id
				? ["ID:" + v24Id]
				: ["TXXX:" + f.Description];

		static string[] PictureKeys (PictureFrame f) =>
			f.PictureType is PictureType.FileIcon or PictureType.OtherFileIcon
				? ["APIC:" + f.Description, "APIC#" + (int)f.PictureType]
				: ["APIC:" + f.Description];

		static string[] UrlKeys (UrlFrame f) =>
			f.Id is "WCOM" or "WOAR" ? [f.Id + ":" + f.Url] : Single (f.Id);

		static string[] PrivateKeys (PrivateFrame f) =>
			["PRIV:" + f.OwnerId + "\0" + System.Convert.ToBase64String (f.Data.ToArray ())];

		// A frame this library does not read, keyed by what its specification makes unique (id3v2.4.0-frames §4).
		static string[] UnreadKeys (UnreadFrame f)
		{
			// A compressed or encrypted body does not show its fields, so its whole body is its identity.
			if (f.Format != 0)
				return [Whole (f)];
			var body = f.Body.AsSpan ();
			return f.Id switch {
				"RVA2" or "AENC" or "ENCR" => [f.Id + ":" + Latin1 (body, 0)],
				"EQU2" => [f.Id + ":" + (body.Length > 0 ? Latin1 (body, 1) : "")],
				"GRID" => [f.Id + ":" + Latin1 (body, 0), f.Id + "#" + (body.IndexOf ((byte)0) is var end && end >= 0 && end + 1 < body.Length ? body[end + 1] : -1)],
				"USER" => [f.Id + ":" + (body.Length >= 4 ? Latin1 (body.Slice (1, 3), 0) : "")],
				"LINK" or "SIGN" or "COMR" => [Whole (f)],
				_ when OncePerTag.Contains (f.Id) => Single (f.Id),
				_ => [Whole (f)],
			};
		}

		static string Whole (UnreadFrame f) => f.Id + "=" + System.Convert.ToBase64String (f.Body);

		// The text up to the first NUL from offset, as ISO-8859-1.
		static string Latin1 (ReadOnlySpan<byte> body, int offset)
		{
			if (offset >= body.Length)
				return "";
			var rest = body.Slice (offset);
			var end = rest.IndexOf ((byte)0);
			return Polyfills.Latin1.GetString ((end < 0 ? rest : rest.Slice (0, end)).ToArray ());
		}

		// The frames of ID3v2.3 and ID3v2.4 a tag may hold once, other than text and URL frames, which this library reads.
		static readonly HashSet<string> OncePerTag = new (StringComparer.Ordinal) {
			"MCDI", "ETCO", "MLLT", "SYTC", "RVAD", "EQUA", "RVRB", "PCNT", "RBUF", "POSS", "OWNE", "ASPI", "SEEK",
		};
	}

	// Frames one version defines and the other does not (id3v2.4.0-changes): a frame of a tag moved into a tag of the other
	// version that has no counterpart there is not written, as no reader of that version reads it.
	static readonly HashSet<string> OnlyInV23 = new (StringComparer.Ordinal) { "TSIZ", "RVAD", "EQUA", "TRDA" };
	static readonly HashSet<string> OnlyInV24 = new (StringComparer.Ordinal) { "RVA2", "EQU2", "ASPI", "SEEK", "SIGN" };

	/// <summary>
	/// Writes the frames of <paramref name="inner"/>, read as a tag of another version, as frames of version
	/// <paramref name="to"/> (3 or 4), as a stack merge takes them (#195). A tag of the same written version is left as
	/// it is: a v2.2 tag is one of version 3 (<see cref="Version"/>). Frames this library reads render in any version, so
	/// only the frames whose ID or representation changes between versions (id3v2.4.0-changes, #271) are rewritten: TYER,
	/// TDAT and TIME are one TDRC timestamp, and back; TORY is TDOR, and back, as a year; IPLS is TIPL, and TIPL and TMCL
	/// are one IPLS; TSOA/TSOP/TSOT are XSOA/XSOP/XSOT, and back; TSST/TMOO/TDTG are TXXX:DISCSUBTITLE/MOOD/DATETAGGED,
	/// and back. TRDA, a free-text date with no v2.4 form, and TSIZ, which v2.4 dropped, are not written into a v2.4 tag.
	/// A frame this library does not read is written as the outer tag's version writes a frame it carries from another
	/// version (<see cref="AddConverted"/>): its content as its format flags give it, with no flags; one that is
	/// encrypted or does not decompress, an ID the other version does not define (RVAD, EQUA into v2.4; RVA2, EQU2, ASPI,
	/// SEEK, SIGN into v2.3), and a v2.2 LINK or PIC, which name 3-character IDs and formats, are not written. A frame
	/// that fits the outer version as stored (<see cref="UnreadFrame.FitsVersion"/>) is kept as stored, as a tag of that
	/// version keeps it.
	/// </summary>
	static void ConvertToVersion (Id3v2Tag inner, int to, InflateBudget budget)
	{
		var from = inner.WrittenVersion;
		if (from != to) {
			if (to == 4) {
				DatesToV24 (inner);
				VersionedFramesToV24 (inner);
			} else {
				DatesToV23 (inner);
				VersionedFramesToV23 (inner);
			}
			for (var i = 0; i < inner._involvedPeopleFrames.Count; i++) {
				var people = inner._involvedPeopleFrames[i];
				if (to == 4 && people.Id == "IPLS")
					inner._involvedPeopleFrames[i] = people.WithId ("TIPL");
			}

			if (to == 3)
				PeopleToV23 (inner);
		}

		for (var i = inner._unreadFrames.Count - 1; i >= 0; i--) {
			var frame = inner._unreadFrames[i];
			if (frame.FitsVersion (to))
				continue;
			var undefined = (to == 4 && OnlyInV23.Contains (frame.Id)) || (to == 3 && OnlyInV24.Contains (frame.Id))
				|| (frame.Version == 2 && frame.Id is "LINK" or "APIC");
			var content = undefined ? default : ProcessFrameFlags (frame.Body, frame.Format, frame.Version, budget);
			if (undefined || (content.IsEmpty && frame.Body.Length > 0)) {
				inner._unreadFrames.RemoveAt (i);
				continue;
			}

			inner._unreadFrames[i] = new UnreadFrame (frame.Id, 0, 0, content.ToArray (), to);
		}
	}

	// TYER, TDAT (DDMM) and TIME (HHMM) are one TDRC timestamp, yyyy[-MM-dd[THH:mm]] (id3v2.4.0-structure §4); TORY is
	// TDOR; TRDA and TSIZ have no v2.4 form.
	static void DatesToV24 (Id3v2Tag tag)
	{
		var year = TakeText (tag, "TYER");
		var date = TakeText (tag, "TDAT");
		var time = TakeText (tag, "TIME");
		TakeText (tag, "TRDA");
		TakeText (tag, "TSIZ");
		if (year is { Text: { Length: > 0 } y }) {
			var stamp = y;
			if (date is { Text: { Length: 4 } d } && IsDigits (d)) {
				stamp += $"-{d[2]}{d[3]}-{d[0]}{d[1]}";
				if (time is { Text: { Length: 4 } t } && IsDigits (t))
					stamp += $"T{t[0]}{t[1]}:{t[2]}{t[3]}";
			}

			tag._frames.Add (new TextFrame ("TDRC", stamp, year.Encoding));
		}

		if (TakeText (tag, "TORY") is { Text: { Length: > 0 } } original)
			tag._frames.Add (new TextFrame ("TDOR", original.Text, original.Encoding));
	}

	// TDRC yyyy[-MM-dd[THH:mm[:ss]]] is TYER, TDAT (DDMM) and TIME (HHMM); TDOR is TORY, its year.
	static void DatesToV23 (Id3v2Tag tag)
	{
		if (TakeText (tag, "TDRC") is { Text: { Length: >= 4 } stamp } recorded) {
			tag._frames.Add (new TextFrame ("TYER", stamp.Substring (0, 4), recorded.Encoding));
			if (stamp.Length >= 10 && stamp[4] == '-' && stamp[7] == '-')
				tag._frames.Add (new TextFrame ("TDAT", $"{stamp[8]}{stamp[9]}{stamp[5]}{stamp[6]}", recorded.Encoding));
			if (stamp.Length >= 16 && stamp[10] == 'T' && stamp[13] == ':')
				tag._frames.Add (new TextFrame ("TIME", $"{stamp[11]}{stamp[12]}{stamp[14]}{stamp[15]}", recorded.Encoding));
		}

		if (TakeText (tag, "TDOR") is { Text: { Length: >= 4 } original } frame)
			tag._frames.Add (new TextFrame ("TORY", original.Substring (0, 4), frame.Encoding));
	}

	// TSOA/TSOP/TSOT -> XSOA/XSOP/XSOT and TSST/TMOO/TDTG -> TXXX:DISCSUBTITLE/MOOD/DATETAGGED (#271).
	// Primary (v2.4) wins over fallback (v2.3) unless the first primary is empty and the first fallback is non-empty,
	// matching FirstNonEmptyOrFallback in Id3v2Tag.
	static void VersionedFramesToV23 (Id3v2Tag tag)
	{
		Span<bool> hasPrimary = stackalloc bool[6];
		Span<bool> primaryNonEmpty = stackalloc bool[6];
		Span<bool> fallbackNonEmpty = stackalloc bool[6];
		Span<bool> hasFallback = stackalloc bool[6];

		for (var i = 0; i < tag._frames.Count; i++) {
			var frame = tag._frames[i];
			var v24Slot = V24Slot (frame.Id);
			if (v24Slot >= 0) {
				if (!hasPrimary[v24Slot]) {
					hasPrimary[v24Slot] = true;
					primaryNonEmpty[v24Slot] = HasNonEmptyText (frame.Text);
				}
				continue;
			}

			var v23SortSlot = V23SortSlot (frame.Id);
			if (v23SortSlot >= 0 && !hasFallback[v23SortSlot]) {
				hasFallback[v23SortSlot] = true;
				fallbackNonEmpty[v23SortSlot] = HasNonEmptyText (frame.Text);
			}
		}

		for (var i = 0; i < tag._userTextFrames.Count; i++) {
			var frame = tag._userTextFrames[i];
			var slot = V23UserTextSlot (frame.Description);
			if (slot >= 0 && !hasFallback[slot]) {
				hasFallback[slot] = true;
				fallbackNonEmpty[slot] = HasNonEmptyText (frame.Value);
			}
		}

		Span<bool> usePrimary = stackalloc bool[6];
		for (var s = 0; s < 6; s++)
			usePrimary[s] = hasPrimary[s] && (primaryNonEmpty[s] || !fallbackNonEmpty[s]);

		// Drop fallback TXXX frames superseded by a winning v2.4 frame before appending converted ones.
		var userWrite = 0;
		for (var i = 0; i < tag._userTextFrames.Count; i++) {
			var frame = tag._userTextFrames[i];
			var slot = V23UserTextSlot (frame.Description);
			if (slot >= 0 && usePrimary[slot])
				continue;
			tag._userTextFrames[userWrite++] = frame;
		}
		if (userWrite < tag._userTextFrames.Count)
			tag._userTextFrames.RemoveRange (userWrite, tag._userTextFrames.Count - userWrite);

		Span<bool> emittedPrimary = stackalloc bool[6];
		var frameWrite = 0;
		for (var i = 0; i < tag._frames.Count; i++) {
			var frame = tag._frames[i];
			var v23SortSlot = V23SortSlot (frame.Id);
			if (v23SortSlot >= 0) {
				if (!usePrimary[v23SortSlot])
					tag._frames[frameWrite++] = frame;
				continue;
			}

			var v24Slot = V24Slot (frame.Id);
			if (v24Slot < 0) {
				tag._frames[frameWrite++] = frame;
				continue;
			}

			if (!usePrimary[v24Slot] || emittedPrimary[v24Slot])
				continue;
			emittedPrimary[v24Slot] = true;

			switch (v24Slot) {
				case 0: tag._frames[frameWrite++] = new TextFrame ("XSOA", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }; break;
				case 1: tag._frames[frameWrite++] = new TextFrame ("XSOP", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }; break;
				case 2: tag._frames[frameWrite++] = new TextFrame ("XSOT", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }; break;
				case 3: tag._userTextFrames.Add (new UserTextFrame ("DISCSUBTITLE", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }); break;
				case 4: tag._userTextFrames.Add (new UserTextFrame ("MOOD", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }); break;
				case 5: tag._userTextFrames.Add (new UserTextFrame ("DATETAGGED", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }); break;
			}
		}

		if (frameWrite < tag._frames.Count)
			tag._frames.RemoveRange (frameWrite, tag._frames.Count - frameWrite);
	}

	// XSOA/XSOP/XSOT -> TSOA/TSOP/TSOT and TXXX:DISCSUBTITLE/MOOD/DATETAGGED -> TSST/TMOO/TDTG (#271).
	// Primary (v2.3) wins over fallback (v2.4) unless the first primary is empty and the first fallback is non-empty,
	// matching FirstNonEmptyOrFallback in Id3v2Tag.
	static void VersionedFramesToV24 (Id3v2Tag tag)
	{
		Span<bool> hasPrimary = stackalloc bool[6];
		Span<bool> primaryNonEmpty = stackalloc bool[6];
		Span<bool> hasFallback = stackalloc bool[6];
		Span<bool> fallbackNonEmpty = stackalloc bool[6];

		for (var i = 0; i < tag._frames.Count; i++) {
			var frame = tag._frames[i];
			var v23SortSlot = V23SortSlot (frame.Id);
			if (v23SortSlot >= 0) {
				if (!hasPrimary[v23SortSlot]) {
					hasPrimary[v23SortSlot] = true;
					primaryNonEmpty[v23SortSlot] = HasNonEmptyText (frame.Text);
				}
				continue;
			}

			var v24Slot = V24Slot (frame.Id);
			if (v24Slot >= 0 && !hasFallback[v24Slot]) {
				hasFallback[v24Slot] = true;
				fallbackNonEmpty[v24Slot] = HasNonEmptyText (frame.Text);
			}
		}

		for (var i = 0; i < tag._userTextFrames.Count; i++) {
			var frame = tag._userTextFrames[i];
			var slot = V23UserTextSlot (frame.Description);
			if (slot >= 0 && !hasPrimary[slot]) {
				hasPrimary[slot] = true;
				primaryNonEmpty[slot] = HasNonEmptyText (frame.Value);
			}
		}

		Span<bool> usePrimary = stackalloc bool[6];
		for (var s = 0; s < 6; s++)
			usePrimary[s] = hasPrimary[s] && (primaryNonEmpty[s] || !fallbackNonEmpty[s]);

		Span<bool> emittedPrimary = stackalloc bool[6];
		var frameWrite = 0;
		for (var i = 0; i < tag._frames.Count; i++) {
			var frame = tag._frames[i];
			var v24Slot = V24Slot (frame.Id);
			if (v24Slot >= 0) {
				if (!usePrimary[v24Slot])
					tag._frames[frameWrite++] = frame;
				continue;
			}

			var v23SortSlot = V23SortSlot (frame.Id);
			if (v23SortSlot < 0) {
				tag._frames[frameWrite++] = frame;
				continue;
			}

			if (!usePrimary[v23SortSlot] || emittedPrimary[v23SortSlot])
				continue;
			emittedPrimary[v23SortSlot] = true;

			switch (v23SortSlot) {
				case 0: tag._frames[frameWrite++] = new TextFrame ("TSOA", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }; break;
				case 1: tag._frames[frameWrite++] = new TextFrame ("TSOP", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }; break;
				case 2: tag._frames[frameWrite++] = new TextFrame ("TSOT", frame.Text, frame.Encoding) { Utf16Layout = frame.Utf16Layout }; break;
			}
		}

		if (frameWrite < tag._frames.Count)
			tag._frames.RemoveRange (frameWrite, tag._frames.Count - frameWrite);

		var userWrite = 0;
		for (var i = 0; i < tag._userTextFrames.Count; i++) {
			var frame = tag._userTextFrames[i];
			var slot = V23UserTextSlot (frame.Description);
			if (slot < 0) {
				tag._userTextFrames[userWrite++] = frame;
				continue;
			}

			if (!usePrimary[slot] || emittedPrimary[slot])
				continue;
			emittedPrimary[slot] = true;

			switch (slot) {
				case 3: tag._frames.Add (new TextFrame ("TSST", frame.Value, frame.Encoding) { Utf16Layout = frame.Utf16Layout }); break;
				case 4: tag._frames.Add (new TextFrame ("TMOO", frame.Value, frame.Encoding) { Utf16Layout = frame.Utf16Layout }); break;
				case 5: tag._frames.Add (new TextFrame ("TDTG", frame.Value, frame.Encoding) { Utf16Layout = frame.Utf16Layout }); break;
			}
		}

		if (userWrite < tag._userTextFrames.Count)
			tag._userTextFrames.RemoveRange (userWrite, tag._userTextFrames.Count - userWrite);
	}

	static int V24Slot (string id) => id switch {
		"TSOA" => 0,
		"TSOP" => 1,
		"TSOT" => 2,
		"TSST" => 3,
		"TMOO" => 4,
		"TDTG" => 5,
		_ => -1,
	};

	static int V23SortSlot (string id) => id switch {
		"XSOA" => 0,
		"XSOP" => 1,
		"XSOT" => 2,
		_ => -1,
	};

	static int V23UserTextSlot (string description)
	{
		if (string.Equals (description, "DISCSUBTITLE", StringComparison.OrdinalIgnoreCase))
			return 3;
		if (string.Equals (description, "MOOD", StringComparison.OrdinalIgnoreCase))
			return 4;
		if (string.Equals (description, "DATETAGGED", StringComparison.OrdinalIgnoreCase))
			return 5;
		return -1;
	}

	static bool HasNonEmptyText (string text)
	{
		for (var i = 0; i < text.Length; i++) {
			if (text[i] != '\0')
				return true;
		}
		return false;
	}

	static string? CanonicalV24IdForUserText (string description) => V23UserTextSlot (description) switch {
		3 => "TSST",
		4 => "TMOO",
		5 => "TDTG",
		_ => null,
	};

	// TIPL and TMCL are one IPLS in v2.3 (id3v2.4.0-changes), the involvement list first.
	static void PeopleToV23 (Id3v2Tag tag)
	{
		var people = tag._involvedPeopleFrames.Where (f => f.Id is "TIPL" or "TMCL").OrderBy (f => f.Id == "TMCL" ? 1 : 0).ToList ();
		if (people.Count == 0)
			return;
		tag._involvedPeopleFrames.RemoveAll (f => f.Id is "TIPL" or "TMCL");
		tag._involvedPeopleFrames.Add (InvolvedPeopleFrame.Merge ("IPLS", people));
	}

	static TextFrame? TakeText (Id3v2Tag tag, string id)
	{
		var at = tag._frames.FindIndex (f => f.Id == id);
		if (at < 0)
			return null;
		var frame = tag._frames[at];
		tag._frames.RemoveAll (f => f.Id == id);
		return frame;
	}

	static bool IsDigits (string text)
	{
		foreach (var c in text) {
			if (c is < '0' or > '9')
				return false;
		}

		return true;
	}

	// The frames a reused tag holds, cleared for the next tag a stack read reads into it.
	void ClearFrames ()
	{
		_frames.Clear ();
		_pictures.Clear ();
		_comments.Clear ();
		_userTextFrames.Clear ();
		_lyricsFrames.Clear ();
		_uniqueFileIdFrames.Clear ();
		_involvedPeopleFrames.Clear ();
		_popularimeterFrames.Clear ();
		_urlFrames.Clear ();
		_userUrlFrames.Clear ();
		_syncLyricsFrames.Clear ();
		_generalObjectFrames.Clear ();
		_privateFrames.Clear ();
		_unreadFrames.Clear ();
		_chapterFrames.Clear ();
		_tableOfContentsFrames.Clear ();
		_framePlaces.Clear ();
		_nextFramePlace = 0;
		_performersRoleCacheValid = false;
	}
}
