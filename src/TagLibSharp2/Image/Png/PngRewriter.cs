// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Image.Png;

/// <summary>
/// Reads a PNG's text fields (PNG 3rd ed. §11.3.3) and encodes them as text chunks.
/// </summary>
static class PngRewriter
{
	static readonly ImageStores[] TextFields = [
		ImageStores.Title, ImageStores.Artist, ImageStores.Description, ImageStores.Copyright, ImageStores.Year, ImageStores.Comment,
	];

	public static void Read (ReadOnlySpan<byte> data, ImageTag tag)
	{
		if (!PngChunks.TryWalk (data, out var chunks))
			return;
		var budget = PngText.MaxInflatedText;
		string? artist = null;
		foreach (var chunk in chunks)
			ReadChunk (data.Slice (chunk.Start, chunk.Length), tag, ref budget, ref artist);

		// exiftool writes its Artist tag to a PNG as the keyword "Artist". PNG 3rd ed. §11.3.3.2 predefines
		// "Author" for the same field, which wins when both are present.
		if (tag.Artist is null && artist is not null)
			tag.ReadField (ImageStores.Artist, artist);
	}

	static void ReadChunk (ReadOnlySpan<byte> chunk, ImageTag tag, ref int budget, ref string? artist)
	{
		if (chunk.Length < 12)
			return;
		var length = PngChunks.ReadLength (chunk, 0);
		if (length < 0 || 12 + length != chunk.Length)
			return;
		var type = chunk.Slice (4, 4);
		if (!PngChunks.IsTextChunk (type) || !PngChunks.CrcMatches (chunk))
			return;
		var payload = chunk.Slice (8, length);
		if (!PngText.TryKeyword (payload, out var keyword, out var rest))
			return;
		var field = PngKeywords.FieldFor (keyword);
		if (field == ImageStores.None && keyword != PngKeywords.ExiftoolArtist)
			return;
		if (!PngText.TryText (type, payload.Slice (rest), ref budget, out var text))
			return;
		if (field == ImageStores.None)
			artist = string.IsNullOrEmpty (text) ? artist : text;
		else
			tag.ReadField (field, text);
	}

	/// <summary>Every text field (or only the changed ones) as new text chunks, in a fixed order.</summary>
	public static void AddFields (BinaryDataBuilder builder, ImageTag tag, bool onlyChanged)
	{
		foreach (var field in TextFields) {
			if ((onlyChanged && !tag.Changed (field)) || tag.Field (field) is not string value)
				continue;
			PngText.Add (builder, PngKeywords.Keyword (field), value);
		}
	}
}
