// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

// The media extensions shared by FormatRegistry and the tools under tools/ (grid, fuzz, edits).
// Every extension MediaFile.DetectFormat recognises (plus .mov, which QuickTime detects by magic).

using System.Collections.Frozen;

static class MediaExtensions
{
	public static readonly IReadOnlySet<string> All = FrozenSet.ToFrozenSet<string> ([
		".aa", ".aac", ".aax", ".aif", ".aifc", ".aiff", ".ape", ".asf", ".avi", ".bmp", ".dib", ".dff", ".dng", ".dsf",
		".flac", ".gif", ".jpe", ".jpeg", ".jpg", ".m1v", ".m2v", ".m4a", ".m4b", ".m4p", ".m4v", ".mka", ".mk3d", ".mks",
		".mkv", ".mov", ".mp+", ".mp3", ".mp4", ".mpc", ".mpe", ".mpeg", ".mpg", ".mpp", ".mpv", ".oga", ".ogg", ".opus",
		".pbm", ".pcx", ".pgm", ".png", ".pnm", ".ppm", ".svg", ".tif", ".tiff", ".vob", ".wav", ".webm", ".wma", ".wmv", ".wv",
	], StringComparer.OrdinalIgnoreCase);
}
