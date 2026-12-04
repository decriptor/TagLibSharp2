// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The checks every successful contract save is held to, from the specifications and not through the library's readers:
/// the file it wrote is well-formed by its own container fields (<see cref="ContainerSizes"/>), and it carries the
/// source's payload as often as the source did, byte for byte. <see cref="SaveEntry.Save"/> runs them, so C1 to C4,
/// Clear, the capability rows and the sequences check every file they write, and so does every fresh read they compare
/// with.
/// </summary>
/// <remarks>
/// A source that is itself malformed (a corpus file another writer damaged) is not held to the structure check: what it
/// inherits is not the save's doing. The payload is found in the source, never asked of the library:
/// <list type="bullet">
/// <item>the longest run of <see cref="Core.SpanSaveKit.Sound"/>'s pattern (each byte 31 more than the one before) of at
/// least <see cref="MinimumRun"/> bytes, which the built fixtures carry as their sound or pixels;</item>
/// <item>otherwise, in a stream with no container (MPEG audio, ADTS, MPEG-PS, Monkey's Audio, Musepack, WavPack), the
/// first <see cref="StreamPrefix"/> bytes after the leading tags, which every save must carry over unchanged.</item>
/// </list>
/// </remarks>
public static class SavedOutput
{
	/// <summary>The shortest run of the sound pattern taken for a payload.</summary>
	public const int MinimumRun = 64;

	/// <summary>How many problems a failure lists.</summary>
	public const int MaximumListed = 12;

	/// <summary>How much of a container-less stream is taken for its payload.</summary>
	public const int StreamPrefix = 4096;

	/// <summary>
	/// Fails, with <see cref="SavedOutputException"/>, when <paramref name="written"/>, saved from a file whose bytes were
	/// <paramref name="source"/>, is malformed or does not carry the source's payload as often.
	/// </summary>
	public static void Check (byte[] source, byte[] written)
	{
		if (Structural (source).Count == 0 && Structural (written) is { Count: > 0 } all
			&& all.Where (problem => !problem.Contains ("where no stream starts", StringComparison.Ordinal) || StartsAStream (source)).ToList () is { Count: > 0 } problems) {
			// A merged chain of Ogg streams can list a problem per page: the first few say what it is.
			var shown = problems.Take (MaximumListed).Select (problem => "\n  " + problem);
			var more = problems.Count > MaximumListed ? $" (the first {MaximumListed})" : "";
			throw new SavedOutputException ($"the saved file is malformed: {problems.Count} problem(s){more}" + string.Concat (shown));
		}
		if (Payload (source) is { } payload) {
			var before = Count (source, payload);
			var after = Count (written, payload);
			if (after != before)
				throw new SavedOutputException (
					$"the saved file does not keep its payload: {payload.Length} payload bytes occur {before} time(s) in the source, {after} in the saved file");
		}
	}

	/// <summary>The problems ContainerSizes finds in <paramref name="file"/>, but for a file with no structure it checks.</summary>
	public static List<string> Structural (byte[] file) =>
		[.. ContainerSizes.Problems (file).Where (problem => problem != "no structure this checks")];

	/// <summary>The payload of <paramref name="file"/>, as the remarks define it, or null when it has none.</summary>
	public static byte[]? Payload (byte[] file)
	{
		var (bestAt, bestLength) = (0, 0);
		for (var at = 0; at < file.Length;) {
			var end = at + 1;
			while (end < file.Length && file[end] == (byte)(file[end - 1] + 31))
				end++;
			if (end - at > bestLength)
				(bestAt, bestLength) = (at, end - at);
			at = end;
		}
		if (bestLength >= MinimumRun)
			return file.AsSpan (bestAt, bestLength).ToArray ();

		var (start, stop, body) = ContainerSizes.Extent (file);
		if (body is not null || stop - start < 4 || !StartsAStream (file, start))
			return null;
		return file.AsSpan (start, Math.Min (StreamPrefix, stop - start)).ToArray ();
	}

	// Whether the body after the leading tags starts a stream: a "no stream starts after the tag" in a file whose source
	// did not start one either (a file that is no audio, or junk after a tag) is not the save's doing.
	static bool StartsAStream (byte[] file)
	{
		var (start, stop, body) = ContainerSizes.Extent (file);
		return body is not null || stop - start >= 4 && StartsAStream (file, start);
	}

	// MPEG audio or ADTS sync, an MPEG-PS pack, or a Monkey's Audio, Musepack or WavPack header.
	static bool StartsAStream (byte[] file, int at) =>
		file[at] == 0xFF && (file[at + 1] & 0xE0) == 0xE0
		|| file[at] == 0 && file[at + 1] == 0 && file[at + 2] == 1 && file[at + 3] == 0xBA
		|| file.AsSpan (at).StartsWith ("MAC "u8) || file.AsSpan (at).StartsWith ("MPCK"u8)
		|| file.AsSpan (at).StartsWith ("MP+"u8) || file.AsSpan (at).StartsWith ("wvpk"u8);

	static int Count (byte[] file, byte[] payload)
	{
		var count = 0;
		for (var at = file.AsSpan ().IndexOf (payload); at >= 0;) {
			count++;
			var next = file.AsSpan (at + 1).IndexOf (payload);
			at = next < 0 ? -1 : at + 1 + next;
		}
		return count;
	}

	/// <summary>
	/// The bytes at <paramref name="path"/> in <paramref name="files"/>, or null when there are none, read without counting
	/// as a file operation of the save under test.
	/// </summary>
	public static byte[]? Peek (IFileSystem files, string path) => files switch {
		FaultInjectingFileSystem faults => faults.Files.GetValueOrDefault (path),
		_ when !files.FileExists (path) => null,
		_ => files.ReadAllBytes (path),
	};
}

/// <summary>A successful save wrote a malformed file, or one that lost its payload.</summary>
public sealed class SavedOutputException (string message) : AssertFailedException (message);
