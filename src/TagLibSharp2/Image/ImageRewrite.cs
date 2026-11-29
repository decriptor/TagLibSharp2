// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using TagLibSharp2.Core;
using TagLibSharp2.Image.Gif;
using TagLibSharp2.Image.Jpeg;
using TagLibSharp2.Image.Png;

namespace TagLibSharp2.Image;

/// <summary>
/// Reads the text blocks an image format already defines: PNG tEXt, zTXt and iTXt, the GIF comment extension,
/// and the JPEG COM marker. A text edit is not written yet.
/// </summary>
static class ImageRewrite
{
	internal const string EditNotSupported = "Editing the text of a JPEG, PNG, or GIF is not supported yet.";

	internal static ImageTag? CreateTag (ReadOnlySpan<byte> data, MediaFormat format)
	{
		var stores = format switch {
			MediaFormat.Png => ImageStores.Png,
			MediaFormat.Gif or MediaFormat.Jpeg => ImageStores.CommentOnly,
			_ => ImageStores.None
		};
		if (stores == ImageStores.None)
			return null;

		var tag = new ImageTag (format, stores);
		if (format == MediaFormat.Png)
			PngRewriter.Read (data, tag);
		else if (format == MediaFormat.Gif)
			GifRewriter.Read (data, tag);
		else
			JpegRewriter.Read (data, tag);
		return tag;
	}

	internal static byte[] RenderTag (ImageTag tag)
	{
		using var builder = new BinaryDataBuilder ();
		if (tag.Format == MediaFormat.Png)
			PngRewriter.AddFields (builder, tag, onlyChanged: false);
		else if (tag.Field (ImageStores.Comment) is string comment) {
			if (tag.Format == MediaFormat.Gif)
				GifRewriter.AddComment (builder, comment);
			else
				builder.Add (JpegRewriter.EncodeComment (comment));
		}

		return builder.ToArray ();
	}

	/// <summary>A plan for a format whose path save copies original ranges. False when a text edit is not supported yet.</summary>
	internal static bool TryPlan (
		ReadOnlySpan<byte> data,
		MediaFormat format,
		ImageTag? tag,
		[NotNullWhen (true)] out ImagePlan? plan,
		[NotNullWhen (false)] out string? error)
	{
		error = null;
		if (format is MediaFormat.Png or MediaFormat.Gif or MediaFormat.Jpeg) {
			if (tag is null || !tag.AffectsFile) {
				plan = ImagePlan.Whole (data.Length);
				return true;
			}

			plan = null;
			error = EditNotSupported;
			return false;
		}

		if (CopiesWholeFile (format)) {
			plan = ImagePlan.Whole (data.Length);
			return true;
		}

		plan = null;
		error = "The image container could not be updated.";
		return false;
	}

	/// <summary>These formats have no metadata rewriter, so the plan is the original file.</summary>
	static bool CopiesWholeFile (MediaFormat format) =>
		format is MediaFormat.Tiff or MediaFormat.Dng
			or MediaFormat.Bmp or MediaFormat.Pcx
			or MediaFormat.Netpbm or MediaFormat.Svg;
}
