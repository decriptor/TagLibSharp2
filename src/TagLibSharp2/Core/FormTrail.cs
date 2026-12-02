// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// The bytes of a file after its RIFF or IFF form ends, at its declared size. They are not the form's, so no chunk walk
/// reads them (#192, #197), but they are the file's, and a save writes them after the form as they were: a save never
/// drops them. Readers differ on such bytes (exiftool reads an ID3 chunk after the FORM of taglib-samples' sample.aif;
/// ffprobe and MediaInfo do not), and the library keeps them without reading them. A read of the bytes holds them. A
/// stream read leaves them in the file: they are its last <see cref="Length"/> bytes, which is where every save writes
/// them, so a save copies them from the end of its source, after a save over that source as well. A source another
/// program rewrote since the read is not detected, as it is not for the sound a stream read leaves in the file.
/// </summary>
internal sealed class FormTrail
{
	ReadOnlyMemory<byte>? _bytes;

	FormTrail (long length, ReadOnlyMemory<byte>? bytes, long superseded)
	{
		Length = length;
		_bytes = bytes;
		Superseded = superseded;
	}

	/// <summary>The number of bytes after the form.</summary>
	public long Length { get; }

	/// <summary>
	/// How many of the first bytes are tag chunks the form's tag supersedes (<see cref="TrailingTagChunk"/>): a save that
	/// rewrites the form's tag drops them (<see cref="For(Func{bool})"/>).
	/// </summary>
	public long Superseded { get; }

	/// <summary>The bytes after the form ends at <paramref name="formEnd"/> in <paramref name="data"/>, held, or null.
	/// The first <paramref name="superseded"/> of them are superseded tag chunks.</summary>
	public static FormTrail? Of (ReadOnlyMemory<byte> data, long formEnd, long superseded = 0) =>
		formEnd < data.Length ? new (data.Length - formEnd, data[(int)formEnd..], superseded) : null;

	/// <summary>The bytes after the form ends at <paramref name="formEnd"/> in a source of <paramref name="length"/>
	/// bytes, left there, or null. The first <paramref name="superseded"/> of them are superseded tag chunks.</summary>
	public static FormTrail? InSource (long formEnd, long length, long superseded = 0) =>
		formEnd < length ? new (length - formEnd, null, superseded) : null;

	/// <summary>
	/// The bytes a save writes after the form: these, or, when there are superseded tag chunks and
	/// <paramref name="tagRewritten"/> says the save writes the form's tag other than as it was read, the bytes after
	/// those chunks (null when there are none). <paramref name="tagRewritten"/> is asked only when there are such chunks.
	/// </summary>
	public FormTrail? For (Func<bool> tagRewritten)
	{
		if (Superseded == 0 || !tagRewritten ())
			return this;
		return Length > Superseded ? new (Length - Superseded, _bytes?[(int)Superseded..], 0) : null;
	}

	/// <summary>
	/// Holds the bytes, read from the end of <paramref name="source"/>, <paramref name="sourceLength"/> bytes long, when
	/// they were left there, for a render in memory. False when they do not fit in memory or the source no longer has
	/// them.
	/// </summary>
	public bool TryLoad (Stream source, long sourceLength)
	{
		if (_bytes is not null)
			return true;
		if (Length > int.MaxValue || sourceLength < Length)
			return false;

		source.Position = sourceLength - Length;
		var bytes = StreamBytes.ReadAtMost (source, (int)Length);
		if (bytes.Length != Length)
			return false;
		_bytes = bytes;
		return true;
	}

	/// <summary>The bytes, once held (<see cref="TryLoad(Stream, long)"/>).</summary>
	public ReadOnlySpan<byte> Bytes => _bytes is { } bytes ? bytes.Span : throw new InvalidOperationException ("The bytes after the form were not loaded.");

	/// <summary>Whether the bytes are held.</summary>
	public bool Held => _bytes is not null;

	/// <summary>Writes the bytes to <paramref name="output"/>: the ones held, or the last ones of
	/// <paramref name="source"/>, <paramref name="sourceLength"/> bytes long.</summary>
	public void Write (Stream output, Stream source, long sourceLength, byte[] scratch)
	{
		if (_bytes is { } bytes) {
			StreamCopy.Write (output, bytes.Span, scratch);
			return;
		}

		source.Position = sourceLength - Length;
		StreamCopy.Copy (source, output, Length, scratch);
	}
}
