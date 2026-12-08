// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Riff;

/// <summary>
/// Represents RIFF INFO metadata stored in a LIST chunk with "INFO" type.
/// This is the native metadata format for WAV files.
/// </summary>
/// <remarks>
/// LIST INFO structure:
/// - "LIST" (4 bytes)
/// - Chunk size (4 bytes, LE)
/// - "INFO" (4 bytes)
/// - Info fields: FourCC + size + null-terminated string (padded to even)
///
/// Common INFO fields:
/// - INAM = Title
/// - IART = Artist
/// - IPRD = Album/Product
/// - ICMT = Comment
/// - IGNR = Genre
/// - ICRD = Creation date (year)
/// - ITRK = Track number
/// - ISFT = Software
/// - ICOP = Copyright
/// </remarks>
public class RiffInfoTag : Tag
{
	// The fields in the order a save writes them: as read, a changed value in its field's place, a new field last.
	readonly OrderedMap<string> _fields = new (StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// The stored bytes of each field read from a file, and how surely their text is known (whether they are UTF-8,
	/// so they can share a UTF-8 list in AVI). An unchanged field is written back with exactly these bytes.
	/// </summary>
	readonly SortedDictionary<string, (string Value, byte[] Bytes, InfoTextKind Kind)> _stored = new (StringComparer.OrdinalIgnoreCase);

	/// <summary>True for a tag in CSET-aware mode (AVI and WAV, #300); false for standalone <see cref="RiffInfoTag()"/>.</summary>
	readonly bool _csetMode;

	/// <summary>The code page the file's CSET declared, for a tag in AVI or WAV CSET mode.</summary>
	InfoCharacterSet _characterSet;

	/// <summary>The CSET's wCodePage, or -1 when the file has none, for messages.</summary>
	readonly int _codePage;

	/// <summary>
	/// Creates an empty RIFF INFO tag with no declared CSET. <see cref="Parse(BinaryData)"/> reads a field as a
	/// list with no CSET (<see cref="InfoText"/>): valid UTF-8, as ffmpeg writes it, is UTF-8, and anything else is
	/// Windows-1252, as Windows writes it. Standalone <see cref="Render()"/> writes changed values by that rule;
	/// AVI and WAV file saves use <see cref="RenderWithCset"/> to emit CSET 65001 for non-ASCII text (#300).
	/// </summary>
	public RiffInfoTag ()
	{
	}

	/// <summary>
	/// Creates an empty tag in CSET-aware mode (used by AVI and WAV saves, #300), for a file whose CSET declares
	/// <paramref name="characterSet"/>.
	/// </summary>
	/// <remarks>
	/// <para>Values are decoded as <see cref="InfoText"/> describes.</para>
	/// <para>
	/// Invariant on save: every value reads back as this reader returned it, and any value it can return can be
	/// saved (#220). Changed values are encoded in the file's declared code page when they all fit it (with no CSET,
	/// or one this library does not encode, only ASCII fits); unchanged values then keep their exact
	/// bytes and the CSET is kept as it is. When a changed value does not fit:
	/// with no CSET and an unchanged value that is not UTF-8, or a CSET of a code page this library does not decode
	/// (932, 1251, ...), where each field is read on its own (UTF-8, else Windows-1252), the list keeps every unchanged
	/// value's bytes and writes the changed values by that rule, as WAV INFO does, and such a CSET is dropped; otherwise
	/// (no CSET and only ASCII or UTF-8, or a code page this library decodes: 1252, 28591, 0) the list becomes UTF-8
	/// under a CSET of code page 65001: ASCII and UTF-8 values keep their bytes, and every other
	/// value is written as the UTF-8 of the text this reader returned for it, the same text when it was decoded exactly
	/// (<see cref="InfoTextKind.Exact"/>), the text read when a byte the code page leaves undefined made it a guess
	/// (<see cref="InfoTextKind.Guess"/>).
	/// </para>
	/// </remarks>
	internal RiffInfoTag (InfoCharacterSet characterSet, int codePage = -1)
	{
		_characterSet = characterSet;
		_codePage = codePage;
		_csetMode = true;
	}

	/// <summary>
	/// INFO field ID for Title.
	/// </summary>
	public const string INAM = "INAM";

	/// <summary>
	/// INFO field ID for Artist.
	/// </summary>
	public const string IART = "IART";

	/// <summary>
	/// INFO field ID for Album/Product.
	/// </summary>
	public const string IPRD = "IPRD";

	/// <summary>
	/// INFO field ID for Comment.
	/// </summary>
	public const string ICMT = "ICMT";

	/// <summary>
	/// INFO field ID for Genre.
	/// </summary>
	public const string IGNR = "IGNR";

	/// <summary>
	/// INFO field ID for Creation Date (year).
	/// </summary>
	public const string ICRD = "ICRD";

	/// <summary>
	/// INFO field ID for Track Number.
	/// </summary>
	public const string ITRK = "ITRK";

	/// <summary>
	/// INFO field ID for Software.
	/// </summary>
	public const string ISFT = "ISFT";

	/// <summary>
	/// INFO field ID for Copyright.
	/// </summary>
	public const string ICOP = "ICOP";

	/// <summary>
	/// INFO field ID for Engineer.
	/// </summary>
	public const string IENG = "IENG";

	/// <summary>
	/// INFO field ID for Technician.
	/// </summary>
	public const string ITCH = "ITCH";

	/// <summary>
	/// INFO field ID for Keywords.
	/// </summary>
	public const string IKEY = "IKEY";

	/// <summary>
	/// INFO field ID for Subject.
	/// </summary>
	public const string ISBJ = "ISBJ";

	/// <summary>
	/// INFO field ID for Source.
	/// </summary>
	public const string ISRC = "ISRC";

	/// <inheritdoc />
	public override TagTypes TagType => TagTypes.RiffInfo;

	/// <inheritdoc />
	public override string? Title {
		get => GetField (INAM);
		set => SetField (INAM, value);
	}

	/// <inheritdoc />
	public override string? Artist {
		get => GetField (IART);
		set => SetField (IART, value);
	}

	/// <inheritdoc />
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[] Performers {
		get {
			var artist = GetField (IART);
			return string.IsNullOrEmpty (artist)
				? []
				: [artist!];
		}
		set => SetField (IART, FirstNonEmpty (value));
	}
#pragma warning restore CA1819

	/// <inheritdoc />
	public override string? Album {
		get => GetField (IPRD);
		set => SetField (IPRD, value);
	}

	/// <inheritdoc />
	public override string? Comment {
		get => GetField (ICMT);
		set => SetField (ICMT, value);
	}

	/// <inheritdoc />
	public override string? Genre {
		get => GetField (IGNR);
		set => SetField (IGNR, value);
	}

	/// <inheritdoc />
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[] Genres {
		get {
			var genre = GetField (IGNR);
			return string.IsNullOrEmpty (genre)
				? []
				: [genre!];
		}
		set => SetField (IGNR, FirstNonEmpty (value));
	}
#pragma warning restore CA1819

	/// <inheritdoc />
	public override string? Year {
		get {
			var icrd = GetField (ICRD);
			if (string.IsNullOrEmpty (icrd))
				return null;

			// ICRD can contain full date, return as-is for string format
			return icrd;
		}
		set => SetField (ICRD, value);
	}

	/// <inheritdoc />
	public override uint? Track {
		get {
			var track = GetField (ITRK);
			if (string.IsNullOrEmpty (track))
				return null;

			return uint.TryParse (track, out var t) ? t : null;
		}
		set => SetField (ITRK, value?.ToString (System.Globalization.CultureInfo.InvariantCulture));
	}

	/// <inheritdoc />
	public override string? Copyright {
		get => GetField (ICOP);
		set => SetField (ICOP, value);
	}

	/// <summary>
	/// Gets or sets the software field.
	/// </summary>
	public string? Software {
		get => GetField (ISFT);
		set => SetField (ISFT, value);
	}

	/// <summary>
	/// Gets a field value by its FourCC.
	/// </summary>
	/// <param name="fourCC">The 4-character field identifier.</param>
	/// <returns>The field value, or null if not present.</returns>
	public string? GetField (string fourCC)
	{
		return _fields.TryGetValue (fourCC, out var value) ? value : null;
	}

	/// <summary>
	/// Sets a field value by its FourCC.
	/// </summary>
	/// <param name="fourCC">The 4-character field identifier.</param>
	/// <param name="value">The value to set, or null to remove the field.</param>
	public void SetField (string fourCC, string? value)
	{
		if (string.IsNullOrEmpty (value)) {
			_fields.Remove (fourCC);
			_stored.Remove (fourCC);
		} else {
			_fields.Set (fourCC, value!);
		}
	}

	/// <inheritdoc/>
	public override bool SupportsCustomFields => true;

	/// <inheritdoc/>
	/// <remarks>
	/// The name is the four-character code of an INFO subchunk, such as <c>IENG</c> or a code of your own.
	/// Codes compare case-insensitively, as <see cref="GetField"/> compares them. An INFO subchunk holds one
	/// ZSTR (Microsoft RIFF specification, "INFO List Chunk"), so there is at most one value.
	/// </remarks>
	public override IReadOnlyList<string> GetCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!IsFourCC (name))
			return CustomFieldValues.None;
		var value = GetField (name);
		return string.IsNullOrEmpty (value) ? CustomFieldValues.None : [value!];
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Returns false for a name that is not four ASCII characters from 0x20 to 0x7E (a FOURCC, Microsoft
	/// RIFF specification, "Chunks") and for more than one value. Any text is taken, as the mapped fields take it:
	/// AVI and WAV INFO lists encode it in the file's declared code page when every changed value fits, and otherwise
	/// make the list UTF-8 under a CSET of code page 65001 (see <see cref="RiffInfoTag(InfoCharacterSet, int)"/>, #300).
	/// </remarks>
	public override bool SetCustomField (string name, params string[] values)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!IsFourCC (name) || !CustomFieldValues.TryNormalize (values, out var kept) || kept.Count > 1)
			return false;
		SetField (name, kept.Count == 0 ? null : kept[0]);
		return true;
	}

	/// <inheritdoc/>
	public override bool RemoveCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!IsFourCC (name) || !_fields.Remove (name))
			return false;
		_stored.Remove (name);
		return true;
	}

	static bool IsFourCC (string name)
	{
		if (name.Length != 4)
			return false;
		foreach (var c in name) {
			if (c < 0x20 || c > 0x7E)
				return false;
		}
		return true;
	}

	/// <summary>
	/// Gets all field identifiers present in this tag.
	/// </summary>
	public IEnumerable<string> FieldIds => _fields.InOrder ().Select (entry => entry.Key);

	/// <summary>
	/// Gets whether this tag has any fields.
	/// </summary>
	public override bool IsEmpty => _fields.Count == 0;

	/// <summary>
	/// Copies fields from a later INFO list that this tag left empty.
	/// A field already set here wins and is not overridden.
	/// </summary>
	/// <param name="later">The later list. Its values fill only missing fields.</param>
	internal void FillMissingFrom (RiffInfoTag later)
	{
		foreach (var id in later.FieldIds) {
			if (!string.IsNullOrEmpty (GetField (id)))
				continue;

			var value = later.GetField (id);
			if (string.IsNullOrEmpty (value))
				continue;
			SetField (id, value);
			if (later._stored.TryGetValue (id, out var stored))
				_stored[id] = stored;
		}
	}

	/// <summary>
	/// Clears all fields from this tag.
	/// </summary>
	public override void Clear ()
	{
		_fields.Clear ();
		_stored.Clear ();
	}

	/// <summary>
	/// Parses a RIFF INFO tag from a LIST chunk's data.
	/// </summary>
	/// <param name="data">The LIST chunk data (starting after LIST header).</param>
	/// <returns>The parsed tag, or null if invalid.</returns>
	public static RiffInfoTag? Parse (BinaryData data) => Parse (data, null);

	/// <summary>
	/// Parses a RIFF INFO tag. A <paramref name="characterSet"/> selects CSET-aware mode (used by AVI and WAV, #300;
	/// see <see cref="RiffInfoTag(InfoCharacterSet, int)"/>); null creates a standalone tag with no declared CSET.
	/// </summary>
	internal static RiffInfoTag? Parse (BinaryData data, InfoCharacterSet? characterSet, int codePage = -1)
	{
		// LIST chunk data starts with type (INFO) then fields
		if (data.Length < 4)
			return null;

		var listType = data.Slice (0, 4).ToStringLatin1 ();
		if (listType != "INFO")
			return null;

		var tag = characterSet is { } declared ? new RiffInfoTag (declared, codePage) : new RiffInfoTag ();
		var offset = 4;

		var span = data.Span;
		while (offset + 8 <= data.Length) {
			// Read field FourCC
			var fieldId = new string ([(char)span[offset], (char)span[offset + 1], (char)span[offset + 2], (char)span[offset + 3]]);
			offset += 4;

			// Read field size
			var fieldSize = data.ToUInt32LE (offset);
			offset += 4;

			// offset is positive and data.Length fits in an int, so a uint size above int.MaxValue
			// fails this comparison and is not cast. The pad is applied after the field is read.
			if ((long)offset + fieldSize > data.Length)
				break;

			// Read field value (null-terminated string, safe cast after overflow check).
			// AVI text mode copies the field once: that copy is decoded and kept as the stored bytes.
			// The field is copied once: that copy is decoded and kept as the stored bytes.
			var bytes = span.Slice (offset, (int)fieldSize).ToArray ();
			var value = InfoText.Decode (bytes, characterSet ?? InfoCharacterSet.None, out var kind);
			if (value.Length > 0)
				tag._stored[fieldId] = (value, bytes, kind);
			else
				tag._stored.Remove (fieldId);

			// A field read again keeps the first one's place and takes the last one's value.
			tag._fields.Set (fieldId, value);

			// Field size does not include the pad. Advance in long; a size near int.MaxValue must not throw.
			var next = (long)offset + fieldSize + (fieldSize & 1);
			if (next > int.MaxValue)
				break;

			offset = (int)next;
		}

		return tag;
	}

	/// <summary>
	/// True when <paramref name="other"/> holds the same fields with the same values, in the same order.
	/// A save leaves the INFO list alone when nothing changed.
	/// </summary>
	internal bool SameFieldsAs (RiffInfoTag? other)
	{
		if (other is null)
			return _fields.Count == 0;
		if (other._fields.Count != _fields.Count)
			return false;

		var mine = _fields.InOrder ();
		var theirs = other._fields.InOrder ();
		for (var i = 0; i < mine.Count; i++) {
			if (!string.Equals (mine[i].Key, theirs[i].Key, StringComparison.OrdinalIgnoreCase) || mine[i].Value != theirs[i].Value)
				return false;
		}

		return true;
	}

	bool IsUnchanged (string id, string value, out (string Value, byte[] Bytes, InfoTextKind Kind) stored) =>
		_stored.TryGetValue (id, out stored) && stored.Value == value;

	/// <summary>
	/// Renders the list under RIFF CSET rules (shared by AVI and WAV, #300).
	/// <paramref name="cset"/> says what the save does with the file's CSET chunk.
	/// </summary>
	internal BinaryData RenderWithCset (out InfoCsetWrite cset) =>
		RenderForCharacterSet (_characterSet, keepStored: true, out cset);

	/// <summary>
	/// Renders the list under RIFF CSET rules against an explicit target character set.
	/// Used by WAV when <see cref="WavFile.InfoTag"/> is not the tag parsed from that file (#300).
	/// </summary>
	internal BinaryData RenderForCharacterSet (InfoCharacterSet targetCharacterSet, bool keepStored, out InfoCsetWrite cset)
	{
		cset = InfoCsetWrite.Keep;

		var needsUtf8 = false;
		var hasGuess = false;
		foreach (var (id, value) in _fields.InOrder ()) {
			if (!keepStored || !IsUnchanged (id, value, out var stored))
				needsUtf8 |= !InfoText.CanEncode (value, targetCharacterSet);
			else
				hasGuess |= stored.Kind == InfoTextKind.Guess;
		}

		// Only a file not already in UTF-8 needs it: UTF-8 encodes every value.
		if (!needsUtf8)
			return RenderFields (targetCharacterSet, keepStored);

		// With no CSET each field is read on its own (UTF-8, else Windows-1252). The legacy bytes stay, and the changed
		// values are written by that rule, with no CSET to misdeclare the legacy ones: every value this reader returns is
		// stored and reads back the same.
		if (targetCharacterSet == InfoCharacterSet.None && hasGuess)
			return RenderFields (InfoCharacterSet.None, keepStored);

		// A code page this library does not decode (932, 1251, ...) is read by that same rule already, so dropping its
		// CSET changes nothing this library reads, and every unchanged value keeps its bytes (#220): a reader that
		// decodes the code page itself still has the original bytes, where a rewrite would leave the UTF-8 of their
		// misreading.
		if (targetCharacterSet == InfoCharacterSet.Other) {
			cset = InfoCsetWrite.Drop;
			return RenderFields (InfoCharacterSet.None, keepStored);
		}

		cset = InfoCsetWrite.Utf8;
		return RenderFields (InfoCharacterSet.Utf8, keepStored);
	}

	/// <summary>
	/// Updates the tag's declared character set after a save over the source upgrades or drops the CSET chunk,
	/// so a subsequent save agrees with a fresh read (#300).
	/// </summary>
	internal void AdoptCharacterSet (InfoCharacterSet characterSet)
	{
		_characterSet = characterSet;
		if (characterSet == InfoCharacterSet.Utf8 || _fields.Count == 0) {
			_stored.Clear ();
			return;
		}

		if (characterSet == InfoCharacterSet.None) {
			// Rebuild _stored to match the bytes RenderFields(None, keepStored: true) just wrote and how a fresh read decodes them.
			var refreshed = new List<(string Id, (string Value, byte[] Bytes, InfoTextKind Kind) Entry)> (_fields.Count);
			foreach (var (id, value) in _fields.InOrder ()) {
				if (string.IsNullOrEmpty (id) || id.Length != 4)
					continue;
				var bytes = IsUnchanged (id, value, out var stored)
					? stored.Bytes
					: InfoText.EncodeByReadRule (value);
				var decoded = InfoText.Decode (bytes, InfoCharacterSet.None, out var kind);
				if (decoded.Length > 0)
					refreshed.Add ((id, (decoded, bytes, kind)));
			}
			_stored.Clear ();
			for (var i = 0; i < refreshed.Count; i++)
				_stored[refreshed[i].Id] = refreshed[i].Entry;
		}
	}

	/// <summary>
	/// Renders the list in CSET-aware mode, keeping the invariant on <see cref="RiffInfoTag(InfoCharacterSet, int)"/>.
	/// <paramref name="cset"/> says what the save does with the file's CSET chunk.
	/// </summary>
	internal BinaryData RenderAvi (out InfoCsetWrite cset)
	{
		if (!_csetMode)
			throw new InvalidOperationException ("Not a CSET-mode RIFF INFO tag.");
		return RenderWithCset (out cset);
	}

	/// <inheritdoc />
	/// <remarks>In CSET-aware mode this is the list <see cref="RenderWithCset"/> writes.</remarks>
	public override BinaryData Render ()
	{
		if (_fields.Count == 0)
			return BinaryData.Empty;
		return _csetMode ? RenderWithCset (out _) : RenderFields (InfoCharacterSet.None, keepStored: true);
	}

	BinaryData RenderFields (InfoCharacterSet target, bool keepStored)
	{
		if (_fields.Count == 0)
			return BinaryData.Empty;

		var encodedFields = new List<(string Id, byte[] Bytes)> (_fields.Count);
		var fieldsSize = 4; // "INFO" type
		foreach (var (id, value) in _fields.InOrder ()) {
			if (string.IsNullOrEmpty (id) || id.Length != 4)
				continue;

			// An unchanged value keeps its bytes, except a legacy value (decoded exactly, or a guess) in a list that
			// became UTF-8: that one is written as the UTF-8 of the text read (#220).
			var bytes = keepStored && IsUnchanged (id, value, out var stored)
					&& !(stored.Kind is InfoTextKind.Exact or InfoTextKind.Guess && target == InfoCharacterSet.Utf8 && _characterSet != InfoCharacterSet.Utf8)
				? stored.Bytes
				: target != InfoCharacterSet.None ? InfoText.Encode (value, target) : InfoText.EncodeByReadRule (value);
			encodedFields.Add ((id, bytes));
			fieldsSize += 8 + bytes.Length + (bytes.Length & 1);
		}

		using var builder = new BinaryDataBuilder (8 + fieldsSize);
		builder.AddStringLatin1 ("LIST");
		builder.AddUInt32LE ((uint)fieldsSize);
		builder.AddStringLatin1 ("INFO");
		foreach (var (id, bytes) in encodedFields) {
			builder.AddStringLatin1 (id);
			builder.AddUInt32LE ((uint)bytes.Length);
			builder.Add (bytes);
			if ((bytes.Length & 1) != 0)
				builder.Add (0);
		}

		return builder.ToBinaryData ();
	}
}
