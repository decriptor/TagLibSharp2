// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Builder for constructing valid MP4/M4A byte sequences programmatically.
/// </summary>
/// <remarks>
/// MP4 is based on ISO Base Media File Format (ISO 14496-12).
/// Structure: Boxes/Atoms with 4-byte size + 4-byte type + data.
/// </remarks>
public static class Mp4TestBuilder
{
	/// <summary>
	/// Creates a minimal valid M4A file with optional metadata.
	/// </summary>
	/// <param name="title">Optional title metadata.</param>
	/// <param name="artist">Optional artist metadata.</param>
	/// <param name="durationMs">Duration in milliseconds (default: 1000).</param>
	/// <param name="timescale">Timescale for duration (default: 1000).</param>
	/// <returns>Complete M4A file bytes.</returns>
	public static byte[] CreateMinimalM4a (string? title = null, string? artist = null, uint durationMs = 1000, uint timescale = 1000)
	{
		var builder = new BinaryDataBuilder ();

		// ftyp box (file type)
		builder.Add (CreateFtypBox ("M4A "));

		// moov box (movie/metadata container)
		var moovChildren = new List<byte[]> ();

		// mvhd box (movie header)
		moovChildren.Add (CreateMvhdBox (durationMs, timescale));

		// trak box (track)
		moovChildren.Add (CreateTrakBox (durationMs, timescale));

		// udta box with meta box containing ilst (metadata)
		if (title is not null || artist is not null) {
			var metadataItems = new List<(string atom, string value)> ();
			if (title is not null)
				metadataItems.Add (("©nam", title));
			if (artist is not null)
				metadataItems.Add (("©ART", artist));
			moovChildren.Add (TestBuilders.Mp4.CreateUdtaBox (CreateIlstBox (metadataItems.ToArray ()), repeatVersionAndFlags: true));
		}

		builder.Add (CreateMoovBox (moovChildren.ToArray ()));

		// mdat box (media data - minimal placeholder)
		builder.Add (CreateBox ("mdat", [0x00, 0x00, 0x00, 0x00]));

		return builder.ToArray ();
	}

	/// <summary>
	/// Creates an ftyp (file type) box.
	/// </summary>
	/// <param name="majorBrand">4-character major brand (e.g., "M4A ", "isom", "mp42").</param>
	/// <param name="minorVersion">Minor version (default: 0).</param>
	/// <param name="compatibleBrands">Array of 4-character compatible brands.</param>
	/// <returns>Complete ftyp box bytes.</returns>
	public static byte[] CreateFtypBox (string majorBrand = "M4A ", uint minorVersion = 0, params string[] compatibleBrands) =>
		TestBuilders.Mp4.CreateFtyp (AsciiFourCc (majorBrand), minorVersion, [.. compatibleBrands.Select (AsciiFourCc)]);

	/// <summary>
	/// Creates a moov (movie) box containing child boxes.
	/// </summary>
	/// <param name="children">Child box data.</param>
	/// <returns>Complete moov box bytes.</returns>
	public static byte[] CreateMoovBox (params byte[][] children)
	{
		var content = new BinaryDataBuilder ();
		foreach (var child in children)
			content.Add (child);
		return CreateBox ("moov", content.ToArray ());
	}

	/// <summary>
	/// Creates an mvhd (movie header) box.
	/// </summary>
	/// <param name="duration">Duration in timescale units.</param>
	/// <param name="timescale">Timescale (units per second).</param>
	/// <param name="version">Version (0 for 32-bit, 1 for 64-bit).</param>
	/// <returns>Complete mvhd box bytes.</returns>
	public static byte[] CreateMvhdBox (uint duration, uint timescale, byte version = 0) =>
		TestBuilders.Mp4.CreateMvhd (duration, timescale, version);

	/// <summary>
	/// Creates a trak (track) box with minimal audio track data.
	/// </summary>
	/// <param name="duration">Track duration in timescale units.</param>
	/// <param name="timescale">Timescale (units per second).</param>
	/// <returns>Complete trak box bytes.</returns>
	/// <remarks>
	/// Every full box below the trak opens its payload with a second copy of its version and flags, as this builder
	/// has always written them.
	/// </remarks>
	public static byte[] CreateTrakBox (uint duration, uint timescale) =>
		TestBuilders.Mp4.CreateAudioTrak (
			TestBuilders.Mp4.CreateTkhd (1, duration, flags: 0x07, volume: 0x0100, repeatVersionAndFlags: true),
			timescale,
			duration,
			TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, []),
			"SoundHandler",
			repeatVersionAndFlags: true);

	/// <summary>
	/// Creates an ilst (item list) box containing metadata atoms.
	/// </summary>
	/// <param name="metadata">Array of (atom name, value) tuples.</param>
	/// <returns>Complete ilst box bytes.</returns>
	public static byte[] CreateIlstBox (params (string atom, string value)[] metadata)
	{
		var content = new BinaryDataBuilder ();

		foreach (var (atom, value) in metadata) {
			// Each metadata item: atom -> data box
			var dataContent = new BinaryDataBuilder ();
			dataContent.Add ((byte)0); // version
			dataContent.AddUInt24BE (1); // flags (UTF-8 text)
			dataContent.AddUInt32BE (0); // reserved
			dataContent.AddStringUtf8 (value);

			var dataBox = CreateFullBox ("data", 0, 1, dataContent.ToArray ());

			content.Add (CreateBox (atom, dataBox));
		}

		return CreateBox ("ilst", content.ToArray ());
	}

	/// <summary>
	/// Creates a covr (cover art) box with image data.
	/// </summary>
	/// <param name="imageData">Raw image data.</param>
	/// <param name="isJpeg">True for JPEG, false for PNG.</param>
	/// <returns>Complete covr box bytes.</returns>
	public static byte[] CreateCovrBox (byte[] imageData, bool isJpeg = true)
	{
		var dataContent = new BinaryDataBuilder ();
		dataContent.Add ((byte)0); // version
		dataContent.AddUInt24BE ((uint)(isJpeg ? 0x0D : 0x0E)); // flags (JPEG=13, PNG=14)
		dataContent.AddUInt32BE (0); // reserved
		dataContent.Add (imageData);

		var dataBox = CreateFullBox ("data", 0, (uint)(isJpeg ? 0x0D : 0x0E), dataContent.ToArray ());

		return CreateBox ("covr", dataBox);
	}

	/// <summary>
	/// Creates a generic MP4 box with 4-byte size and 4-byte type.
	/// </summary>
	/// <param name="type">4-character box type.</param>
	/// <param name="data">Box data (after size and type).</param>
	/// <returns>Complete box bytes.</returns>
	public static byte[] CreateBox (string type, byte[] data) =>
		TestBuilders.Mp4.CreateBox (AsciiFourCc (type), data);

	/// <summary>
	/// Creates a FullBox (box with version and flags).
	/// </summary>
	/// <param name="type">4-character box type.</param>
	/// <param name="version">Version byte.</param>
	/// <param name="flags">24-bit flags.</param>
	/// <param name="data">Box data (after version/flags).</param>
	/// <returns>Complete box bytes.</returns>
	public static byte[] CreateFullBox (string type, byte version, uint flags, byte[] data) =>
		TestBuilders.Mp4.CreateFullBox (AsciiFourCc (type), version, flags & 0xFFFFFF, data);

	/// <summary>
	/// Creates a box with extended 64-bit size.
	/// </summary>
	/// <param name="type">4-character box type.</param>
	/// <param name="data">Box data.</param>
	/// <returns>Complete box bytes with extended size.</returns>
	public static byte[] CreateExtendedSizeBox (string type, byte[] data) =>
		TestBuilders.Mp4.CreateExtendedSizeBox (AsciiFourCc (type), data);

	// This builder has always written box types as ASCII, padded or cut to four characters: a character past
	// ASCII, such as the copyright sign of a "(c)nam" atom, becomes '?'. TestBuilders.Mp4 writes Latin-1.
	static string AsciiFourCc (string type) => Encoding.ASCII.GetString (Encoding.ASCII.GetBytes (type.PadRight (4)[..4]));
}
