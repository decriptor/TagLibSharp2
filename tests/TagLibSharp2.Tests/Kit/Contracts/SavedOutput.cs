// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The checks every successful contract save is held to, from the specifications and not through the library's readers:
/// the file it wrote is well-formed by its own container fields (<see cref="ContainerSizes"/>), each MP4 chunk offset
/// names the bytes it named in the source, and it carries the source's payload as often as the source did, byte for
/// byte. <see cref="SaveEntry.Save"/> runs them, so C1 to C4,
/// Clear, the capability rows and the sequences check every file they write, and so does every fresh read they compare
/// with.
/// </summary>
/// <remarks>
/// A source that is itself malformed (a corpus file another writer damaged) is still held to any new structural problem
/// the save introduces: only problems already present in the source are ignored, because what the save inherits is not
/// its doing (<see cref="New"/>, which matches them by check, as their offsets move). The payload is found in the source, never asked of the library:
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

	/// <summary>How much of a container-less stream is taken for its payload.</summary>
	public const int StreamPrefix = 4096;

	/// <summary>
	/// Fails, with <see cref="SavedOutputException"/>, when <paramref name="written"/>, saved from a file whose bytes were
	/// <paramref name="source"/>, is malformed or does not carry the source's payload as often.
	/// </summary>
	public static void Check (byte[] source, byte[] written)
	{
		// A save that drops a container the source had is malformed. A tag is not that container: MPEG, ADTS,
		// Monkey's Audio, Musepack and WavPack are streams ContainerSizes does not name, so removing their only
		// tag leaves no kind and is still a valid save. "no structure this checks" is filtered below.
		var problems = new List<string> ();
		var sourceKinds = ContainerSizes.KindsOf (source);
		if (HasContainer (sourceKinds) && !HasContainer (ContainerSizes.KindsOf (written)))
			problems.Add ("the saved file is malformed: it lost the structure the source had");
		else {
			// A save whose input was already malformed still answers for a problem the input did not have. The second
			// save of a contract reads the first save's bytes, and those must not hide the second save's own damage.
			foreach (var problem in New (source, written))
				if (!problem.Contains ("where no stream starts", StringComparison.Ordinal) || StartsAStream (source))
					problems.Add (problem);
		}
		// Only an ISO BMFF source has chunk offsets, so no other file is walked for them.
		if (sourceKinds.Contains ("ISO BMFF") && MovedChunk (source, written) is { } moved)
			problems.Add (moved);
		if (Payload (source) is { } payload) {
			var before = Count (source, payload);
			var after = Count (written, payload);
			if (after != before)
				problems.Add ($"the saved file does not keep its payload: {payload.Length} payload bytes occur {before} time(s) in the source, {after} in the saved file");
		}

		// A lone payload loss, or a lone dropped container, keeps the sentence those checks have always thrown.
		// Anything else is one line per problem, so a known structural failure cannot hide a lost payload.
		if (problems.Count == 1 && (problems[0].StartsWith ("the saved file is malformed: it lost", StringComparison.Ordinal)
			|| problems[0].StartsWith ("the saved file does not keep its payload", StringComparison.Ordinal)))
			throw new SavedOutputException (problems[0]);
		if (problems.Count > 0)
			throw new SavedOutputException ($"the saved file is malformed: {problems.Count} problem(s)" + string.Concat (problems.Select (problem => "\n  " + problem)));
	}

	/// <summary>How many bytes at a chunk offset are compared with the bytes the source's offset names.</summary>
	public const int ChunkHead = 16;

	// ISO/IEC 14496-12 §8.7.5: a chunk offset is the chunk's position from the start of the file, so a save that moves
	// the media rewrites it, and it still names the bytes it named in the source: up to ChunkHead of them, and none
	// past the end of the mdat they lie in, where a box the save may change follows. No edit the contracts make adds
	// or removes a chunk, so a saved file with another number of chunk offsets has lost or gained a table, and that is
	// the problem. Otherwise each offset the source holds inside an mdat is compared, and the first one that names
	// other bytes is the problem.
	static string? MovedChunk (byte[] source, byte[] written)
	{
		var before = ContainerSizes.ChunkOffsets (source);
		var after = ContainerSizes.ChunkOffsets (written);
		if (before.Count != after.Count)
			return $"the saved file holds {after.Count} chunk offset(s); the source holds {before.Count}";
		for (var i = 0; i < before.Count; i++) {
			var was = Head (source, before[i]);
			if (was.Length == 0)
				continue;
			var now = Head (written, after[i]);
			if (!was.SequenceEqual (now))
				return $"chunk offset {i + 1} of {before.Count} is {after[i].Offset}, where the saved file holds {Convert.ToHexString (now)}; the source's is {before[i].Offset}, where it holds {Convert.ToHexString (was)}";
		}

		return null;
	}

	static ReadOnlySpan<byte> Head (byte[] file, (ulong Offset, long MediaEnd) chunk) =>
		chunk.MediaEnd == 0 ? [] : file.AsSpan ((int)chunk.Offset, (int)Math.Min (ChunkHead, chunk.MediaEnd - (long)chunk.Offset));

	// ID3 and APE are tags a save may remove. The other kinds are the container itself.
	static readonly HashSet<string> TagKinds = new (StringComparer.Ordinal) { "ID3v2", "ID3v1", "APEv2" };

	static bool HasContainer (IReadOnlyList<string> kinds)
	{
		foreach (var kind in kinds)
			if (!TagKinds.Contains (kind))
				return true;
		return false;
	}

	/// <summary>
	/// The structural problems of <paramref name="written"/> its source did not have: per check, those past the number of
	/// that check's problems in the source. A message names offsets, which move when a save changes the length before
	/// the damage, so a problem the output inherits is matched by its check, not its text; of a check with more problems
	/// than the source, the messages the source does not have are reported (all of them when every one matches).
	/// </summary>
	public static List<string> New (byte[] source, byte[] written)
	{
		var before = ContainerSizes.Findings (source).Where (f => f.Message != "no structure this checks").ToList ();
		var after = ContainerSizes.Findings (written).Where (f => f.Message != "no structure this checks").ToList ();
		var problems = new List<string> ();
		foreach (var check in after.GroupBy (f => f.Check)) {
			var had = before.Where (f => f.Check == check.Key).Select (f => f.Message).ToList ();
			if (check.Count () <= had.Count)
				continue;
			var unmatched = check.Select (f => f.Message).Where (m => !had.Contains (m)).ToList ();
			problems.AddRange (unmatched.Count > 0 ? unmatched : check.Select (f => f.Message));
		}

		return problems;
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
		if (body is not null || !ContainerSizes.StartsAStream (file.AsSpan (start, stop - start)))
			return null;
		return file.AsSpan (start, Math.Min (StreamPrefix, stop - start)).ToArray ();
	}

	// Whether the body after the leading tags starts a stream: a "no stream starts after the tag" in a file whose source
	// did not start one either (a file that is no audio, or junk after a tag) is not the save's doing.
	static bool StartsAStream (byte[] file)
	{
		var (start, stop, body) = ContainerSizes.Extent (file);
		return body is not null || ContainerSizes.StartsAStream (file.AsSpan (start, stop - start));
	}

	/// <summary>The problem lines of a <see cref="SavedOutputException"/> message, or the message when it lists none.</summary>
	public static IReadOnlyList<string> Lines (string message) =>
		[.. KnownFailureAttribute.ProblemLines (message).Select (line => line.Trim ())];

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
	public static byte[]? Peek (IFileSystem files, string path)
	{
		if (files is FaultInjectingFileSystem faults)
			return faults.Files.GetValueOrDefault (path);
		if (files is CountingFileSystem counting)
			return counting.Peek (path);
		if (!files.FileExists (path))
			return null;
		return files.ReadAllBytes (path);
	}
}

/// <summary>A successful save wrote a malformed file, or one that lost its payload.</summary>
public sealed class SavedOutputException (string message) : AssertFailedException (message);
