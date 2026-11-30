// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// Options for <see cref="MediaFile.Read(string, MediaReadOptions, IFileSystem?)"/>.
/// The default reads every picture.
/// </summary>
public readonly struct MediaReadOptions : IEquatable<MediaReadOptions>
{
	/// <summary>
	/// Gets whether picture payloads are left on disk.
	/// A file read this way has an empty <see cref="Tag.Pictures"/> list and
	/// <see cref="IMediaFile.PicturesLoaded"/> is false. Saving it fails.
	/// </summary>
	/// <remarks>
	/// <c>Render</c> stays available. A WAV, AIFF, DSF or DFF file read this way from a stream or with
	/// <see cref="MediaFile.ReadFromData(ReadOnlyMemory{byte}, MediaReadOptions, string?)"/> keeps no copy of its sound,
	/// so its <c>Render</c> throws <see cref="InvalidOperationException"/> when there is sound to write, as after a
	/// stream read without this option.
	/// </remarks>
	public bool SkipPictures { get; init; }

	/// <inheritdoc />
	public bool Equals (MediaReadOptions other) => SkipPictures == other.SkipPictures;

	/// <inheritdoc />
	public override bool Equals (object? obj) => obj is MediaReadOptions other && Equals (other);

	/// <inheritdoc />
	public override int GetHashCode () => SkipPictures.GetHashCode ();

	/// <summary>Compares two option values.</summary>
	public static bool operator == (MediaReadOptions left, MediaReadOptions right) => left.Equals (right);

	/// <summary>Compares two option values.</summary>
	public static bool operator != (MediaReadOptions left, MediaReadOptions right) => !left.Equals (right);
}
