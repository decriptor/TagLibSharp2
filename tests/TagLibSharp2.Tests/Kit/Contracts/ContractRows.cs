// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>The rows the contracts are data-driven over, and the helpers their assertions share.</summary>
public static class ContractRows
{
	/// <summary>#280: what the refusal says.</summary>
	public const string Refused = "Cannot save this";

	/// <summary>#280: why.</summary>
	public const string RefusedWhy = "an object read from a stream or data does not take a save as its new source, so its next span save is refused";

	/// <summary>Every fixture by name.</summary>
	public static IEnumerable<object[]> Fixtures () => FormatRegistry.All.Select (fixture => new object[] { fixture.Name });

	/// <summary>Every fixture × every read entry.</summary>
	public static IEnumerable<object[]> FixtureReads () =>
		FormatRegistry.All.SelectMany (fixture => ReadEntry.All.Select (read => new object[] { fixture.Name, read.Name }));

	/// <summary>Each of <paramref name="fixtures"/> × every save entry its type has.</summary>
	public static IEnumerable<object[]> FixtureSaves (IEnumerable<ContractFixture> fixtures) =>
		fixtures.SelectMany (fixture => SaveEntry.All.Where (save => fixture.FileType is { } type && save.IsOn (type))
			.Select (save => new object[] { fixture.Name, save.Name }));

	/// <summary>A short, stable label for bytes in a failure message: their length and the start of their SHA-256.</summary>
	public static string Label (byte[]? bytes) =>
		bytes is null ? "none" : $"{bytes.Length}B:{Convert.ToHexString (SHA256.HashData (bytes))[..10]}";

	/// <summary>A result as text, for a failure message.</summary>
	public static string Describe (FileWriteResult? result) =>
		result is not { } r ? "no such save" : r.IsSuccess ? "saved" : "failed: " + r.Error;

	/// <summary>What a refused save's error says after a read that left the pictures out (library rule 9).</summary>
	public const string PicturesSkipped = "pictures were not loaded";

	/// <summary>What a refused save's error says when it needs the file the object was read from, and there is none.</summary>
	public const string NoSource = "No source path available";

	// The file types whose read has no picture to leave out: a SkipPictures read is a whole read, and every save writes.
	static readonly HashSet<string> NoPicturesToSkip = ["StillImageFile"];

	/// <summary>
	/// What a path save (one that is not given the source's bytes) does after a read with no source, per file type: the
	/// reads after which it writes (a pattern of read entry names), what its error says after the others, and why. A read
	/// from data or from a non-seekable stream gives the object the whole file; a read from a seekable stream keeps a window
	/// of it. These are the library's own rules, not a format's: no format spec says where a save's audio comes from. #280
	/// (what a second save of an object read without a source writes) changes none of them: each line is about whether the
	/// first path save writes. #290 (dropping or refreshing the original data a path read keeps) touches path reads only.
	/// </summary>
	public static readonly IReadOnlyDictionary<string, (string WritesAfter, string Refusal, string Why)> PathSaveAfterSourceless = new Dictionary<string, (string, string, string)> {
		["AacFile"] = ("", NoSource, Streamed),
		["AiffFile"] = ("data|noseek", "Cannot save an AIFF file whose sound data was not loaded", SoundLoaded),
		["AsfFile"] = ("data|noseek", NoSource, Kept),
		["AudibleFile"] = ("data|noseek", NoSource, Kept),
		["AviFile"] = ("", NoSource, Streamed),
		["DffFile"] = ("data|noseek", NoSource, Kept),
		["DsfFile"] = ("", NoSource, Streamed),
		["FlacFile"] = ("", NoSource, Streamed),
		["MatroskaFile"] = ("", NoSource, Streamed),
		["MonkeysAudioFile"] = ("data|noseek", NoSource, Kept),
		["Mp3File"] = ("", NoSource, Streamed),
		["Mp4File"] = ("", NoSource, Streamed),
		["MpegPsFile"] = ("", NoSource, Streamed),
		["MusepackFile"] = ("data|noseek", NoSource, Kept),
		["OggFlacFile"] = ("data|noseek", NoSource, Kept),
		["OggOpusFile"] = ("", NoSource, Streamed),
		["OggVorbisFile"] = ("", NoSource, Streamed),
		["StillImageFile"] = ("*", "", "an image object holds its whole file whatever the read, and saves from it"),
		["WavFile"] = ("data|noseek", "Cannot save a WAV file whose sample data was not loaded", SoundLoaded),
		["WavPackFile"] = ("data|noseek", NoSource, Kept),
	};

	// The reasons of PathSaveAfterSourceless.
	const string Streamed = "a path save copies the audio from the file the object was read from, in chunks (PathSave); a read with no path has none, so the save refuses (library rule 9)";
	const string Kept = "a read that holds the whole file keeps it as the original data and a path save writes from it; a seekable stream read keeps a window, and the save refuses";
	const string SoundLoaded = "a read that holds the whole file loads the sound data and a path save writes it; a seekable stream read does not load it, and the save refuses";

	/// <summary>
	/// What a save of a file of <paramref name="fileType"/>, read on <paramref name="read"/>, must do on
	/// <paramref name="save"/>, and the refusal its error must name when it fails. A file whose pictures were not loaded
	/// fails every save (<see cref="IMediaFile.PicturesLoaded"/>); so does a save over the source after a read that had
	/// none; a path save after a read with no source does what <see cref="PathSaveAfterSourceless"/> declares for the type.
	/// </summary>
	public static Expectation Expected (Type fileType, ReadEntry read, SaveEntry save)
	{
		if (read.SkipsPictures && !NoPicturesToSkip.Contains (fileType.Name))
			return new (SaveOutcome.Fails, PicturesSkipped);
		if (save.Target == SaveTarget.Source && !read.HasSource)
			return new (SaveOutcome.Fails, NoSource);
		if (!read.HasSource && !save.FromSourceBytes) {
			if (!PathSaveAfterSourceless.TryGetValue (fileType.Name, out var line))
				throw new InvalidOperationException ($"{fileType.Name} has no line in ContractRows.PathSaveAfterSourceless: add one");
			return KnownFailureAttribute.Matches (line.WritesAfter, read.Name) ? Expectation.Writes : new (SaveOutcome.Fails, line.Refusal);
		}
		return Expectation.Writes;
	}

	/// <summary>Whether a file of <paramref name="fileType"/> read on <paramref name="read"/> has its pictures loaded.</summary>
	public static bool PicturesLoaded (Type fileType, ReadEntry read) => !read.SkipsPictures || NoPicturesToSkip.Contains (fileType.Name);

	/// <summary>The read entries after which <paramref name="save"/> must write a file of <paramref name="fileType"/>.</summary>
	public static IReadOnlyList<ReadEntry> ReadsThatWrite (SaveEntry save, Type fileType) =>
		[.. ReadEntry.All.Where (read => Expected (fileType, read, save).Outcome == SaveOutcome.Writes)];

	/// <summary>The read entries after which <paramref name="save"/> must refuse a file of <paramref name="fileType"/>.</summary>
	public static IReadOnlyList<ReadEntry> ReadsThatRefuse (SaveEntry save, Type fileType) =>
		[.. ReadEntry.All.Where (read => Expected (fileType, read, save).Outcome == SaveOutcome.Fails)];

	/// <summary>
	/// Checks a failed save's error against the refusal it must name: a save that fails for another reason (a missing
	/// guard that lets the save reach the source read and fail there) is a different failure.
	/// </summary>
	public static string? WrongRefusal (Expectation expected, FileWriteResult? result) =>
		expected.Outcome == SaveOutcome.Fails && result is { IsSuccess: false } r && !(r.Error ?? "").Contains (expected.Refusal, StringComparison.Ordinal)
			? $"failed with \"{r.Error}\", where the refusal names \"{expected.Refusal}\""
			: null;

	/// <summary>Each of <paramref name="paths"/> as a label of its bytes, or "absent": what a failed save must leave alone.</summary>
	public static string[] Snapshot (IFileSystem files, params string[] paths) =>
		[.. paths.Select (path => files.FileExists (path) ? Label (files.ReadAllBytes (path)) : "absent")];

	/// <summary>Fails with every problem found, one per line, when there are any.</summary>
	public static void AssertNone (IReadOnlyCollection<string> problems, string what)
	{
		if (problems.Count > 0)
			Assert.Fail ($"{what}: {problems.Count} problem(s)\n  " + string.Join ("\n  ", problems));
	}
}

/// <summary>What a save must do, given how its file was read (<see cref="ContractRows.Expected"/>).</summary>
public enum SaveOutcome
{
	/// <summary>It writes what the reference, or a fresh read, writes.</summary>
	Writes,

	/// <summary>It fails, writes nothing, leaves the object as it was, and its error names the refusal.</summary>
	Fails,
}

/// <summary>What a save must do, and the text its error must hold when it must fail.</summary>
public readonly record struct Expectation (SaveOutcome Outcome, string Refusal = "")
{
	/// <summary>A save that must write.</summary>
	public static Expectation Writes { get; } = new (SaveOutcome.Writes);
}
