// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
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
/// not, after which every reader shows the same values. A later tag flagged as an update (ID3v2.4 §3.2, flag b) does not
/// win either: ffprobe 9.1, exiftool 13.55 and MediaInfo 26.10 all show the outer tag's value of a field an update tag
/// also holds. One inflation budget serves the whole read (#275).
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
	/// <see cref="StackEnd(Stream, long, long)"/> through asynchronous reads, for the async readers, which read their
	/// stream through <c>ReadAsync</c> alone.
	/// </summary>
	internal static async Task<long> StackEndAsync (Stream stream, long firstEnd, long length, CancellationToken cancellationToken)
	{
		var end = firstEnd;
		var headerBytes = new byte[Id3v2Header.HeaderSize];
		while (end <= length - Id3v2Header.HeaderSize) {
			cancellationToken.ThrowIfCancellationRequested ();
			stream.Position = end;
			if (await StreamBytes.ReadAsync (stream, headerBytes, 0, 3, cancellationToken).ConfigureAwait (false) != 3
				|| headerBytes[0] != 'I' || headerBytes[1] != 'D' || headerBytes[2] != '3')
				break;
			if (await StreamBytes.ReadAsync (stream, headerBytes, 3, headerBytes.Length - 3, cancellationToken).ConfigureAwait (false) != headerBytes.Length - 3)
				break;
			var header = Id3v2Header.Read (headerBytes);
			if (!header.IsSuccess)
				break;
			var size = await header.Header.TotalSizeInAsync (stream, end, length, cancellationToken).ConfigureAwait (false);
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
		// The tag whose frames Each is moving, so a frame kept as stored brings its stored copy (#277).
		Id3v2Tag? _from;

		public StackMerge (Id3v2Tag first, InflateBudget budget)
		{
			_tag = first;
			_budget = budget;
			Note (first);
		}

		public void Add (Id3v2Tag inner)
		{
			ConvertToVersion (inner, _tag.WrittenVersion, _budget);
			Each (inner, _tag);

			// This tag's keys hold for the tags after it.
			foreach (var key in _added)
				_keys.Add (key);
			_added.Clear ();
			_tag._performersRoleCacheValid = false;
		}

		// Every frame list with its identity: with into null the frames of from are noted as held, else each frame none of
		// whose keys is held is moved into into, its keys holding for the tags after this one.
		void Each (Id3v2Tag from, Id3v2Tag? into)
		{
			_from = from;
			Step (from._frames, into?._frames, f => Single (f.Id));
			Step (from._pictures, into?._pictures, PictureKeys);
			Step (from._comments, into?._comments, CommKeys);
			Step (from._userTextFrames, into?._userTextFrames, UserTextKeys);
			Step (from._lyricsFrames, into?._lyricsFrames, LyricsKeys);
			Step (from._uniqueFileIdFrames, into?._uniqueFileIdFrames, UfidKeys);
			Step (from._involvedPeopleFrames, into?._involvedPeopleFrames, f => Single (f.Id));
			Step (from._popularimeterFrames, into?._popularimeterFrames, PopmKeys);
			Step (from._urlFrames, into?._urlFrames, UrlKeys);
			Step (from._userUrlFrames, into?._userUrlFrames, UserUrlKeys);
			Step (from._syncLyricsFrames, into?._syncLyricsFrames, SyncLyricsKeys);
			Step (from._generalObjectFrames, into?._generalObjectFrames, GeobKeys);
			Step (from._privateFrames, into?._privateFrames, PrivateKeys);
			Step (from._chapterFrames, into?._chapterFrames, ChapterKeys);
			Step (from._tableOfContentsFrames, into?._tableOfContentsFrames, TocKeys);
			Step (from._unreadFrames, into?._unreadFrames, UnreadKeys);
		}

		void Note (Id3v2Tag tag) => Each (tag, null);

		void Step<T> (List<T> from, List<T>? into, Func<T, string[]> keys) where T : class
		{
			if (into is null) {
				foreach (var frame in from)
					foreach (var key in keys (frame))
						_keys.Add (key);
				return;
			}

			foreach (var frame in from) {
				var frameKeys = keys (frame);
				var held = false;
				foreach (var key in frameKeys)
					held |= _keys.Contains (key);
				if (held)
					continue;
				_tag.AddPlaced (into, frame);
				if (_from!._storedFrames.TryGetValue (frame, out var stored) && stored.Version == _tag.WrittenVersion)
					_tag._storedFrames[frame] = stored;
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

		// The API matches TXXX, WXXX and GEOB descriptions, UFID owners and POPM e-mails without case, so the merge does:
		// two frames left for one such field read differently in every reader.
		static string Folded (string text) => text.ToUpperInvariant ();

		static string[] UserTextKeys (UserTextFrame f) =>
			CanonicalV24IdForUserText (f.Description) is { } v24Id
				? ["ID:" + v24Id]
				: ["TXXX:" + Folded (f.Description)];

		static string[] UserUrlKeys (UserUrlFrame f) => ["WXXX:" + Folded (f.Description)];
		static string[] GeobKeys (GeneralObjectFrame f) => ["GEOB:" + Folded (f.Description)];
		static string[] UfidKeys (UniqueFileIdFrame f) => ["UFID:" + Folded (f.Owner)];
		static string[] PopmKeys (PopularimeterFrame f) => ["POPM:" + Folded (f.Email)];
		static string[] CommKeys (CommentFrame f) => ["COMM:" + f.Language + "\0" + f.Description];
		static string[] LyricsKeys (LyricsFrame f) => ["USLT:" + f.Language + "\0" + f.Description];
		static string[] SyncLyricsKeys (SyncLyricsFrame f) => ["SYLT:" + f.Language + "\0" + f.Description];
		static string[] ChapterKeys (ChapterFrame f) => ["CHAP:" + f.ElementId];
		static string[] TocKeys (TableOfContentsFrame f) => ["CTOC:" + f.ElementId];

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
	/// are one IPLS; TSST/TMOO/TDTG are TXXX:DISCSUBTITLE/MOOD/DATETAGGED, and back. TSOA/TSOP/TSOT stay in both
	/// versions (iTunes writes them in v2.3, and readers show them there); into v2.4 an XSOA/XSOP/XSOT fallback becomes
	/// the TSO* frame when there is none. A list in TPE1, TPE2, TCOM, TEXT, TOLY or TOPE is written into a v2.3 tag with
	/// "/" between its values (ID3v2.3.0 §4.2, #286). TRDA, a free-text date with no v2.4 form, and TSIZ, which v2.4 dropped, are not written into a v2.4 tag.
	/// The v2.4 text frames v2.3 does not define, TDRL, TDEN and TPRO, are kept in a v2.3 tag: ffprobe 9.1 and MediaInfo
	/// 26.10 show them there (exiftool 13.55 does not), and no v2.3 frame holds their value.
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
		// A tag of the same version keeps its own date frames (a v2.4 tag dates by TDRC even beside a TYER it holds).
		if (from != to) {
			if (to == 4)
				DatesToV24 (inner);
			else
				DatesToV23 (inner);
			for (var i = 0; i < inner._involvedPeopleFrames.Count; i++) {
				var people = inner._involvedPeopleFrames[i];
				if (to == 4 && people.Id == "IPLS")
					inner._involvedPeopleFrames[i] = people.WithId ("TIPL");
			}

			if (to == 3)
				PeopleToV23 (inner);
		}

		// The fields the versions write in different forms are written in the merged tag's form whatever the inner
		// tag's version, so a v2.3 inner's XSO* becomes TSO* as a v2.4 inner's would (#271).
		VersionedFieldsTo (inner, from, to);
		if (to == 3) {
			// A NUL-separated list in these v2.3 frames is joined with "/" (ID3v2.3.0 §4.2, #286), from either version.
			for (var i = 0; i < inner._frames.Count; i++) {
				var text = inner._frames[i];
				if (IsV23SlashFrame (text.Id) && text.Text.AsSpan ().IndexOf ('\0') >= 0)
					inner._frames[i] = SlashJoined (inner, text);
			}
		}

		// One pass that keeps the frames in order: removing them one at a time shifts the rest each time, which is
		// quadratic in the frames a file holds.
		var write = 0;
		for (var i = 0; i < inner._unreadFrames.Count; i++) {
			var frame = inner._unreadFrames[i];
			if (frame.FitsVersion (to)) {
				inner._unreadFrames[write++] = frame;
				continue;
			}

			var undefined = (to == 4 && OnlyInV23.Contains (frame.Id)) || (to == 3 && OnlyInV24.Contains (frame.Id))
				|| (frame.Version == 2 && frame.Id is "LINK" or "APIC");
			if (!undefined && RecompressedFlags (frame, to) is { } recompressed) {
				inner._unreadFrames[write++] = recompressed;
				continue;
			}

			var content = undefined ? default : ProcessFrameFlags (frame.Body, frame.Format, frame.Version, budget);
			if (undefined || (content.IsEmpty && frame.Body.Length > 0))
				continue;

			inner._unreadFrames[write++] = new UnreadFrame (frame.Id, 0, 0, content.ToArray (), to);
		}

		if (write < inner._unreadFrames.Count)
			inner._unreadFrames.RemoveRange (write, inner._unreadFrames.Count - write);
	}

	/// <summary>
	/// A frame that is only compressed, moved between v2.3 and v2.4 by its flags alone, without inflating it again: the
	/// read already charged its inflation to the budget. v2.3 (§3.3.1) marks compression with format flag 0x80 and puts
	/// the decompressed size first as a 32-bit integer; v2.4 (§4.1.2) marks it with 0x08 and the data length indicator
	/// 0x01, whose size is a syncsafe integer. Null for any other flags, which the caller converts by inflating.
	/// </summary>
	static UnreadFrame? RecompressedFlags (UnreadFrame frame, int to)
	{
		if (frame.Body.Length < 4)
			return null;
		byte[] body;
		if (frame.Version == 3 && to == 4 && frame.Format == 0x80) {
			var size = BinaryPrimitives.ReadUInt32BigEndian (frame.Body);
			if (size > 0x0FFFFFFF)
				return null;
			body = (byte[])frame.Body.Clone ();
			body[0] = (byte)((size >> 21) & 0x7F);
			body[1] = (byte)((size >> 14) & 0x7F);
			body[2] = (byte)((size >> 7) & 0x7F);
			body[3] = (byte)(size & 0x7F);
			return new UnreadFrame (frame.Id, 0, 0x09, body, 4);
		}

		if (frame.Version == 4 && to == 3 && frame.Format == 0x09) {
			if (((frame.Body[0] | frame.Body[1] | frame.Body[2] | frame.Body[3]) & 0x80) != 0)
				return null;
			var size = (uint)((frame.Body[0] << 21) | (frame.Body[1] << 14) | (frame.Body[2] << 7) | frame.Body[3]);
			body = (byte[])frame.Body.Clone ();
			BinaryPrimitives.WriteUInt32BigEndian (body, size);
			return new UnreadFrame (frame.Id, 0, 0x80, body, 3);
		}

		return null;
	}

	// The v2.3 form of a NUL-separated list: its non-empty values joined with "/", in the frame's place.
	static TextFrame SlashJoined (Id3v2Tag tag, TextFrame frame)
	{
		var values = new List<string> ();
		foreach (var value in frame.Text.Split ('\0')) {
			if (value.Length > 0)
				values.Add (value);
		}

		var joined = new TextFrame (frame.Id, string.Join ("/", values), frame.Encoding) { Utf16Layout = frame.Utf16Layout };
		if (tag._framePlaces.TryGetValue (frame, out var place)) {
			tag.Unplace (frame);
			tag._framePlaces[joined] = place;
		}

		return joined;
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

			// The tag read as v2.3 dates by TYER, so a TDRC it also held is not what it showed: the converted one replaces it.
			tag._frames.RemoveAll (f => f.Id == "TDRC");
			tag._frames.Add (new TextFrame ("TDRC", stamp, year.Encoding));
		}

		if (TakeText (tag, "TORY") is { Text: { Length: > 0 } } original) {
			tag._frames.RemoveAll (f => f.Id == "TDOR");
			tag._frames.Add (new TextFrame ("TDOR", original.Text, original.Encoding));
		}
	}

	// TDRC yyyy[-MM-dd[THH:mm[:ss]]] is TYER, TDAT (DDMM) and TIME (HHMM); TDOR is TORY, its year.
	static void DatesToV23 (Id3v2Tag tag)
	{
		if (TakeText (tag, "TDRC") is { Text: { Length: >= 4 } stamp } recorded) {
			// The tag read as v2.4 dates by TDRC, so the TYER, TDAT and TIME it also held are replaced by its value.
			tag._frames.RemoveAll (f => f.Id is "TYER" or "TDAT" or "TIME");
			tag._frames.Add (new TextFrame ("TYER", stamp.Substring (0, 4), recorded.Encoding));
			if (stamp.Length >= 10 && stamp[4] == '-' && stamp[7] == '-')
				tag._frames.Add (new TextFrame ("TDAT", $"{stamp[8]}{stamp[9]}{stamp[5]}{stamp[6]}", recorded.Encoding));
			if (stamp.Length >= 16 && stamp[10] == 'T' && stamp[13] == ':')
				tag._frames.Add (new TextFrame ("TIME", $"{stamp[11]}{stamp[12]}{stamp[14]}{stamp[15]}", recorded.Encoding));
		}

		if (TakeText (tag, "TDOR") is { Text: { Length: >= 4 } original } frame) {
			tag._frames.RemoveAll (f => f.Id == "TORY");
			tag._frames.Add (new TextFrame ("TORY", original.Substring (0, 4), frame.Encoding));
		}
	}

	// The fields the two versions write in different forms (#271). A sort field is TSO* in both versions, the XSO* frame
	// a v2.3 fallback; TSST/TMOO/TDTG are TXXX:DISCSUBTITLE/MOOD/DATETAGGED in v2.3.
	static readonly (string Frame, string Fallback)[] SortFields = [("TSOA", "XSOA"), ("TSOP", "XSOP"), ("TSOT", "XSOT")];
	static readonly (string V24Frame, string V23Description)[] UserTextFields =
		[("TSST", "DISCSUBTITLE"), ("TMOO", "MOOD"), ("TDTG", "DATETAGGED")];

	// One form of a field: a text frame ID, or a TXXX description when UserText.
	readonly record struct FieldForm (string Name, bool UserText);

	// Each versioned field of a tag read as version from, as written into a tag of version to.
	static void VersionedFieldsTo (Id3v2Tag tag, int from, int to)
	{
		foreach (var (frame, fallback) in SortFields)
			ConvertField (tag, new (frame, false), new (fallback, false), new (frame, false));
		foreach (var (v24Frame, v23Description) in UserTextFields) {
			FieldForm v24 = new (v24Frame, false), v23 = new (v23Description, true);
			ConvertField (tag, from >= 4 ? v24 : v23, from >= 4 ? v23 : v24, to >= 4 ? v24 : v23);
		}
	}

	// The field's value as the getters of the source version read it, the first primary frame unless it is empty and the
	// first fallback is not (FirstNonEmptyOrFallback), written in the target version's form: the losing form's frames
	// go, and a winner of another form than the target's becomes one frame of the target's form, in the winner's place
	// when both are text frames.
	static void ConvertField (Id3v2Tag tag, FieldForm primary, FieldForm fallback, FieldForm target)
	{
		var first = FirstOf (tag, primary);
		var second = FirstOf (tag, fallback);
		if (first is null && second is null)
			return;
		var usePrimary = first is { } p && (HasText (p.Text) || second is null || !HasText (second.Value.Text));
		var (winnerForm, loserForm) = usePrimary ? (primary, fallback) : (fallback, primary);
		var winner = (usePrimary ? first : second)!.Value;
		RemoveAll (tag, loserForm);
		if (winnerForm == target)
			return;

		if (!winnerForm.UserText && !target.UserText) {
			var replaced = false;
			var write = 0;
			for (var i = 0; i < tag._frames.Count; i++) {
				var frame = tag._frames[i];
				if (frame.Id != winnerForm.Name)
					tag._frames[write++] = frame;
				else if (!replaced) {
					tag._frames[write++] = new TextFrame (target.Name, winner.Text, winner.Encoding) { Utf16Layout = winner.Layout };
					replaced = true;
				}
			}

			tag._frames.RemoveRange (write, tag._frames.Count - write);
			return;
		}

		RemoveAll (tag, winnerForm);
		if (target.UserText)
			tag._userTextFrames.Add (new UserTextFrame (target.Name, winner.Text, winner.Encoding) { Utf16Layout = winner.Layout });
		else
			tag._frames.Add (new TextFrame (target.Name, winner.Text, winner.Encoding) { Utf16Layout = winner.Layout });
	}

	// A value with a character other than NUL: a list of empty values is empty.
	static bool HasText (string text)
	{
		foreach (var c in text)
			if (c != '\0')
				return true;
		return false;
	}

	readonly record struct FieldValue (string Text, TextEncodingType Encoding, Utf16Layout Layout);

	static FieldValue? FirstOf (Id3v2Tag tag, FieldForm form)
	{
		if (form.UserText) {
			foreach (var frame in tag._userTextFrames)
				if (string.Equals (frame.Description, form.Name, StringComparison.OrdinalIgnoreCase))
					return new (frame.Value, frame.Encoding, frame.Utf16Layout);
			return null;
		}

		foreach (var frame in tag._frames)
			if (frame.Id == form.Name)
				return new (frame.Text, frame.Encoding, frame.Utf16Layout);
		return null;
	}

	static void RemoveAll (Id3v2Tag tag, FieldForm form)
	{
		if (form.UserText)
			tag._userTextFrames.RemoveAll (f => string.Equals (f.Description, form.Name, StringComparison.OrdinalIgnoreCase));
		else
			tag._frames.RemoveAll (f => f.Id == form.Name);
	}

	// The v2.4 frame a v2.3 TXXX description stands for, or null.
	static string? CanonicalV24IdForUserText (string description)
	{
		foreach (var (v24Frame, v23Description) in UserTextFields)
			if (string.Equals (description, v23Description, StringComparison.OrdinalIgnoreCase))
				return v24Frame;
		return null;
	}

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
		_storedFrames.Clear ();
		_nextFramePlace = 0;
		_performersRoleCacheValid = false;
	}
}
