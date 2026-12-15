// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// The frame-walk rules of an ID3v2 tag body: where the extended header ends and what the next frame header
/// says. <see cref="Id3v2Tag.Read(ReadOnlySpan{byte})"/> and the picture skip both walk with these, so they stop at the same
/// frame and take the same size for every frame.
/// </summary>
/// <remarks>
/// ID3v2.2 §3.2 (6-byte frame headers), ID3v2.3 §3.3 and ID3v2.4 §4 (10-byte frame headers), https://id3.org/.
/// </remarks>
public sealed partial class Id3v2Tag
{
	internal enum FrameStepKind
	{
		/// <summary>Padding, an invalid ID or a size past the body: no more frames.</summary>
		Stop,

		/// <summary>A frame of size 0. Illegal, but the next frame starts after its header.</summary>
		Empty,

		/// <summary>A frame of <see cref="FrameStep.Size"/> bytes after its header.</summary>
		Frame,

		/// <summary>
		/// A v2.2 frame of <see cref="FrameStep.Size"/> bytes with no v2.3 ID (<see cref="Id3v22FrameIds"/>). It is
		/// not read, and the next frame starts after it.
		/// </summary>
		Unmapped
	}

	internal readonly struct FrameStep
	{
		public FrameStep (FrameStepKind kind, string id, int size)
		{
			Kind = kind;
			Id = id;
			Size = size;
		}

		public FrameStepKind Kind { get; }

		/// <summary>The frame ID; a v2.2 ID is mapped to its v2.3 equivalent, or kept when it has none.</summary>
		public string Id { get; }

		public int Size { get; }

		public static FrameStep Stop => new (FrameStepKind.Stop, "", 0);
	}

	/// <summary>The frame header length of a tag version: 6 bytes for v2.2, 10 bytes after.</summary>
	internal static int FrameHeaderLength (byte version) => version == 2 ? FrameHeaderSizeV22 : FrameHeaderSizeV23;

	/// <summary>
	/// How many bytes the extended header takes at the start of <paramref name="body"/>, or 0 when it is skipped:
	/// v2.2 has none, and a size that is not positive or runs past the body is not believed, so frames start at once.
	/// </summary>
	/// <param name="header">The tag header.</param>
	/// <param name="body">The (decoded) body, from its first byte.</param>
	/// <param name="remaining">Body bytes that belong to the tag.</param>
	internal static int ExtendedHeaderLength (Id3v2Header header, ReadOnlySpan<byte> body, int remaining)
	{
		if (!header.HasExtendedHeader || remaining < 4 || header.MajorVersion == 2)
			return 0;
		var size = GetExtendedHeaderSize (body, header.MajorVersion);
		return size > 0 && size <= remaining ? size : 0;
	}

	/// <summary>Reads the frame header at the front of <paramref name="head"/>.</summary>
	/// <param name="head">The (decoded) body from the next frame on; the header bytes are enough.</param>
	/// <param name="remaining">Body bytes left from this frame on.</param>
	/// <param name="version">The tag's major version.</param>
	internal static FrameStep NextFrame (ReadOnlySpan<byte> head, int remaining, byte version)
	{
		var headerSize = FrameHeaderLength (version);
		if (remaining < headerSize || head.Length < headerSize || head[0] == 0)
			return FrameStep.Stop;

		string id;
		int size;
		if (version == 2) {
			id = GetFrameIdV22 (head);
			if (string.IsNullOrEmpty (id))
				return FrameStep.Stop;
			size = GetFrameSizeV22 (head.Slice (3, 3));
		} else {
			id = GetFrameId (head);
			if (string.IsNullOrEmpty (id))
				return FrameStep.Stop;
			size = GetFrameSize (head.Slice (4, 4), version);

			// iTunes writes some v2.3 tags with syncsafe frame sizes. When the big-endian size does not fit, a size
			// whose bytes could be syncsafe (no MSB set) is read that way.
			if (version == 3 && (size <= 0 || size > remaining - headerSize)) {
				var sizeData = head.Slice (4, 4);
				var couldBeSyncsafe = (sizeData[0] & 0x80) == 0 && (sizeData[1] & 0x80) == 0
					&& (sizeData[2] & 0x80) == 0 && (sizeData[3] & 0x80) == 0;
				if (couldBeSyncsafe) {
					var syncsafeSize = GetFrameSizeSyncsafe (sizeData);
					if (syncsafeSize > 0 && syncsafeSize <= remaining - headerSize)
						size = syncsafeSize;
				}
			}
		}

		if (size == 0)
			return new FrameStep (FrameStepKind.Empty, id, 0);
		if (size < 0 || size > remaining - headerSize)
			return FrameStep.Stop;
		return new FrameStep (id.Length == 3 ? FrameStepKind.Unmapped : FrameStepKind.Frame, id, size);
	}

	/// <summary>
	/// The frames a CHAP or CTOC embeds, which use "the same frame header format as the tag" (ID3v2 Chapter Frame
	/// Addendum §3.1, §3.2): each header is read by <see cref="NextFrame"/> and each frame's format flags by
	/// <see cref="ProcessFrameFlags"/>, as a top-level frame of <paramref name="version"/> is. Every frame is kept as
	/// stored, so a save writes it back (#265); the title is the last TIT2 that reads, or null.
	/// </summary>
	internal static EmbeddedFrames ReadEmbeddedFrames (ReadOnlySpan<byte> subFrames, Id3v2Version version, InflateBudget budget)
	{
		var major = (byte)version;
		var headerSize = FrameHeaderLength (major);
		string? title = null;
		var frames = new List<UnreadFrame> ();
		while (true) {
			var step = NextFrame (subFrames, subFrames.Length, major);
			if (step.Kind == FrameStepKind.Stop)
				break;

			var status = major == 2 ? (byte)0 : subFrames[8];
			var format = major == 2 ? (byte)0 : subFrames[9];
			var body = subFrames.Slice (headerSize, step.Size);
			if (step.Id.Length == 4)
				frames.Add (new UnreadFrame (step.Id, status, format, body.ToArray (), major));
			if (step.Kind == FrameStepKind.Frame && step.Id == "TIT2") {
				var read = TextFrame.Read (step.Id, ProcessFrameFlags (body, format, major, budget), version);
				if (read.IsSuccess)
					title = read.Frame!.Text;
			}

			subFrames = subFrames.Slice (headerSize + step.Size);
		}

		return new EmbeddedFrames (title, frames);
	}

	/// <summary>
	/// Adds the frames a CHAP or CTOC embeds, for a tag written as <paramref name="version"/> (#265). While
	/// <paramref name="title"/> is the one read, every frame read is written as stored, in order. A changed title is
	/// written as a new TIT2 where the first TIT2 was, or first, and the frames read are written without their TIT2s.
	/// A frame read from a tag of another version (a CHAP moved between tags) is written as <see cref="AddConverted"/>
	/// says.
	/// </summary>
	internal static void AddEmbeddedFrames (BinaryDataBuilder builder, string? title, EmbeddedFrames? read, Id3v2Version version, InflateBudget budget)
	{
		var written = (int)version;
		var stored = read?.Frames ?? [];
		var keepTitle = read is not null && title == read.Title;
		var titlePending = !keepTitle && !string.IsNullOrEmpty (title);
		if (titlePending && !stored.Any (f => f.Id == "TIT2"))
			titlePending = AddTitle (builder, title!, version);

		foreach (var frame in stored) {
			if (frame.Id == "TIT2" && !keepTitle) {
				if (titlePending)
					titlePending = AddTitle (builder, title!, version);
				continue;
			}

			// The encoding peek charges a compressed frame's declared size once; the conversion it leads to reuses that
			// charge rather than taking it again.
			var undefined = frame.FitsVersion (written) && InUndefinedEncoding (frame, version, budget);
			if (frame.FitsVersion (written) && !undefined) {
				var same = frame.Version == written;
				AddFrameHeader (builder, frame.Id, frame.Body.Length, version, same ? frame.Status : (byte)0, same ? frame.Format : (byte)0);
				builder.Add (frame.Body);
			} else {
				AddConverted (builder, frame, version, undefined ? InflateBudget.Charged : budget);
			}
		}
	}

	static bool AddTitle (BinaryDataBuilder builder, string title, Id3v2Version version)
	{
		var content = new TextFrame ("TIT2", title).RenderContent (version);
		AddFrameHeader (builder, "TIT2", content.Length, version);
		builder.Add (content);
		return false;
	}

	/// <summary>
	/// Adds an embedded frame that cannot be written as stored: one read from a tag of another version than
	/// <paramref name="version"/>, or one whose text encoding <paramref name="version"/> does not define
	/// (<see cref="InUndefinedEncoding(UnreadFrame, Id3v2Version, InflateBudget)"/>). A frame this library reads is written as a tag of <paramref name="version"/>
	/// writes it, in an encoding that version defines; one re-encoded in its own version keeps its status flags and group
	/// byte, but not its compression, encryption or data length indicator. Any other frame is written with no format flags and its content
	/// as its flags give it: decompressed, re-synchronised, and without a group byte. An encrypted frame, or one that
	/// does not decompress, has no content to carry and is left out. A CHAP or CTOC inside one is not read here, so a
	/// file cannot make this recurse; it is kept as bytes, and its own embedded headers stay in the size form of the
	/// version it was read from.
	/// </summary>
	static void AddConverted (BinaryDataBuilder builder, UnreadFrame frame, Id3v2Version version, InflateBudget budget)
	{
		var content = ProcessFrameFlags (frame.Body, frame.Format, frame.Version, budget);
		var undecoded = content.IsEmpty && frame.Body.Length > 0;
		if (!undecoded && frame.Id is not ("CHAP" or "CTOC")) {
			var tag = new Id3v2Tag (version);
			if (tag.ReadFrame (frame.Id, content, (Id3v2Version)frame.Version, budget)) {
				var rendered = tag.Render (0, withFooter: false).Span.Slice (Id3v2Header.HeaderSize);
				if (frame.Version != (int)version) {
					builder.Add (rendered);
					return;
				}

				// Re-encoded in its own version: the status flags and the group byte stay. The frame is written again,
				// so its compression, encryption and data length indicator do not.
				var body = rendered.Slice (FrameHeaderSizeV23);
				var group = GroupByte (frame);
				var grouping = version == Id3v2Version.V24 ? (byte)0x40 : (byte)0x20;
				AddFrameHeader (builder, frame.Id, body.Length + (group < 0 ? 0 : 1), version, frame.Status, group < 0 ? (byte)0 : grouping);
				if (group >= 0)
					builder.Add ((byte)group);
				builder.Add (body);
				return;
			}
		}

		// A frame of the tag's own version that cannot be converted is written as stored, never dropped.
		if (frame.Version == (int)version) {
			AddFrameHeader (builder, frame.Id, frame.Body.Length, version, frame.Status, frame.Format);
			builder.Add (frame.Body);
			return;
		}

		if (undecoded)
			return;
		AddFrameHeader (builder, frame.Id, content.Length, version);
		builder.Add (content);
	}

	/// <summary>
	/// The group byte of a grouped frame, or -1: in ID3v2.4 it comes first (§4.1.2); in ID3v2.3 after the 4-byte
	/// decompressed size of a compressed frame (§3.3.1), as <see cref="ProcessFrameFlags"/> reads it (#272).
	/// </summary>
	static int GroupByte (UnreadFrame frame)
	{
		int at;
		if (frame.Version == 4)
			at = (frame.Format & 0x40) != 0 ? 0 : -1;
		else
			at = (frame.Format & 0x20) != 0 ? ((frame.Format & 0x80) != 0 ? 4 : 0) : -1;
		return at >= 0 && at < frame.Body.Length ? frame.Body[at] : -1;
	}

	/// <summary>
	/// True when <paramref name="frame"/> starts with a text encoding byte that a tag of <paramref name="version"/> does
	/// not define: 2 or 3 in ID3v2.3, which defines only 0 and 1 (https://id3.org/id3v2.3.0 §3.3). Every frame written
	/// into a v2.3 tag uses an encoding v2.3 defines (#255), so such a frame, as 0.6 and earlier wrote a chapter title,
	/// is written again rather than as stored.
	/// </summary>
	static bool InUndefinedEncoding (UnreadFrame frame, Id3v2Version version, InflateBudget budget)
	{
		if (!HasEncodingByte (frame.Id, version))
			return false;
		// The encoding byte is the first: a compressed frame is inflated that far only.
		return InUndefinedEncoding (frame.Id, ProcessFrameFlags (frame.Body, frame.Format, frame.Version, budget, inflateAtMost: 1), version);
	}

	/// <summary>
	/// True when a frame's <paramref name="content"/>, as its flags give it, starts with a text encoding byte that a tag of
	/// <paramref name="version"/> does not define, as <see cref="InUndefinedEncoding(UnreadFrame, Id3v2Version, InflateBudget)"/> says.
	/// </summary>
	static bool InUndefinedEncoding (string frameId, ReadOnlySpan<byte> content, Id3v2Version version) =>
		HasEncodingByte (frameId, version) && !content.IsEmpty && content[0] is 2 or 3;

	// A frame of ID3v2.3, which defines only encodings 0 and 1, whose content starts with a text encoding byte: every
	// frame ReadFrame reads as text (T***, and MVNM, MVIN and the XSO* sort frames), and the others with an encoding.
	static bool HasEncodingByte (string frameId, Id3v2Version version) =>
		version != Id3v2Version.V24 && (frameId[0] == 'T' || frameId is "MVNM" or "MVIN" or "XSOA" or "XSOP" or "XSOT"
			or "COMM" or "USLT" or "APIC" or "WXXX" or "GEOB" or "SYLT" or "IPLS");

	/// <summary>
	/// Adds a 10-byte frame header for a tag written as <paramref name="version"/>: a syncsafe size in ID3v2.4
	/// (https://id3.org/id3v2.4.0-structure §4) and a big-endian one otherwise (https://id3.org/id3v2.3.0 §3.3). The
	/// frames a CHAP or CTOC embeds take the same header as the tag's own frames.
	/// </summary>
	internal static void AddFrameHeader (BinaryDataBuilder builder, string frameId, int contentSize, Id3v2Version version,
		byte status = 0, byte format = 0)
	{
		// A v2.4 size is syncsafe (28 bits); the tag's own size, also syncsafe, bounds a v2.3 frame (#275). A lower limit
		// is the tag's to check, once per render (Id3v2Tag.Render).
		if (contentSize > Id3v2TagTooLargeException.MaxSyncSafe)
			throw new Id3v2TagTooLargeException (frameId + " frame", contentSize);
		var idBytes = System.Text.Encoding.ASCII.GetBytes (frameId);
		builder.Add (idBytes.AsSpan ().Slice (0, 4));
		if (version == Id3v2Version.V24)
			builder.AddSyncSafeUInt32 ((uint)contentSize);
		else
			builder.AddUInt32BE ((uint)contentSize);
		builder.Add (status);
		builder.Add (format);
	}
}
