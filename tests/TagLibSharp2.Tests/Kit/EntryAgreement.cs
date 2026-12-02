// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// One read of a file on each entry point a format has, described by what a caller sees (duration, sample rate,
/// channels, title), for tests whose property is that every entry point reads the same file. A read that fails is
/// "FAIL", one that throws is "THREW" and the exception's type.
/// </summary>
internal static class EntryAgreement
{
	/// <summary><see cref="MediaFile"/>'s four reads, with and without SkipPictures, and the format's own span and path reads.</summary>
	public static readonly string[] Entries = [
		"stream", "path", "async-path", "data",
		"skip-stream", "skip-path", "skip-async-path", "skip-data",
		"format-span", "format-path"];

	/// <summary>
	/// Each entry point's description of <paramref name="bytes"/>, as "entry: description". <paramref name="formatSpan"/>
	/// and <paramref name="formatPath"/> are the format's own reads, returning the file or null.
	/// </summary>
	public static string[] ReadEverywhere (byte[] bytes, string name, Func<byte[], IMediaFile?> formatSpan, Func<string, MockFileSystem, IMediaFile?> formatPath) =>
		[.. Entries.Select (entry => entry + ": " + Describe (bytes, name, entry, formatSpan, formatPath))];

	/// <summary>Asserts that every entry point read the same thing.</summary>
	public static void AssertAgree (string[] reads, string label) =>
		Assert.HasCount (1, reads.Select (r => r[(r.IndexOf (':') + 2)..]).Distinct (), label + ": " + string.Join (" | ", reads));

	public static string Describe (IMediaFile file) =>
		$"{file.AudioProperties?.Duration.Ticks}/{file.AudioProperties?.SampleRate}/{file.AudioProperties?.Channels}/{file.Tag?.Title}";

	static string Describe (byte[] bytes, string name, string entry, Func<byte[], IMediaFile?> formatSpan, Func<string, MockFileSystem, IMediaFile?> formatPath)
	{
		var files = new MockFileSystem ();
		files.AddFile (name, bytes);
		var skip = new MediaReadOptions { SkipPictures = true };
		try {
			if (entry == "format-span")
				return formatSpan (bytes) is { } own ? Describe (own) : "FAIL";
			if (entry == "format-path")
				return formatPath (name, files) is { } fromPath ? Describe (fromPath) : "FAIL";

			var read = entry switch {
				"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), name),
				"path" => MediaFile.Read (name, files),
				"async-path" => MediaFile.ReadAsync (name, files).GetAwaiter ().GetResult (),
				"data" => MediaFile.ReadFromData (bytes, name),
				"skip-stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), skip, name),
				"skip-path" => MediaFile.Read (name, skip, files),
				"skip-async-path" => MediaFile.ReadAsync (name, skip, files).GetAwaiter ().GetResult (),
				_ => MediaFile.ReadFromData (bytes, skip, name),
			};
			return read.IsSuccess ? Describe ((IMediaFile)read.File!) : "FAIL";
		} catch (Exception ex) when (ex is not AssertFailedException) {
			return "THREW " + ex.GetType ().Name;
		}
	}
}
