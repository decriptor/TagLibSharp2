// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Xiph;

/// <summary>
/// The FLAC metadata a <see cref="FlacTag"/> views: the VORBIS_COMMENT block and the PICTURE blocks (RFC 9639 §8.6,
/// §8.8). A native FLAC file holds them as metadata blocks, an Ogg FLAC file as one header packet per block (Ogg
/// mapping), so both formats share one view and one picture rule (#284).
/// </summary>
internal interface IFlacMetadataHost
{
	/// <summary>The VORBIS_COMMENT block, or null when the file has none.</summary>
	VorbisComment? VorbisComment { get; set; }

	/// <summary>The PICTURE blocks, in file order.</summary>
	IReadOnlyList<FlacPicture> Pictures { get; }

	/// <summary>Adds a PICTURE block.</summary>
	void AddPicture (FlacPicture picture);

	/// <summary>Removes every PICTURE block.</summary>
	void RemoveAllPictures ();
}
