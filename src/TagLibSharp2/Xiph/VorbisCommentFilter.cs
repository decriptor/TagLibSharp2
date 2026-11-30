// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Xiph;

/// <summary>
/// Copies a Vorbis comment list as it arrives, in pieces, with each picture field's value left out: the one comment
/// walk a skip read uses, for a FLAC VORBIS_COMMENT block and for an Ogg Vorbis, Opus or Ogg FLAC comment packet.
/// </summary>
/// <remarks>
/// <para>
/// The list is walked with the layout of <see cref="VorbisComment.Read(ReadOnlySpan{byte})"/> (Vorbis I §5.2.1):
/// vendor length and vendor, field count, then each field's length and bytes, all lengths 32-bit unsigned. A field
/// is a picture when its name is <c>METADATA_BLOCK_PICTURE</c> (any case, as <see cref="VorbisCommentField"/>
/// reads it) and <see cref="MetadataBlockPictureProbe"/> accepts its value. A picture field is replaced by a field
/// of length 0, which the reader skips, so the count and every field index stay as they were and a list that fails
/// to parse fails with the same error. Anything after the last field (a framing bit) is copied as it is, and so is
/// everything after a length that does not fit in a signed int.
/// </para>
/// <para>
/// A picture value is held, up to <see cref="HeldValueBytes"/>, while the probe decides. Past that it is dropped as it
/// comes; when the probe then rejects it, the bytes are gone and <see cref="Lost"/> is true: the caller reads the
/// list again in full.
/// </para>
/// </remarks>
internal sealed class VorbisCommentFilter : IDisposable
{
	/// <summary>How many bytes of a possible picture value are kept while the probe decides.</summary>
	public const int HeldValueBytes = 64 * 1024;

	static readonly byte[] PictureName = "METADATA_BLOCK_PICTURE="u8.ToArray ();

	readonly MemoryStream _output = new ();
	readonly byte[] _number = new byte[4];
	readonly MemoryStream _held = new ();
	Stage _stage = Stage.VendorLength;
	int _numberCount;
	long _left;
	uint _fields;
	uint _fieldLength;
	int _nameMatched;
	bool _holding;
	MetadataBlockPictureProbe? _probe;

	enum Stage
	{
		VendorLength,
		Vendor,
		Count,
		FieldLength,
		Name,
		Value,
		Picture,
		Rest
	}

	public VorbisCommentFilter ()
	{
	}

	/// <summary>A filter whose copy starts with <paramref name="prefix"/> (an Ogg packet's signature).</summary>
	public VorbisCommentFilter (ReadOnlySpan<byte> prefix) => StreamBytes.Write (_output, prefix);

	/// <summary>Gets a value indicating whether a dropped value turned out not to be a picture.</summary>
	public bool Lost { get; private set; }

	/// <summary>Takes the next bytes of the list.</summary>
	public void Push (ReadOnlySpan<byte> bytes)
	{
		while (bytes.Length > 0)
			bytes = bytes.Slice (Step (bytes));
	}

	/// <summary>
	/// The copy of the list read so far. When it ended inside a field, that field's length and the bytes that arrived
	/// are written as they were, so the reader meets the same short field.
	/// </summary>
	public byte[] Finish ()
	{
		_output.Write (_number, 0, _numberCount);
		if (_stage is Stage.Name or Stage.Picture) {
			WriteNumber (_fieldLength);
			WriteHeld ();
		}

		return _output.ToArray ();
	}

	public void Dispose ()
	{
		_output.Dispose ();
		_held.Dispose ();
	}

	int Step (ReadOnlySpan<byte> bytes)
	{
		switch (_stage) {
			case Stage.VendorLength:
				return TakeNumber (bytes, length => Copy (length, Stage.Vendor, Stage.Count));
			case Stage.Vendor:
				return CopyBytes (bytes, endsField: false);
			case Stage.Count:
				return TakeNumber (bytes, count => {
					WriteNumber (count);
					_fields = count;
					_stage = NextField ();
				});
			case Stage.FieldLength:
				return TakeNumber (bytes, BeginField);
			case Stage.Name:
				return MatchName (bytes);
			case Stage.Value:
				return CopyBytes (bytes, endsField: true);
			case Stage.Picture:
				return ProbeValue (bytes);
			default:
				StreamBytes.Write (_output, bytes);
				return bytes.Length;
		}
	}

	Stage NextField ()
	{
		if (_fields == 0)
			return Stage.Rest;
		_fields--;
		return Stage.FieldLength;
	}

	// A length past int.MaxValue fails the reader's overflow check, so the rest is copied for it to fail on.
	void Copy (uint length, Stage copying, Stage after)
	{
		WriteNumber (length);
		if (length > int.MaxValue) {
			_stage = Stage.Rest;
			return;
		}

		_left = length;
		_stage = length == 0 ? after : copying;
	}

	void BeginField (uint length)
	{
		_fieldLength = length;
		if (length > int.MaxValue) {
			WriteNumber (length);
			_stage = Stage.Rest;
			return;
		}

		_left = length;
		_nameMatched = 0;
		_held.SetLength (0);
		if (length == 0) {
			WriteNumber (0);
			_stage = NextField ();
			return;
		}

		_stage = Stage.Name;
	}

	// Holds the field's first bytes until they show whether its name is METADATA_BLOCK_PICTURE.
	int MatchName (ReadOnlySpan<byte> bytes)
	{
		var take = (int)Math.Min (bytes.Length, Math.Min (_left, PictureName.Length - _nameMatched));
		var matches = true;
		for (var i = 0; i < take && matches; i++) {
			var c = bytes[i];
			if (c is >= (byte)'a' and <= (byte)'z')
				c -= 32;
			matches = c == PictureName[_nameMatched + i];
		}

		if (!matches) {
			WriteNumber (_fieldLength);
			WriteHeld ();
			_stage = Stage.Value;
			return 0;
		}

		StreamBytes.Write (_held, bytes.Slice (0, take));
		_nameMatched += take;
		_left -= take;
		if (_nameMatched == PictureName.Length) {
			_probe = new MetadataBlockPictureProbe ();
			_holding = true;
			_stage = Stage.Picture;
			if (_left == 0)
				EndPicture ();
		} else if (_left == 0) {
			WriteNumber (_fieldLength);
			WriteHeld ();
			_stage = NextField ();
		}

		return take;
	}

	int ProbeValue (ReadOnlySpan<byte> bytes)
	{
		var take = (int)Math.Min (bytes.Length, _left);
		var piece = bytes.Slice (0, take);
		_probe!.Push (piece);
		if (_holding && _held.Length + take <= PictureName.Length + HeldValueBytes) {
			StreamBytes.Write (_held, piece);
		} else if (_holding) {
			_holding = false;
			_held.SetLength (0);
		}

		_left -= take;
		if (_probe.Rejected && _holding && _left > 0) {
			// Not a picture, whatever follows: the field is copied from here on.
			_probe = null;
			WriteNumber (_fieldLength);
			WriteHeld ();
			_stage = Stage.Value;
		} else if (_left == 0) {
			EndPicture ();
		}

		return take;
	}

	void EndPicture ()
	{
		var picture = _probe!.Finish ();
		_probe = null;
		if (picture) {
			WriteNumber (0);
		} else if (_holding) {
			WriteNumber (_fieldLength);
			WriteHeld ();
		} else {
			Lost = true;
			WriteNumber (0);
		}

		_held.SetLength (0);
		_stage = NextField ();
	}

	// Copies the rest of the vendor string or of a field. The next stage is chosen only once the last byte is in:
	// after a field it takes one from the field count, so it must not run for every piece.
	int CopyBytes (ReadOnlySpan<byte> bytes, bool endsField)
	{
		var take = (int)Math.Min (bytes.Length, _left);
		StreamBytes.Write (_output, bytes.Slice (0, take));
		_left -= take;
		if (_left == 0)
			_stage = endsField ? NextField () : Stage.Count;
		return take;
	}

	int TakeNumber (ReadOnlySpan<byte> bytes, Action<uint> done)
	{
		var take = Math.Min (bytes.Length, 4 - _numberCount);
		bytes.Slice (0, take).CopyTo (_number.AsSpan (_numberCount));
		_numberCount += take;
		if (_numberCount == 4) {
			_numberCount = 0;
			done (BinaryPrimitives.ReadUInt32LittleEndian (_number));
		}

		return take;
	}

	void WriteNumber (uint value)
	{
		Span<byte> bytes = stackalloc byte[4];
		BinaryPrimitives.WriteUInt32LittleEndian (bytes, value);
		StreamBytes.Write (_output, bytes);
	}

	void WriteHeld ()
	{
		_held.Position = 0;
		_held.CopyTo (_output);
		_held.SetLength (0);
	}
}
