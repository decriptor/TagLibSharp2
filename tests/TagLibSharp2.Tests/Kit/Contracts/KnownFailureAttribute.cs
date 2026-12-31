// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Rows of a data-driven contract that fail on main for a filed issue. The rows are matched on their leading arguments,
/// each compared as text with a pattern: <c>|</c> separates alternatives, and <c>*</c> in an alternative matches any run
/// of characters (<c>*.bare|flac.picture</c>). An entry whose patterns would also match built rows that pass names the
/// built rows it covers instead (<see cref="Listed"/>). Every built-fixture row an entry matches must fail, and fail as
/// <see cref="Expect"/> says. Put it on a method
/// marked <see cref="ContractTestMethodAttribute"/>, which reports the row inconclusive, naming the issue, while it
/// fails, and fails the row once it passes, so the fix deletes the attribute.
/// </summary>
/// <remarks>
/// A corpus row (its first argument starts with <c>corpus:</c>) that an entry matches may pass: the corpus is whatever
/// <see cref="Corpus.Variable"/> names on the machine, so an entry can only say which of its files may show the issue.
/// </remarks>
[AttributeUsage (AttributeTargets.Method, AllowMultiple = true)]
public sealed class KnownFailureAttribute (int issue, params string[] row) : Attribute
{
	/// <summary>The issue that tracks the failure.</summary>
	public int Issue { get; } = issue;

	/// <summary>The patterns for the rows' leading arguments.</summary>
	public IReadOnlyList<string> Row { get; } = row;

	/// <summary>What fails, in a few words.</summary>
	public string Why { get; init; } = "";

	/// <summary>
	/// What the failure says, as text that every problem the row reports contains (<c>|</c> separates alternatives).
	/// A row that fails with any other problem stays failed, so the entry cannot hide a second bug in the same rows. A
	/// message that lists problems (<see cref="ContractRows.AssertNone"/>, one per indented line) must match on every
	/// line; any other message must contain one alternative. Required: an entry without it hides nothing.
	/// </summary>
	public string Expect { get; init; } = "";

	/// <summary>Whether <paramref name="message"/>, a failure of a matched row, is the failure this entry is for.</summary>
	public bool Explains (string? message) =>
		!string.IsNullOrEmpty (message) && Expect.Length > 0
		&& ProblemLines (message) is var lines && lines.All (ExplainsLine);

	/// <summary>Whether one problem line, or a whole message that lists none, says what <see cref="Expect"/> says.</summary>
	public bool ExplainsLine (string text) =>
		Expect.Length > 0 && Expect.Split ('|', StringSplitOptions.RemoveEmptyEntries).Any (alternative => text.Contains (alternative, StringComparison.Ordinal));

	/// <summary>
	/// The problems <paramref name="message"/> lists (<see cref="ContractRows.AssertNone"/>: a count of problem(s), then one
	/// indented line each), or none when it is a single failure.
	/// </summary>
	public static IReadOnlyList<string> Problems (string message) =>
		message.Contains ("problem(s)", StringComparison.Ordinal)
			? [.. message.Split ('\n').Where (line => line.StartsWith ("  ", StringComparison.Ordinal) && !line.TrimStart ().StartsWith ("at ", StringComparison.Ordinal))]
			: [];

	/// <summary>
	/// The problem lines of <paramref name="message"/> (<see cref="Problems"/>), or <paramref name="message"/> itself
	/// when it lists none (empty when null).
	/// </summary>
	internal static IReadOnlyList<string> ProblemLines (string? message) =>
		message is null ? [] : Problems (message) is { Count: > 0 } problems ? problems : [message];

	/// <summary>
	/// The name of a list in <see cref="KnownFailureRows"/> that holds the built rows this entry covers, one per line,
	/// or empty when the patterns alone say. A built row the patterns match is covered only when it is listed; a corpus
	/// row is covered when the patterns match it.
	/// </summary>
	public string Listed { get; init; } = "";

	/// <summary>
	/// A pattern for the name of the type a corpus file reads as (<c>Mp4File</c>, <c>Mp3File|WavFile</c>), or empty for
	/// any. A corpus file's name does not say what it is: <see cref="TagLibSharp2.Core.MediaFile"/> reads a file by its
	/// signature, so an MP4 file named <c>song.aac</c> is an MP4 file. An entry for a failure of one format's files
	/// covers the corpus rows of the files that read as that format, whatever they are called. Built rows are not
	/// affected: their names say which they are.
	/// </summary>
	public string CorpusReadsAs { get; init; } = "";

	/// <summary>
	/// Whether this entry covers a row with <paramref name="arguments"/>. <paramref name="readsAs"/> is the type the
	/// row's file reads as, for a corpus row held to <see cref="CorpusReadsAs"/>; when null it is looked up by the
	/// fixture's name in <see cref="FormatRegistry"/>, and a file that is not there is not covered.
	/// </summary>
	public bool Matches (object?[]? arguments, Type? readsAs = null)
	{
		if (arguments is null || arguments.Length == 0 || Row.Count > arguments.Length)
			return false;
		var values = arguments.Select (argument => Convert.ToString (argument, CultureInfo.InvariantCulture) ?? "").ToArray ();
		var corpus = values[0].StartsWith (ContractTestMethodAttribute.CorpusPrefix, StringComparison.Ordinal);
		if (!Row.Select ((pattern, i) => Matches (pattern, values[i])).All (match => match))
			return false;
		if (corpus && CorpusReadsAs.Length > 0)
			return (readsAs ?? FormatRegistry.Find (values[0])?.FileType) is { } type && Matches (CorpusReadsAs, type.Name);
		return Listed.Length == 0 || corpus || KnownFailureRows.Lists (Listed, values);
	}

	/// <summary>
	/// Whether <paramref name="value"/> matches <paramref name="pattern"/>: <c>|</c> separates alternatives, and <c>*</c>
	/// matches any run of characters. Corpus file names match case-insensitively so uppercase extensions on disk still match.
	/// </summary>
	internal static bool Matches (string pattern, string value)
	{
		var options = value.StartsWith (ContractTestMethodAttribute.CorpusPrefix, StringComparison.Ordinal)
			? RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
			: RegexOptions.CultureInvariant;
		return pattern.Split ('|').Any (alternative => Regex.IsMatch (value, "^" + string.Join (".*", alternative.Split ('*').Select (Regex.Escape)) + "$", options));
	}
}

/// <summary>
/// A <see cref="TestMethodAttribute"/> that honours <see cref="KnownFailureAttribute"/> (<see cref="Apply"/>): a matched row
/// that fails as an entry expects is inconclusive and names its issue; one that fails otherwise stays failed; a matched
/// built-fixture row that passes fails, so the entry is removed with the fix.
/// </summary>
[AttributeUsage (AttributeTargets.Method)]
public sealed class ContractTestMethodAttribute ([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
	: TestMethodAttribute (callerFilePath, callerLineNumber)
{
	/// <inheritdoc/>
	public override async Task<TestResult[]> ExecuteAsync (ITestMethod testMethod)
	{
		var results = await base.ExecuteAsync (testMethod).ConfigureAwait (false);
		var known = testMethod.GetAttributes<KnownFailureAttribute> ().Where (entry => entry.Matches (testMethod.Arguments)).ToList ();
		if (known.Count == 0 || Environment.GetEnvironmentVariable (SwitchVariable) == "off")
			return results;
		var corpus = testMethod.Arguments is [string first, ..] && first.StartsWith (CorpusPrefix, StringComparison.Ordinal);
		foreach (var result in results) {
			var (outcome, message) = Apply (known, result.Outcome, result.TestFailureException?.Message, corpus);
			if (outcome == result.Outcome && message == result.TestFailureException?.Message)
				continue;
			result.Outcome = outcome;
			// Replacing TestFailureException drops the row's own failure, so the label carries that message and the
			// exception that raised it stays the inner exception.
			var raised = result.TestFailureException;
			result.TestFailureException = outcome switch {
				UnitTestOutcome.Inconclusive => new AssertInconclusiveException (message ?? ""),
				_ when raised is not null => new AssertFailedException (message ?? "", raised),
				_ => new AssertFailedException (message ?? ""),
			};
		}
		return results;
	}

	/// <summary>The prefix of a corpus fixture's name.</summary>
	public const string CorpusPrefix = "corpus:";

	/// <summary>
	/// The environment variable that, set to <c>off</c>, reports every row as it ran, with no known failure applied: the run
	/// a <see cref="KnownFailureRows"/> list is regenerated from.
	/// </summary>
	public const string SwitchVariable = "TAGLIBSHARP2_KNOWN_FAILURES";

	/// <summary>
	/// What a row's result becomes, given the <paramref name="known"/> failures that match it: a failure whose every
	/// problem line some entry's Expect explains is inconclusive and names the entries that explain it (on a corpus row,
	/// the first); a failure with a line none explains stays failed and says so. A built row fails when an entry that
	/// covers it explains none of its lines or when it passes, so the fixed entry is removed; a corpus row that passes
	/// passes (the corpus differs from machine to machine). A failure keeps the row's own message under the label,
	/// because the result's exception is replaced.
	/// </summary>
	internal static (UnitTestOutcome Outcome, string? Message) Apply (IReadOnlyList<KnownFailureAttribute> known, UnitTestOutcome outcome, string? message, bool corpus)
	{
		static string Label (KnownFailureAttribute entry) => $"known failure #{entry.Issue}" + (entry.Why.Length > 0 ? $" ({entry.Why})" : "");
		if (known.Count == 0)
			return (outcome, message);
		if (outcome == UnitTestOutcome.Failed) {
			// A row two issues reach lists a problem of each: every line must be one an entry explains. On a built row every
			// entry that covers it must still explain one of them, so the fix of either issue fails the row.
			var lines = KnownFailureAttribute.ProblemLines (message);
			var explaining = known.Where (entry => lines.Any (entry.ExplainsLine)).ToList ();
			if (lines.Count > 0 && explaining.Count > 0 && lines.All (line => known.Any (entry => entry.ExplainsLine (line)))) {
				if (!corpus && known.Except (explaining).FirstOrDefault () is { } gone)
					return (UnitTestOutcome.Failed, WithWhatFailed ($"{Label (gone)} covers this row, but its failure is gone: remove the row from its entry", message));
				return (UnitTestOutcome.Inconclusive, string.Join (", ", (corpus ? explaining.Take (1) : explaining).Select (Label)));
			}
			var expects = string.Join (" / ", known.Select (entry => $"#{entry.Issue}: \"{entry.Expect}\""));
			return (UnitTestOutcome.Failed, WithWhatFailed ($"{string.Join (", ", known.Select (Label))} matches this row, but the row fails otherwise than its Expect ({expects}) says", message));
		}
		if (outcome == UnitTestOutcome.Passed && !corpus)
			return (UnitTestOutcome.Failed, $"{string.Join (", ", known.Select (Label))} now passes: remove its [KnownFailure] entry.");
		return (outcome, message);
	}

	static string WithWhatFailed (string label, string? message) =>
		string.IsNullOrEmpty (message) ? label : label + "\n" + message;
}
