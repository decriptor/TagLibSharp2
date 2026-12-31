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
	readonly Dictionary<string, (string Value, byte[] Bytes, InfoTextKind Kind)> _stored = new (StringComparer.OrdinalIgnoreCase);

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

	// A four-character code (RIFF "Chunks"): four printable ASCII characters, the IDs the custom-field API takes.
	static bool IsFourCC (string? name) => IsFourBytes (name, '\x20', '\x7E');

	// An ID a list can hold: four characters of one byte each, which is every ID a read gives (Parse), so a save writes
	// a stored field whatever bytes its ID has, as the file held it.
	static bool IsListId (string? name) => IsFourBytes (name, '\0', '\xFF');

	static bool IsFourBytes (string? name, char low, char high)
	{
		if (name is not { Length: 4 })
			return false;
		foreach (var c in name) {
			if (c < low || c > high)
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
	/// Whether a save writes a list for this tag: a field whose ID is four one-byte characters, as an INFO list holds
	/// (RenderFields leaves the others out). A tag of only other IDs writes no list, and so no CSET for one (#300).
	/// </summary>
	internal bool WritesAList {
		get {
			foreach (var (id, _) in _fields.InOrder ()) {
				if (IsListId (id))
					return true;
			}
			return false;
		}
	}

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
	/// Merges a later INFO list into this tag as one list holding the fields of both reads (<see cref="Parse(BinaryData)"/>):
	/// a field the later list holds, an empty one too, takes its value and its stored bytes, in the place of the field
	/// already read. ffprobe and ExifTool show the last list's value (#330). Used by WAV; AVI reads with
	/// <see cref="FillMissingFrom"/>.
	/// </summary>
	/// <param name="later">The later list.</param>
	internal void MergeLater (RiffInfoTag later)
	{
		foreach (var (id, value) in later._fields.InOrder ()) {
			_fields.Set (id, value);
			// Every field a read holds has its stored bytes (Parse).
			_stored[id] = later._stored[id];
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
			// A field with no text keeps its bytes too: unchanged, it is written back as it was.
			tag._stored[fieldId] = (value, bytes, kind);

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
	/// True when <paramref name="other"/> holds the same fields a list holds, with the same values, in the same order.
	/// A save leaves the INFO list alone when nothing changed; a field no list holds is not written, so it changes
	/// nothing.
	/// </summary>
	internal bool SameFieldsAs (RiffInfoTag? other)
	{
		var mine = ListFields ();
		var theirs = other?.ListFields () ?? [];
		if (theirs.Count != mine.Count)
			return false;

		for (var i = 0; i < mine.Count; i++) {
			if (!string.Equals (mine[i].Key, theirs[i].Key, StringComparison.OrdinalIgnoreCase) || mine[i].Value != theirs[i].Value)
				return false;
		}

		return true;
	}

	// The fields a save writes, in order: those whose ID a list holds.
	List<KeyValuePair<string, string>> ListFields ()
	{
		var fields = new List<KeyValuePair<string, string>> (_fields.Count);
		foreach (var (id, value) in _fields.InOrder ()) {
			if (IsListId (id))
				fields.Add (new KeyValuePair<string, string> (id, value));
		}
		return fields;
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
			// A field RenderFields does not write (its ID is not four one-byte characters) asks nothing of the CSET.
			if (!IsListId (id))
				continue;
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
		// misreading. With no such value left (every unchanged one ASCII), nothing needs the old bytes, and the list is
		// written as UTF-8 with CSET 65001 like any other (#300).
		if (targetCharacterSet == InfoCharacterSet.Other && hasGuess) {
			cset = InfoCsetWrite.Drop;
			return RenderFields (InfoCharacterSet.None, keepStored);
		}

		cset = InfoCsetWrite.Utf8;
		return RenderFields (InfoCharacterSet.Utf8, keepStored);
	}

	/// <summary>The character set the tag's values were read in or last saved as.</summary>
	internal InfoCharacterSet CharacterSet => _characterSet;

	/// <summary>
	/// Whether, after a save over the source that wrote <paramref name="writtenList"/> (the whole LIST chunk, or nothing)
	/// and left the file declaring <paramref name="after"/>, the tag holds anything that would make its next save differ
	/// from a fresh read's, so <see cref="SettleTo"/> has something to do: the character set changed, or the tag and a
	/// fresh read disagree on a field where either holds bytes a save keeps rather than writes anew (padding, legacy
	/// bytes) or text read by guess, which steers the CSET a save writes. A field both hold as plain text the save would
	/// write anyway makes no difference, so a save that changes a plain value settles nothing and reads nothing back (#300).
	/// </summary>
	internal bool NeedsSettle (BinaryData writtenList, InfoCharacterSet after)
	{
		if (after != _characterSet)
			return true;
		var fresh = Fresh (writtenList, after);
		foreach (var pair in _stored) {
			var held = pair.Value;
			fresh.TryGetValue (pair.Key, out var read);
			if (!Same (held, read) && (Special (held, after) || (read.Bytes is not null && Special (read, after))))
				return true;
		}

		foreach (var pair in fresh) {
			if (!_stored.ContainsKey (pair.Key) && Special (pair.Value, after))
				return true;
		}

		return false;
	}

	// The stored fields a fresh read of the written list holds.
	static Dictionary<string, (string Value, byte[] Bytes, InfoTextKind Kind)> Fresh (BinaryData writtenList, InfoCharacterSet after) =>
		writtenList.Length > 8 && Parse (writtenList.Slice (8), after) is { } fresh
			? fresh._stored
			: new (StringComparer.OrdinalIgnoreCase);

	static bool Same ((string Value, byte[] Bytes, InfoTextKind Kind) a, (string Value, byte[] Bytes, InfoTextKind Kind) b) =>
		a.Bytes is not null && b.Bytes is not null && a.Kind == b.Kind && a.Value == b.Value && a.Bytes.AsSpan ().SequenceEqual (b.Bytes);

	// A stored field that changes what a save writes. A save asks three things of an unchanged field
	// (RenderForCharacterSet): whether it was read by guess, whether its bytes are other than a save writes for its value
	// (kept rather than written anew), and whether the character set can encode it (only a changed one that cannot asks
	// for UTF-8, so held and fresh decide the CSET apart when only one holds it as stored).
	static bool Special ((string Value, byte[] Bytes, InfoTextKind Kind) entry, InfoCharacterSet after) =>
		entry.Kind == InfoTextKind.Guess
			|| !InfoText.CanEncode (entry.Value, after)
			|| !entry.Bytes.AsSpan ().SequenceEqual (Encoded (entry.Value, after));

	/// <summary>
	/// What the tag holds after a save over its source wrote <paramref name="writtenList"/> (the whole LIST chunk, or
	/// nothing) and left the file declaring <paramref name="after"/>: the character set and stored bytes a fresh read of
	/// the saved file has, each field's bytes as written, so the next save writes what that read's save writes (#300).
	/// WAV and AVI settle by this one rule.
	/// </summary>
	internal void SettleTo (BinaryData writtenList, InfoCharacterSet after)
	{
		_characterSet = after;
		// The list as RenderFields writes it: LIST, its size, then INFO and the fields, which a read parses.
		var fresh = Fresh (writtenList, after);
		_stored.Clear ();
		foreach (var pair in fresh)
			_stored[pair.Key] = pair.Value;
	}

	// The bytes a save writes for a value it does not keep as stored: the value in the target character set, or by the
	// read rule when the list has no CSET (RenderFields).
	static byte[] Encoded (string value, InfoCharacterSet target) =>
		target != InfoCharacterSet.None ? InfoText.Encode (value, target) : InfoText.EncodeByReadRule (value);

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
			if (!IsListId (id))
				continue;

			// An unchanged value keeps its bytes, except a legacy value (decoded exactly, or a guess) in a list that
			// became UTF-8: that one is written as the UTF-8 of the text read (#220).
			var bytes = keepStored && IsUnchanged (id, value, out var stored)
					&& !(stored.Kind is InfoTextKind.Exact or InfoTextKind.Guess && target == InfoCharacterSet.Utf8 && _characterSet != InfoCharacterSet.Utf8)
				? stored.Bytes
				: Encoded (value, target);
			encodedFields.Add ((id, bytes));
			fieldsSize += 8 + bytes.Length + (bytes.Length & 1);
		}

		// No field to write is no list, not an empty one.
		if (encodedFields.Count == 0)
			return BinaryData.Empty;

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

/// <summary>
/// What a WAV or AVI save did with the INFO list, for the tag to settle by after a save over its source
/// (<see cref="RiffInfoTag.SettleTo"/>): the CSET decision, whether the save wrote the list anew, the list it wrote
/// (the whole LIST chunk, or nothing when it wrote none), and the character set the saved file declares.
/// </summary>
internal readonly record struct InfoWrite (InfoCsetWrite Cset, bool Rewrote, BinaryData List, InfoCharacterSet After)
{
	/// <summary>A save that left the list and the CSET as they were.</summary>
	public static InfoWrite Unchanged (InfoCharacterSet characterSet) => new (InfoCsetWrite.Keep, false, BinaryData.Empty, characterSet);
}
