// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests;

/// <summary>
/// MP4 codec types for test data generation.
/// </summary>
public enum Mp4CodecType
{
	Aac,
	Alac
}

/// <summary>
/// MP4 picture types for cover art.
/// </summary>
public enum Mp4PictureType
{
	Jpeg = 13,
	Png = 14
}

public static partial class TestBuilders
{
	/// <summary>
	/// Builders for MP4/M4A file test data.
	/// </summary>
	/// <remarks>
	/// MP4 uses ISO Base Media File Format (ISO 14496-12).
	/// Structure: ftyp + moov (with metadata in udta/meta/ilst) + mdat
	/// </remarks>
	public static class Mp4
	{
		/// <summary>
		/// Creates a basic MP4 box with type and data.
		/// </summary>
		/// <param name="boxType">4-character box type (e.g., "ftyp", "moov").</param>
		/// <param name="data">Box data content.</param>
		/// <returns>Complete box bytes (8-byte header + data).</returns>
		public static byte[] CreateBox (string boxType, byte[] data)
		{
			using var builder = new BinaryDataBuilder ();
			var size = 8 + data.Length;

			// Size (32-bit big-endian)
			builder.AddUInt32BE ((uint)size);

			// Type (4-character code)
			builder.AddStringLatin1 (boxType);

			// Data
			builder.Add (data);

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 box with extended size (64-bit).
		/// </summary>
		public static byte[] CreateExtendedSizeBox (string boxType, byte[] data) =>
			CreateExtendedSizeBox (boxType, 16UL + (ulong)data.Length, data);

		/// <summary>
		/// Creates an MP4 box whose 16-byte header (size 1, type, 64-bit largesize) declares
		/// <paramref name="declaredSize"/>, whatever the length of <paramref name="data"/>
		/// (ISO/IEC 14496-12 section 4.2).
		/// </summary>
		public static byte[] CreateExtendedSizeBox (string boxType, ulong declaredSize, byte[] data)
		{
			using var builder = new BinaryDataBuilder ();

			// Size = 1 (indicates extended size follows)
			builder.AddUInt32BE (1);

			// Type
			builder.AddStringLatin1 (boxType);

			// Extended size (64-bit)
			builder.AddUInt64BE (declaredSize);

			// Data
			builder.Add (data);

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 box whose 32-bit size field declares <paramref name="declaredSize"/>, whatever the length of
		/// <paramref name="data"/> (ISO/IEC 14496-12 section 4.2).
		/// </summary>
		public static byte[] CreateBoxWithDeclaredSize (uint declaredSize, string boxType, byte[] data)
		{
			using var builder = new BinaryDataBuilder ();
			builder.AddUInt32BE (declaredSize);
			builder.AddStringLatin1 (boxType);
			builder.Add (data);
			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a full box: the box header, a version byte, 24-bit flags, then <paramref name="data"/>
		/// (ISO/IEC 14496-12 section 4.2).
		/// </summary>
		public static byte[] CreateFullBox (string boxType, byte version, uint flags, byte[] data)
		{
			var body = new byte[4 + data.Length];
			body[0] = version;
			body[1] = (byte)((flags >> 16) & 0xFF);
			body[2] = (byte)((flags >> 8) & 0xFF);
			body[3] = (byte)(flags & 0xFF);
			data.CopyTo (body, 4);
			return CreateBox (boxType, body);
		}

		/// <summary>
		/// The four bytes of a box or atom type, one byte per character (ISO/IEC 14496-12 section 4.2). A
		/// character such as the copyright sign in an iTunes atom name is its Latin-1 byte.
		/// </summary>
		public static byte[] CreateFourCc (string boxType) => Encoding.Latin1.GetBytes (boxType);

		/// <summary>
		/// Creates an MP4 box with size=0 (extends to EOF).
		/// </summary>
		public static byte[] CreateBoxWithSizeZero (string boxType, byte[] data)
		{
			using var builder = new BinaryDataBuilder ();

			// Size = 0 (extends to EOF)
			builder.AddUInt32BE (0);

			// Type
			builder.AddStringLatin1 (boxType);

			// Data
			builder.Add (data);

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a minimal valid M4A file with specified codec.
		/// </summary>
		public static byte[] CreateMinimalM4a (Mp4CodecType codec)
		{
			using var builder = new BinaryDataBuilder ();

			// ftyp box
			builder.Add (CreateFtyp ("M4A "));

			// moov box with minimal structure
			var moovContent = CreateMinimalMoov (codec);
			builder.Add (CreateBox ("moov", moovContent));

			// mdat box (empty)
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an ftyp box (ISO/IEC 14496-12 section 4.3): the major brand, the minor version, then the compatible
		/// brands, which are the major brand alone when none is given. Brands are padded or cut to four characters.
		/// </summary>
		public static byte[] CreateFtyp (string majorBrand, uint minorVersion = 0, params string[] compatibleBrands)
		{
			using var builder = new BinaryDataBuilder ();

			// Major brand (4 bytes)
			builder.AddStringLatin1 (majorBrand.PadRight (4)[..4]);

			// Minor version
			builder.AddUInt32BE (minorVersion);

			// Compatible brands (just major brand for simplicity)
			if (compatibleBrands.Length == 0)
				compatibleBrands = [majorBrand];

			foreach (var brand in compatibleBrands)
				builder.AddStringLatin1 (brand.PadRight (4)[..4]);

			return CreateBox ("ftyp", builder.ToArray ());
		}

		/// <summary>
		/// Creates minimal moov box content.
		/// </summary>
		static byte[] CreateMinimalMoov (Mp4CodecType codec)
		{
			using var builder = new BinaryDataBuilder ();

			// mvhd box
			builder.Add (CreateMvhd (1000, 44100)); // 1000 ticks at 44100 Hz

			// trak box
			builder.Add (CreateTrak (codec));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an mvhd (movie header) box (ISO/IEC 14496-12 section 8.2.2): version 0 holds 32-bit times and
		/// duration, version 1 holds 64-bit ones. Rate 1.0, volume 1.0, the unity matrix, and
		/// <paramref name="nextTrackId"/> as the next track ID.
		/// </summary>
		public static byte[] CreateMvhd (ulong duration, uint timescale, byte version = 0, uint nextTrackId = 2)
		{
			using var builder = new BinaryDataBuilder ();

			// Version (1 byte) + flags (3 bytes)
			builder.AddUInt32BE ((uint)version << 24);

			if (version == 0) {
				// Creation time
				builder.AddUInt32BE (0);

				// Modification time
				builder.AddUInt32BE (0);

				// Timescale
				builder.AddUInt32BE (timescale);

				// Duration
				builder.AddUInt32BE ((uint)duration);
			} else {
				builder.AddUInt64BE (0);
				builder.AddUInt64BE (0);
				builder.AddUInt32BE (timescale);
				builder.AddUInt64BE (duration);
			}

			// Rate (1.0 = 0x00010000)
			builder.AddUInt32BE (0x00010000);

			// Volume (1.0 = 0x0100)
			builder.AddUInt16BE (0x0100);

			// Reserved (10 bytes)
			builder.AddZeros (10);

			// Matrix (9 x 32-bit values - unity matrix)
			builder.AddUInt32BE (0x00010000); builder.AddZeros (4); builder.AddZeros (4);
			builder.AddZeros (4); builder.AddUInt32BE (0x00010000); builder.AddZeros (4);
			builder.AddZeros (4); builder.AddZeros (4); builder.AddUInt32BE (0x40000000);

			// Pre-defined (24 bytes)
			builder.AddZeros (24);

			// Next track ID
			builder.AddUInt32BE (nextTrackId);

			return CreateBox ("mvhd", builder.ToArray ());
		}

		/// <summary>
		/// Creates an MP4 file with specified ftyp brand.
		/// </summary>
		public static byte[] CreateWithFtyp (string brand)
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp (brand));
			builder.Add (CreateBox ("moov", CreateMinimalMoov (Mp4CodecType.Aac)));
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file without moov box.
		/// </summary>
		public static byte[] CreateWithoutMoov ()
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp ("M4A "));
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file without ilst (metadata) box.
		/// </summary>
		public static byte[] CreateWithoutIlst ()
		{
			return CreateMinimalM4a (Mp4CodecType.Aac);
		}

		/// <summary>
		/// Creates an MP4 file with metadata.
		/// </summary>
		public static byte[] CreateWithMetadata (string? title = null, string? artist = null, string? album = null)
		{
			var atoms = new List<byte[]> ();
			if (title is not null)
				atoms.Add (CreateTextAtom ("©nam", title));
			if (artist is not null)
				atoms.Add (CreateTextAtom ("©ART", artist));
			if (album is not null)
				atoms.Add (CreateTextAtom ("©alb", album));

			return CreateWithIlstAtoms ([.. atoms]);
		}

		/// <summary>
		/// Creates the hdlr box of an iTunes-style meta box (ISO/IEC 14496-12 section 8.4.3): handler "mdir",
		/// manufacturer "appl", an empty name.
		/// </summary>
		public static byte[] CreateMetaHdlr () =>
			CreateHdlr ("mdir", reserved: [.. "appl"u8, 0, 0, 0, 0, 0, 0, 0, 0]);

		/// <summary>
		/// Creates a text atom (like ©nam, ©ART).
		/// </summary>
		static byte[] CreateTextAtom (string atomName, string value) =>
			CreateIlstChild (atomName, 1, Encoding.UTF8.GetBytes (value));

		/// <summary>
		/// Creates an MP4 file with a single metadata atom.
		/// </summary>
		public static byte[] CreateWithAtom (string atomName, string value) =>
			CreateWithIlstAtoms (CreateTextAtom (atomName, value));

		/// <summary>
		/// Creates an MP4 file with an optional text genre and an optional gnre code.
		/// </summary>
		/// <param name="textGenre">UTF-8 genre stored in ©gen, or null to omit that atom.</param>
		/// <param name="gnre">1-based ID3v1 code stored as a 16-bit big-endian gnre value, or null to omit that atom.</param>
		/// <param name="gnreType">Type indicator on the gnre data atom. Zero is the usual implicit code.</param>
		public static byte[] CreateWithGenres (string? textGenre = null, int? gnre = null, int gnreType = 0)
		{
			var atoms = new List<byte[]> ();
			if (textGenre is not null)
				atoms.Add (CreateTextAtom ("©gen", textGenre));
			if (gnre is not null)
				atoms.Add (CreateGnreAtom ((ushort)gnre.Value, gnreType));

			return CreateWithIlstAtoms (atoms.ToArray ());
		}

		/// <summary>
		/// Creates an MP4 file whose ilst contains <paramref name="atoms"/> in order.
		/// </summary>
		/// <param name="atoms">Complete ilst child boxes.</param>
		public static byte[] CreateWithIlstAtoms (params byte[][] atoms)
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp ("M4A "));

			using var moovContent = new BinaryDataBuilder ();
			moovContent.Add (CreateMvhd (44100, 44100));
			moovContent.Add (CreateTrak (Mp4CodecType.Aac));

			using var udtaContent = new BinaryDataBuilder ();
			using var metaContent = new BinaryDataBuilder ();
			metaContent.AddUInt32BE (0);
			metaContent.Add (CreateMetaHdlr ());

			using var ilstContent = new BinaryDataBuilder ();
			if (atoms is not null) {
				foreach (var atom in atoms)
					ilstContent.Add (atom);
			}

			metaContent.Add (CreateBox ("ilst", ilstContent.ToArray ()));
			udtaContent.Add (CreateBox ("meta", metaContent.ToArray ()));
			moovContent.Add (CreateBox ("udta", udtaContent.ToArray ()));

			builder.Add (CreateBox ("moov", moovContent.ToArray ()));
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file whose udta/meta uses the QuickTime "mdta" handler: a keys atom
		/// names each item, and each ilst child's type is a 1-based index into those keys.
		/// </summary>
		/// <param name="keys">Key values, all in the "mdta" namespace.</param>
		/// <param name="items">ilst children (see <see cref="CreateMdtaItem"/>).</param>
		public static byte[] CreateWithMdtaIlst (string[] keys, params byte[][] items) =>
			CreateWithKeyedIlst ("mdta", keys, items);

		/// <summary>
		/// Creates an MP4 file whose udta/meta has a keys atom and the given handler type.
		/// </summary>
		public static byte[] CreateWithKeyedIlst (string handler, string[] keys, params byte[][] items) =>
			CreateWithKeyedMeta (handler, KeysPayload (keys), items, inMovie: false, udtaExtra: null);

		/// <summary>
		/// Creates the payload of a keys atom: version and flags, entry count, then size + namespace + value
		/// for each key, all in the "mdta" namespace.
		/// </summary>
		public static byte[] KeysPayload (params string[] keys)
		{
			var entries = new (string, byte[])[keys.Length];
			for (var i = 0; i < keys.Length; i++)
				entries[i] = ("mdta", Encoding.UTF8.GetBytes (keys[i]));
			return KeysPayload (entries);
		}

		/// <summary>
		/// Creates the payload of a keys atom with an explicit namespace per key.
		/// </summary>
		public static byte[] KeysPayload (params (string Namespace, byte[] Value)[] keys)
		{
			using var keysContent = new BinaryDataBuilder ();
			keysContent.AddUInt32BE (0);
			keysContent.AddUInt32BE ((uint)keys.Length);
			foreach (var (ns, value) in keys) {
				keysContent.AddUInt32BE ((uint)(8 + value.Length));
				keysContent.AddStringLatin1 (ns);
				keysContent.Add (value);
			}

			return keysContent.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file with a keyed meta. <paramref name="inMovie"/> puts it in moov/meta as
		/// QuickTime does (a plain atom, no version and flags); otherwise it is udta/meta as ffmpeg
		/// writes it (a full atom). <paramref name="udtaExtra"/> adds a udta holding those bytes.
		/// </summary>
		public static byte[] CreateWithKeyedMeta (string handler, byte[]? keysPayload, byte[][] items, bool inMovie, byte[]? udtaExtra, byte[]? metaTail = null, bool udtaFirst = false)
		{
			using var builder = new BinaryDataBuilder ();
			builder.Add (CreateFtyp ("M4A "));

			using var moovContent = new BinaryDataBuilder ();
			moovContent.Add (CreateMvhd (44100, 44100));
			moovContent.Add (CreateTrak (Mp4CodecType.Aac));

			using var hdlr = new BinaryDataBuilder ();
			hdlr.AddUInt32BE (0);
			hdlr.AddUInt32BE (0);
			hdlr.AddStringLatin1 (handler);
			hdlr.AddZeros (12);
			hdlr.Add ((byte)0);

			using var ilstContent = new BinaryDataBuilder ();
			foreach (var item in items)
				ilstContent.Add (item);

			using var metaContent = new BinaryDataBuilder ();
			if (!inMovie)
				metaContent.AddUInt32BE (0);
			metaContent.Add (CreateBox ("hdlr", hdlr.ToArray ()));
			if (keysPayload is not null)
				metaContent.Add (CreateBox ("keys", keysPayload));
			metaContent.Add (CreateBox ("ilst", ilstContent.ToArray ()));
			if (metaTail is not null)
				metaContent.Add (metaTail);
			var meta = CreateBox ("meta", metaContent.ToArray ());

			if (inMovie) {
				if (udtaExtra is not null && udtaFirst)
					moovContent.Add (CreateBox ("udta", udtaExtra));
				moovContent.Add (meta);
				if (udtaExtra is not null && !udtaFirst)
					moovContent.Add (CreateBox ("udta", udtaExtra));
			} else {
				moovContent.Add (CreateBox ("udta", [.. udtaExtra ?? [], .. meta]));
			}

			builder.Add (CreateBox ("moov", moovContent.ToArray ()));
			builder.Add (CreateBox ("mdat", new byte[4]));
			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an mdta ilst item: its type is the 1-based key index, and it holds one UTF-8 data atom.
		/// </summary>
		public static byte[] CreateMdtaItem (uint keyIndex, string value) =>
			CreateMdtaItem (keyIndex, 1, Encoding.UTF8.GetBytes (value));

		/// <summary>
		/// Creates an mdta ilst item holding one data atom with the given type code.
		/// </summary>
		public static byte[] CreateMdtaItem (uint keyIndex, int typeIndicator, byte[] payload)
		{
			var type = new string ([(char)(keyIndex >> 24), (char)((keyIndex >> 16) & 0xFF), (char)((keyIndex >> 8) & 0xFF), (char)(keyIndex & 0xFF)]);
			return CreateIlstChild (type, typeIndicator, payload);
		}

		/// <summary>
		/// Creates an ilst child that holds one data atom.
		/// </summary>
		/// <param name="name">4-character atom name.</param>
		/// <param name="typeIndicator">Data-atom type code stored in the flags field.</param>
		/// <param name="payload">Bytes after the locale field.</param>
		/// <param name="locale">Locale field. Zero is the usual value.</param>
		public static byte[] CreateIlstChild (string name, int typeIndicator, byte[] payload, uint locale = 0)
		{
			using var dataContent = new BinaryDataBuilder ();
			dataContent.AddUInt32BE ((uint)typeIndicator);
			dataContent.AddUInt32BE (locale);
			dataContent.Add (payload);

			using var child = new BinaryDataBuilder ();
			child.Add (CreateBox ("data", dataContent.ToArray ()));
			return CreateBox (name, child.ToArray ());
		}

		/// <summary>
		/// Creates a gnre atom whose data payload is a 16-bit big-endian genre code.
		/// </summary>
		static byte[] CreateGnreAtom (ushort code, int typeIndicator = 0)
		{
			return CreateIlstChild ("gnre", typeIndicator, new byte[] { (byte)(code >> 8), (byte)code });
		}

		/// <summary>
		/// Creates an MP4 file with track number.
		/// </summary>
		public static byte[] CreateWithTrackNumber (uint track, uint total) =>
			CreateWithIlstAtoms (CreateTrackAtom (track, total));

		/// <summary>
		/// Creates trkn atom.
		/// </summary>
		static byte[] CreateTrackAtom (uint track, uint total) =>
			CreateIlstChild ("trkn", 0, [0, 0, (byte)(track >> 8), (byte)track, (byte)(total >> 8), (byte)total, 0, 0]);

		/// <summary>
		/// Creates an MP4 file with disc number.
		/// </summary>
		public static byte[] CreateWithDiscNumber (uint disc, uint total) =>
			CreateWithIlstAtoms (CreateDiscAtom (disc, total));

		/// <summary>
		/// Creates disk atom.
		/// </summary>
		static byte[] CreateDiscAtom (uint disc, uint total) =>
			CreateIlstChild ("disk", 0, [0, 0, (byte)(disc >> 8), (byte)disc, (byte)(total >> 8), (byte)total]);

		/// <summary>
		/// Creates an MP4 file with cover art.
		/// </summary>
		public static byte[] CreateWithCoverArt (byte[] imageData, Mp4PictureType type)
			=> CreateWithCoverArt (imageData, (int)type);

		/// <summary>
		/// Creates an MP4 file with cover art using an explicit data-atom type code.
		/// </summary>
		/// <param name="imageData">Image bytes stored in the covr data atom.</param>
		/// <param name="typeIndicator">Type code. 13 is JPEG, 14 is PNG, 0 is implicit.</param>
		public static byte[] CreateWithCoverArt (byte[] imageData, int typeIndicator)
		{
			return CreateWithIlstAtoms (CreateCovrAtom (imageData, typeIndicator));
		}

		/// <summary>
		/// Creates covr atom.
		/// </summary>
		public static byte[] CreateCovrAtom (byte[] imageData, int typeIndicator) =>
			CreateIlstChild ("covr", typeIndicator, imageData);

		/// <summary>
		/// Creates an MP4 file with freeform tag.
		/// </summary>
		public static byte[] CreateWithFreeformTag (string domain, string name, string value) =>
			CreateWithIlstAtoms (CreateFreeformAtom (domain, name, value));

		/// <summary>
		/// Creates ---- (freeform) atom: a mean box, a name box and a text data box with the given locale.
		/// </summary>
		public static byte[] CreateFreeformAtom (string domain, string name, string value, uint locale = 0) =>
			CreateFreeformAtom (domain, name, 1, Encoding.UTF8.GetBytes (value), locale);

		/// <summary>
		/// Creates ---- (freeform) atom: a mean box, a name box and one data box of the given type.
		/// </summary>
		/// <param name="domain">The mean.</param>
		/// <param name="name">The name.</param>
		/// <param name="typeIndicator">Data-atom type code, which has three bytes: 1 is UTF-8, 21 a signed integer.</param>
		/// <param name="payload">Bytes after the locale field.</param>
		/// <param name="locale">Locale field. Zero is the usual value.</param>
		public static byte[] CreateFreeformAtom (string domain, string name, int typeIndicator, byte[] payload, uint locale = 0)
		{
			if (typeIndicator is < 0 or > 0xFFFFFF)
				throw new ArgumentOutOfRangeException (nameof (typeIndicator), typeIndicator, "A data atom's type has three bytes.");

			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFreeformMeanAndName (domain, name));

			// data box
			using var dataContent = new BinaryDataBuilder ();
			dataContent.AddUInt32BE ((uint)typeIndicator);
			dataContent.AddUInt32BE (locale);
			dataContent.Add (payload);
			builder.Add (CreateBox ("data", dataContent.ToArray ()));

			return CreateBox ("----", builder.ToArray ());
		}

		/// <summary>
		/// Creates a ---- (freeform) atom that has its mean and name boxes and no data box.
		/// </summary>
		public static byte[] CreateFreeformAtomWithoutData (string domain, string name) =>
			CreateBox ("----", CreateFreeformMeanAndName (domain, name));

		static byte[] CreateFreeformMeanAndName (string domain, string name)
		{
			using var builder = new BinaryDataBuilder ();

			// mean box
			using var meanContent = new BinaryDataBuilder ();
			meanContent.AddUInt32BE (0);
			meanContent.Add (Encoding.UTF8.GetBytes (domain));
			builder.Add (CreateBox ("mean", meanContent.ToArray ()));

			// name box
			using var nameContent = new BinaryDataBuilder ();
			nameContent.AddUInt32BE (0);
			nameContent.Add (Encoding.UTF8.GetBytes (name));
			builder.Add (CreateBox ("name", nameContent.ToArray ()));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file with audio data.
		/// </summary>
		public static byte[] CreateWithAudioData (byte[] audioData)
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp ("M4A "));
			builder.Add (CreateBox ("moov", CreateMinimalMoov (Mp4CodecType.Aac)));
			builder.Add (CreateBox ("mdat", audioData));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file with specified duration.
		/// </summary>
		public static byte[] CreateWithDuration (TimeSpan duration)
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp ("M4A "));

			var timescale = 44100u;
			var durationUnits = (ulong)(duration.TotalSeconds * timescale);

			using var moovContent = new BinaryDataBuilder ();
			moovContent.Add (CreateMvhd (durationUnits, timescale));
			moovContent.Add (CreateTrakWithProperties (Mp4CodecType.Aac, 44100, 2, 16, 128, timescale, durationUnits));

			builder.Add (CreateBox ("moov", moovContent.ToArray ()));
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file with audio properties.
		/// </summary>
		public static byte[] CreateWithAudioProperties (Mp4CodecType codec, int sampleRate, int channels, int bitrate)
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp ("M4A "));

			var timescale = (uint)sampleRate;
			var duration = timescale; // 1 second

			using var moovContent = new BinaryDataBuilder ();
			moovContent.Add (CreateMvhd (duration, timescale));
			moovContent.Add (CreateTrakWithProperties (codec, sampleRate, channels, 16, bitrate));

			builder.Add (CreateBox ("moov", moovContent.ToArray ()));
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file with invalid timescale (0).
		/// </summary>
		public static byte[] CreateWithInvalidTimescale ()
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp ("M4A "));

			using var moovContent = new BinaryDataBuilder ();
			moovContent.Add (CreateMvhd (44100, 0)); // Invalid: timescale=0
			moovContent.Add (CreateTrakWithProperties (Mp4CodecType.Aac, 44100, 2, 16, 128, mdhdTimescale: 0, mdhdDuration: 44100));

			builder.Add (CreateBox ("moov", moovContent.ToArray ()));
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file without mdia box.
		/// </summary>
		public static byte[] CreateWithoutMdia ()
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp ("M4A "));

			using var moovContent = new BinaryDataBuilder ();
			moovContent.Add (CreateMvhd (44100, 44100));

			// trak without mdia: an empty trak
			moovContent.Add (CreateBox ("trak", []));

			builder.Add (CreateBox ("moov", moovContent.ToArray ()));
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file with bits per sample.
		/// </summary>
		public static byte[] CreateWithBitsPerSample (Mp4CodecType codec, int bitsPerSample)
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (CreateFtyp ("M4A "));

			var timescale = 44100u;
			var duration = timescale; // 1 second

			using var moovContent = new BinaryDataBuilder ();
			moovContent.Add (CreateMvhd (duration, timescale));
			moovContent.Add (CreateTrakWithProperties (codec, 44100, 2, bitsPerSample, 0));

			builder.Add (CreateBox ("moov", moovContent.ToArray ()));
			builder.Add (CreateBox ("mdat", new byte[4]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an MP4 file with multiple stsd entries.
		/// </summary>
		public static byte[] CreateWithMultipleStsdEntries ()
		{
			var firstEntry = CreateAudioSampleEntry ("mp4a", 44100, 2, CreateAacEsds ());
			var secondEntry = CreateAudioSampleEntry ("mp4a", 48000, 1, CreateAacEsds (192000, 192000));
			var stbl = CreateContainerBox (
				"stbl",
				CreateEntryListBox ("stsd", firstEntry, secondEntry),
				CreateWordsBox ("stts", [0]),
				CreateWordsBox ("stsc", [0]),
				CreateWordsBox ("stsz", [0, 0]),
				CreateWordsBox ("stco", [0]));
			var minf = CreateContainerBox ("minf", CreateSmhd (), CreateDinf (), stbl);
			var mdia = CreateContainerBox ("mdia", CreateMdhd (44100, 44100), CreateHdlr ("soun"), minf);
			var trak = CreateContainerBox ("trak", mdia);
			var moov = CreateContainerBox ("moov", CreateMvhd (44100, 44100), trak);
			return [.. CreateFtyp ("M4A "), .. moov, .. CreateBox ("mdat", new byte[4])];
		}

		/// <summary>
		/// Creates a meta box of version 0 around <paramref name="children"/> (ISO/IEC 14496-12 section 8.11.1).
		/// </summary>
		public static byte[] CreateMetaBox (params byte[][] children) =>
			CreateFullBox ("meta", 0, 0, [.. children.SelectMany (c => c)]);

		/// <summary>
		/// Creates an iTunes-style meta box: version and flags, the "mdir" hdlr, then an ilst holding
		/// <paramref name="items"/>.
		/// </summary>
		public static byte[] CreateIlstMetaBox (params byte[][] items) =>
			CreateMetaBox (CreateMetaHdlr (), CreateBox ("ilst", [.. items.SelectMany (item => item)]));

		/// <summary>
		/// Creates an stco box (ISO/IEC 14496-12 section 8.7.5): version and flags, the entry count, then one 32-bit
		/// chunk offset per entry.
		/// </summary>
		public static byte[] CreateChunkOffsetBox (params uint[] offsets)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE ((uint)offsets.Length);
			foreach (var offset in offsets)
				body.AddUInt32BE (offset);
			return CreateFullBox ("stco", 0, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates a co64 box (ISO/IEC 14496-12 section 8.7.5): version and flags, the entry count, then one 64-bit
		/// chunk offset per entry.
		/// </summary>
		public static byte[] CreateChunkOffset64Box (params ulong[] offsets)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE ((uint)offsets.Length);
			foreach (var offset in offsets)
				body.AddUInt64BE (offset);
			return CreateFullBox ("co64", 0, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates an stsc box (ISO/IEC 14496-12 section 8.7.4) with one sample per chunk in every run: each row is
		/// a first chunk and a sample description index, both 1-based.
		/// </summary>
		public static byte[] CreateSampleToChunkBox (params (uint FirstChunk, uint SampleDescription)[] rows) =>
			CreateSampleToChunkRunsBox ([.. rows.Select (row => (row.FirstChunk, 1u, row.SampleDescription))]);

		/// <summary>
		/// Creates an stsc box (ISO/IEC 14496-12 section 8.7.4): each row is a first chunk, the samples per chunk of
		/// the run, and a sample description index, all 1-based.
		/// </summary>
		public static byte[] CreateSampleToChunkRunsBox (params (uint FirstChunk, uint SamplesPerChunk, uint SampleDescription)[] rows) =>
			CreateWordsBox ("stsc", [(uint)rows.Length, .. rows.SelectMany (row => new[] { row.FirstChunk, row.SamplesPerChunk, row.SampleDescription })]);

		/// <summary>
		/// Creates a full box of version 0 that holds an entry count and then the entries: dref (ISO/IEC 14496-12
		/// section 8.7.2) or stsd (section 8.5.2).
		/// </summary>
		public static byte[] CreateEntryListBox (string boxType, params byte[][] entries)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE ((uint)entries.Length);
			foreach (var entry in entries)
				body.Add (entry);
			return CreateFullBox (boxType, 0, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates a "url " data entry (ISO/IEC 14496-12 section 8.7.2): flags 1 and no location when the media is in
		/// the same file, otherwise flags 0 and the null-terminated <paramref name="location"/>.
		/// </summary>
		public static byte[] CreateDataEntryUrlBox (string? location) =>
			location is null
				? CreateFullBox ("url ", 0, 1, [])
				: CreateFullBox ("url ", 0, 0, [.. Encoding.UTF8.GetBytes (location), 0]);

		/// <summary>
		/// Creates a sample entry that is only its six reserved bytes and a data reference index (ISO/IEC 14496-12
		/// section 8.5.2).
		/// </summary>
		public static byte[] CreateBareSampleEntry (string boxType, ushort dataReferenceIndex) =>
			CreateBox (boxType, [0, 0, 0, 0, 0, 0, (byte)(dataReferenceIndex >> 8), (byte)dataReferenceIndex]);

		/// <summary>
		/// Creates a version 0 saio box with one 32-bit offset (ISO/IEC 14496-12 section 8.7.9). With
		/// <paramref name="auxInfo"/> the flags are 1 and an aux_info_type and its parameter, both zero, come first.
		/// </summary>
		public static byte[] CreateSaioBox (uint offset, bool auxInfo = false)
		{
			using var body = new BinaryDataBuilder ();
			if (auxInfo)
				body.AddZeros (8);
			body.AddUInt32BE (1);
			body.AddUInt32BE (offset);
			return CreateFullBox ("saio", 0, auxInfo ? 1u : 0u, body.ToArray ());
		}

		/// <summary>
		/// Creates a version 1 saio box with one 64-bit offset (ISO/IEC 14496-12 section 8.7.9).
		/// </summary>
		public static byte[] CreateSaio64Box (ulong offset)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE (1);
			body.AddUInt64BE (offset);
			return CreateFullBox ("saio", 1, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates a saiz box (ISO/IEC 14496-12 section 8.7.8) for one sample whose auxiliary information is 4 bytes.
		/// </summary>
		public static byte[] CreateSaizBox () => CreateFullBox ("saiz", 0, 0, [4, 0, 0, 0, 1]);

		/// <summary>
		/// Creates an iloc box of version 1 (ISO/IEC 14496-12 section 8.11.3) with 4-byte offsets and lengths, no base
		/// offset and no index: one item with one extent at <paramref name="offset"/>, with
		/// <paramref name="method"/> as its construction method.
		/// </summary>
		public static byte[] CreateIlocBox (int method, int offset, int length = 4)
		{
			var body = new byte[2 + 2 + 2 + 2 + 2 + 2 + 4 + 4];
			body[0] = 0x44;
			System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian (body.AsSpan (2), 1);
			System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian (body.AsSpan (4), 1);
			System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian (body.AsSpan (6), (ushort)method);
			System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian (body.AsSpan (10), 1);
			System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian (body.AsSpan (12), (uint)offset);
			System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian (body.AsSpan (16), (uint)length);
			return CreateFullBox ("iloc", 1, 0, body);
		}

		/// <summary>
		/// Creates an iloc box of version 1 (ISO/IEC 14496-12 section 8.11.3) with a 4-byte base offset and a 4-byte
		/// extent offset, no extent length and no index. Each item has one extent.
		/// </summary>
		public static byte[] CreateIlocBox (params (ushort ItemId, ushort ConstructionMethod, ushort DataReferenceIndex, uint BaseOffset, uint ExtentOffset)[] items)
		{
			using var body = new BinaryDataBuilder ();
			body.Add ((byte)0x40);
			body.Add ((byte)0x40);
			body.AddUInt16BE ((ushort)items.Length);
			foreach (var item in items) {
				body.AddUInt16BE (item.ItemId);
				body.AddUInt16BE (item.ConstructionMethod);
				body.AddUInt16BE (item.DataReferenceIndex);
				body.AddUInt32BE (item.BaseOffset);
				body.AddUInt16BE (1);
				body.AddUInt32BE (item.ExtentOffset);
			}

			return CreateFullBox ("iloc", 1, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates a tfhd box with the base-data-offset flag (ISO/IEC 14496-12 section 8.8.7): track ID 1 and the
		/// given 64-bit base data offset.
		/// </summary>
		public static byte[] CreateTfhdBox (ulong baseDataOffset)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE (1);
			body.AddUInt64BE (baseDataOffset);
			return CreateFullBox ("tfhd", 0, 1, body.ToArray ());
		}

		/// <summary>
		/// Creates a version 0 tfra box (ISO/IEC 14496-12 section 8.8.10) for track 1 with one entry at time 0 whose
		/// moof is at <paramref name="moofOffset"/>; traf, trun and sample numbers are all 1.
		/// </summary>
		public static byte[] CreateTfraBox (uint moofOffset)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE (1); // track_ID
			body.AddUInt32BE (0); // length_size_of fields: one byte each
			body.AddUInt32BE (1); // number_of_entry
			body.AddUInt32BE (0); // time
			body.AddUInt32BE (moofOffset);
			body.Add ((byte)1); // traf_number
			body.Add ((byte)1); // trun_number
			body.Add ((byte)1); // sample_number
			return CreateFullBox ("tfra", 0, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates a box that holds <paramref name="children"/> in order: moov, trak, mdia, minf, stbl, dinf, udta, edts
		/// and the other container boxes of ISO/IEC 14496-12 section 8.
		/// </summary>
		public static byte[] CreateContainerBox (string boxType, params byte[][] children) =>
			CreateBox (boxType, [.. children.SelectMany (child => child)]);

		/// <summary>
		/// Creates a tkhd box (ISO/IEC 14496-12 section 8.3.2): creation and modification times 0, the track ID,
		/// <paramref name="duration"/>, layer and alternate group 0, <paramref name="volume"/> (8.8 fixed point), the
		/// matrix whose a, b, c and d terms are given in 16.16 (x, y and u, v are 0, w is 1.0 in 2.30), then
		/// <paramref name="width"/> and <paramref name="height"/> as 16.16 values. Version 1 holds 64-bit times and
		/// duration.
		/// </summary>
		public static byte[] CreateTkhd (
			uint trackId,
			ulong duration,
			byte version = 0,
			uint flags = 3,
			short volume = 0,
			ushort width = 0,
			ushort height = 0,
			(int A, int B, int C, int D)? matrix = null)
		{
			var (a, b, c, d) = matrix ?? (0x10000, 0, 0, 0x10000);
			using var body = new BinaryDataBuilder ();
			if (version == 1) {
				body.AddUInt64BE (0);
				body.AddUInt64BE (0);
			} else {
				body.AddUInt32BE (0);
				body.AddUInt32BE (0);
			}

			body.AddUInt32BE (trackId);
			body.AddUInt32BE (0);
			if (version == 1)
				body.AddUInt64BE (duration);
			else
				body.AddUInt32BE ((uint)duration);

			body.AddZeros (8);
			body.AddInt16BE (0);
			body.AddInt16BE (0);
			body.AddInt16BE (volume);
			body.AddZeros (2);
			body.AddInt32BE (a);
			body.AddInt32BE (b);
			body.AddZeros (4);
			body.AddInt32BE (c);
			body.AddInt32BE (d);
			body.AddZeros (12);
			body.AddInt32BE (0x40000000);
			body.AddUInt32BE ((uint)width << 16);
			body.AddUInt32BE ((uint)height << 16);
			return CreateFullBox ("tkhd", version, flags, body.ToArray ());
		}

		/// <summary>
		/// Creates an mdhd box (ISO/IEC 14496-12 section 8.4.2): creation and modification times 0, the timescale,
		/// <paramref name="duration"/>, the packed ISO 639-2/T <paramref name="language"/> (default "und") and
		/// pre_defined 0. Version 1 holds 64-bit times and duration.
		/// </summary>
		public static byte[] CreateMdhd (uint timescale, ulong duration, ushort language = 0x55C4, byte version = 0)
		{
			using var body = new BinaryDataBuilder ();
			if (version == 1) {
				body.AddUInt64BE (0);
				body.AddUInt64BE (0);
				body.AddUInt32BE (timescale);
				body.AddUInt64BE (duration);
			} else {
				body.AddUInt32BE (0);
				body.AddUInt32BE (0);
				body.AddUInt32BE (timescale);
				body.AddUInt32BE ((uint)duration);
			}

			body.AddUInt16BE (language);
			body.AddUInt16BE (0);
			return CreateFullBox ("mdhd", version, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates an hdlr box (ISO/IEC 14496-12 section 8.4.3): pre_defined 0, the four-character
		/// <paramref name="handlerType"/>, 12 reserved bytes (zeros unless <paramref name="reserved"/> gives them), then the
		/// null-terminated UTF-8 <paramref name="name"/>.
		/// </summary>
		public static byte[] CreateHdlr (string handlerType, string name = "", byte[]? reserved = null)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE (0);
			body.AddStringLatin1 (handlerType);
			body.Add (reserved ?? new byte[12]);
			body.AddStringUtf8NullTerminated (name);
			return CreateFullBox ("hdlr", 0, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates an smhd box (ISO/IEC 14496-12 section 12.2.2): balance 0 and 2 reserved bytes.
		/// </summary>
		public static byte[] CreateSmhd () =>
			CreateFullBox ("smhd", 0, 0, [0, 0, 0, 0]);

		/// <summary>
		/// Creates a vmhd box (ISO/IEC 14496-12 section 12.1.2): flags 1, graphicsmode 0 (copy) and opcolor 0, 0, 0.
		/// </summary>
		public static byte[] CreateVmhd () =>
			CreateFullBox ("vmhd", 0, 1, new byte[8]);

		/// <summary>
		/// Creates a dinf box (ISO/IEC 14496-12 section 8.7.1) whose dref holds one self-contained "url " entry
		/// (section 8.7.2).
		/// </summary>
		public static byte[] CreateDinf () =>
			CreateContainerBox ("dinf", CreateEntryListBox ("dref", CreateDataEntryUrlBox (null)));

		/// <summary>
		/// Creates an AudioSampleEntry (ISO/IEC 14496-12 section 12.2.3): six reserved bytes, the data reference index 1,
		/// <paramref name="soundVersion"/> (a QuickTime sound description version whose 16 or 36 extra bytes follow the
		/// sample rate for 1 and 2), the channel count, the sample size, then the sample rate in 16.16 and
		/// <paramref name="children"/>.
		/// </summary>
		public static byte[] CreateAudioSampleEntry (string boxType, uint sampleRate, ushort channels, byte[] children, ushort sampleSize = 16, ushort soundVersion = 0)
		{
			using var body = new BinaryDataBuilder ();
			body.AddZeros (6);
			body.AddUInt16BE (1);
			body.AddUInt16BE (soundVersion);
			body.AddZeros (6);
			body.AddUInt16BE (channels);
			body.AddUInt16BE (sampleSize);
			body.AddZeros (4);
			body.AddUInt32BE (sampleRate << 16);
			body.AddZeros (soundVersion switch { 1 => 16, 2 => 36, _ => 0 });
			body.Add (children);
			return CreateBox (boxType, body.ToArray ());
		}

		/// <summary>
		/// Creates a VisualSampleEntry (ISO/IEC 14496-12 section 12.1.3): the 8 bytes of SampleEntry, then 70 bytes with
		/// the width and height at offsets 24 and 26 (72 dpi, one frame per sample, the 0x0018 depth), then
		/// <paramref name="children"/>.
		/// </summary>
		public static byte[] CreateVisualSampleEntry (string boxType, ushort width, ushort height, byte[] children)
		{
			using var body = new BinaryDataBuilder ();
			body.AddZeros (6);
			body.AddUInt16BE (1);
			body.AddZeros (16);
			body.AddUInt16BE (width);
			body.AddUInt16BE (height);
			body.AddUInt32BE (0x00480000);
			body.AddUInt32BE (0x00480000);
			body.AddZeros (4);
			body.AddUInt16BE (1);
			body.AddZeros (32);
			body.AddUInt16BE (0x0018);
			body.AddUInt16BE (0xFFFF);
			body.Add (children);
			return CreateBox (boxType, body.ToArray ());
		}

		/// <summary>
		/// Creates an esds box for AAC (ISO/IEC 14496-14 section 5.6; ISO/IEC 14496-1 section 7.2.6): an ES_Descriptor
		/// holding a DecoderConfigDescriptor of object type 0x40 with the two bitrates, a DecoderSpecificInfo of
		/// <paramref name="audioSpecificConfig"/> and a SLConfigDescriptor.
		/// </summary>
		public static byte[] CreateAacEsds (uint maxBitrate = 128000, uint avgBitrate = 128000, ushort audioSpecificConfig = 0x1190) =>
			CreateAacEsds ([(byte)(audioSpecificConfig >> 8), (byte)audioSpecificConfig], maxBitrate, avgBitrate);

		/// <summary>
		/// Creates an esds box for AAC whose DecoderSpecificInfo is <paramref name="audioSpecificConfig"/>, an
		/// AudioSpecificConfig of any length up to 100 bytes (ISO/IEC 14496-3 section 1.6.2.1), such as one that signals
		/// SBR. The descriptor lengths follow it (ISO/IEC 14496-1 section 7.2.6).
		/// </summary>
		public static byte[] CreateAacEsds (byte[] audioSpecificConfig, uint maxBitrate = 128000, uint avgBitrate = 128000)
		{
			var decoderConfigLength = 13 + 2 + audioSpecificConfig.Length;
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE (0);
			body.Add ((byte)0x03);
			body.Add ((byte)(3 + 2 + decoderConfigLength + 3));
			body.AddUInt16BE (0);
			body.Add ((byte)0x00);
			body.Add ((byte)0x04);
			body.Add ((byte)decoderConfigLength);
			body.Add ((byte)0x40);
			body.Add ((byte)0x15);
			body.Add ((byte)0x00);
			body.AddUInt16BE (0);
			body.AddUInt32BE (maxBitrate);
			body.AddUInt32BE (avgBitrate);
			body.Add ((byte)0x05);
			body.Add ((byte)audioSpecificConfig.Length);
			body.Add (audioSpecificConfig);
			body.Add ((byte)0x06);
			body.Add ((byte)0x01);
			body.Add ((byte)0x02);
			return CreateBox ("esds", body.ToArray ());
		}

		/// <summary>
		/// Creates the "alac" magic cookie box inside an ALAC sample entry: version and flags 0, frame length 4096,
		/// compatible version 0, the bit depth, the rice parameters 40, 10 and 14, the channel count, max run 255, max
		/// frame bytes 0, <paramref name="averageBitrate"/> in bits per second and the sample rate (the ALAC magic cookie,
		/// ALACSpecificConfig).
		/// </summary>
		public static byte[] CreateAlacCookieBox (uint sampleRate, byte channels, byte bitDepth, uint averageBitrate = 0)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE (0);
			body.AddUInt32BE (4096);
			body.Add ((byte)0);
			body.Add (bitDepth);
			body.Add ((byte)40);
			body.Add ((byte)10);
			body.Add ((byte)14);
			body.Add (channels);
			body.AddUInt16BE (255);
			body.AddUInt32BE (0);
			body.AddUInt32BE (averageBitrate);
			body.AddUInt32BE (sampleRate);
			return CreateBox ("alac", body.ToArray ());
		}

		/// <summary>
		/// Creates an stts box (ISO/IEC 14496-12 section 8.6.1): the entry count, then a sample count and a sample delta
		/// per row.
		/// </summary>
		public static byte[] CreateTimeToSampleBox (params (uint SampleCount, uint SampleDelta)[] rows) =>
			CreateWordsBox ("stts", [(uint)rows.Length, .. rows.SelectMany (row => new[] { row.SampleCount, row.SampleDelta })]);

		/// <summary>
		/// Creates an stsz box (ISO/IEC 14496-12 section 8.7.3): the constant <paramref name="sampleSize"/>, the sample
		/// count, then one 32-bit size per sample.
		/// </summary>
		public static byte[] CreateSampleSizeBox (uint sampleSize, params uint[] sizes) =>
			CreateWordsBox ("stsz", [sampleSize, (uint)sizes.Length, .. sizes]);

		/// <summary>
		/// Creates an stz2 box (ISO/IEC 14496-12 section 8.7.3.3): 24 reserved bits, the 8-bit
		/// <paramref name="fieldSize"/>, the sample count, then one entry of <paramref name="fieldSize"/> bits per
		/// sample. 4-bit entries are packed two to a byte, the first in the high nibble; an odd count is padded with a
		/// zero nibble. A <paramref name="fieldSize"/> the standard does not allow (any but 4, 8 and 16) still gets entries
		/// of that width, big-endian, in whole bytes rounded up: 4 bytes each for 32, 1 for 5, none for 0. So a reader
		/// that takes the field size at its word finds a table of the length it expects.
		/// </summary>
		public static byte[] CreateCompactSampleSizeBox (byte fieldSize, params uint[] sizes)
		{
			using var body = new BinaryDataBuilder ();
			body.AddZeros (3);
			body.Add (fieldSize);
			body.AddUInt32BE ((uint)sizes.Length);
			if (fieldSize == 16) {
				foreach (var size in sizes)
					body.AddUInt16BE ((ushort)size);
			} else if (fieldSize == 4) {
				for (var i = 0; i < sizes.Length; i += 2)
					body.Add ((byte)((sizes[i] << 4) | (i + 1 < sizes.Length ? sizes[i + 1] & 0x0F : 0)));
			} else {
				var width = (fieldSize + 7) / 8;
				foreach (var size in sizes) {
					for (var shift = (width - 1) * 8; shift >= 0; shift -= 8)
						body.Add (shift < 32 ? (byte)(size >> shift) : (byte)0);
				}
			}

			return CreateFullBox ("stz2", 0, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates a version 0 elst box (ISO/IEC 14496-12 section 8.6.6): the entry count, then a segment duration, a
		/// media time and a media rate of 1.0 per entry. A media time of 0xFFFFFFFF is an empty edit.
		/// </summary>
		public static byte[] CreateEditListBox (params (uint SegmentDuration, uint MediaTime)[] entries) =>
			CreateWordsBox ("elst", [(uint)entries.Length, .. entries.SelectMany (entry => new[] { entry.SegmentDuration, entry.MediaTime, 0x00010000u })]);

		/// <summary>
		/// Creates a version 1 edit list box, whose segment durations and media times are 64 bits (ISO/IEC 14496-12
		/// section 8.6.6): the entry count, then for each entry the segment duration, the media time (-1 for an empty
		/// edit) and the media rate 1.0 as 16.16 fixed point.
		/// </summary>
		public static byte[] CreateEditListBox64 (params (ulong SegmentDuration, long MediaTime)[] entries)
		{
			using var body = new BinaryDataBuilder ();
			body.AddUInt32BE ((uint)entries.Length);
			foreach (var (segmentDuration, mediaTime) in entries) {
				body.AddUInt64BE (segmentDuration);
				body.AddUInt64BE (unchecked((ulong)mediaTime));
				body.AddUInt32BE (0x00010000);
			}

			return CreateFullBox ("elst", 1, 0, body.ToArray ());
		}

		/// <summary>
		/// Creates a tref box holding one reference box of <paramref name="referenceType"/>, such as "chap", that names
		/// <paramref name="trackIds"/> (ISO/IEC 14496-12 section 8.3.3).
		/// </summary>
		public static byte[] CreateTrackReferenceBox (string referenceType, params uint[] trackIds)
		{
			using var ids = new BinaryDataBuilder ();
			foreach (var id in trackIds)
				ids.AddUInt32BE (id);
			return CreateContainerBox ("tref", CreateBox (referenceType, ids.ToArray ()));
		}

		/// <summary>
		/// Creates a udta box holding an iTunes-style meta box (ISO/IEC 14496-12 section 8.11.1): the "mdir" hdlr, then
		/// <paramref name="ilst"/>.
		/// </summary>
		public static byte[] CreateUdtaBox (byte[] ilst) =>
			CreateContainerBox ("udta", CreateFullBox (
				"meta", 0, 0,
				[.. CreateMetaHdlr (), .. ilst]));

		/// <summary>
		/// Creates a trak box for an audio track: <paramref name="tkhd"/> when given, then an mdia of an mdhd, a "soun"
		/// hdlr named <paramref name="handlerName"/>, and a minf of smhd, dinf and an stbl whose stsd holds
		/// <paramref name="sampleEntry"/> followed by empty stts, stsc, stsz and stco tables.
		/// </summary>
		public static byte[] CreateAudioTrak (byte[]? tkhd, uint timescale, ulong duration, byte[] sampleEntry, string handlerName = "")
		{
			var stbl = CreateContainerBox (
				"stbl",
				CreateEntryListBox ("stsd", sampleEntry),
				CreateWordsBox ("stts", [0]),
				CreateWordsBox ("stsc", [0]),
				CreateWordsBox ("stsz", [0, 0]),
				CreateWordsBox ("stco", [0]));
			var minf = CreateContainerBox ("minf", CreateSmhd (), CreateDinf (), stbl);
			var mdia = CreateContainerBox (
				"mdia",
				CreateMdhd (timescale, duration),
				CreateHdlr ("soun", handlerName),
				minf);
			return CreateContainerBox ("trak", tkhd ?? [], mdia);
		}

		/// <summary>
		/// Creates the trak of a movie whose only track is <paramref name="codec"/> audio: no tkhd, an mdhd of
		/// <paramref name="sampleRate"/> as timescale and duration, and an AAC or ALAC sample entry of the given
		/// channels, bit depth and (for AAC) bitrate in kilobits per second. Any other codec has an empty stsd entry.
		/// </summary>
		static byte[] CreateTrakWithProperties (
			Mp4CodecType codec,
			int sampleRate,
			int channels,
			int bitsPerSample,
			int bitrate,
			uint? mdhdTimescale = null,
			ulong? mdhdDuration = null)
		{
			var entry = codec switch {
				Mp4CodecType.Aac => CreateAudioSampleEntry ("mp4a", (uint)sampleRate, (ushort)channels, CreateAacEsds ((uint)(bitrate * 1000), (uint)(bitrate * 1000))),
				Mp4CodecType.Alac => CreateAudioSampleEntry ("alac", (uint)sampleRate, (ushort)channels, CreateAlacCookieBox ((uint)sampleRate, (byte)channels, (byte)bitsPerSample), (ushort)bitsPerSample),
				_ => [],
			};
			var ts = mdhdTimescale ?? (uint)sampleRate;
			var dur = mdhdDuration ?? (ulong)sampleRate;
			return CreateAudioTrak (null, ts, dur, entry);
		}

		static byte[] CreateTrak (Mp4CodecType codec) =>
			CreateTrakWithProperties (codec, 44100, 2, 16, 128);

		static byte[] CreateWordsBox (string boxType, uint[] words)
		{
			using var body = new BinaryDataBuilder ();
			foreach (var word in words)
				body.AddUInt32BE (word);
			return CreateFullBox (boxType, 0, 0, body.ToArray ());
		}
	}
}
