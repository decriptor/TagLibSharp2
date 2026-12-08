// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// A <see cref="SaveSequence"/> failure a filed issue explains, matched on what failed rather than on the seed that
/// found it: the fixture (and, where the entry says so, that the file held no tag), the read entry, an edit made since
/// the object last described the file, and the property the step broke. Any seed that reaches the same bug is
/// recognised, and a seed that reaches another bug is not hidden.
/// </summary>
/// <param name="Issue">The issue that tracks the failure.</param>
/// <param name="Fixtures">The fixtures it shows on (<c>|</c> separates alternatives, <c>*</c> matches any run).</param>
/// <param name="Reads">The read entries the object must have come from (same pattern syntax).</param>
/// <param name="Edits">The edits, one of which the failing step's pending edits must hold (same pattern syntax).</param>
/// <param name="Property">What the failing step broke.</param>
/// <param name="Why">What fails, in a few words.</param>
public sealed record KnownSequenceFailure (int Issue, string Fixtures, string Reads, string Edits, SequenceProperty Property, string Why)
{
	/// <summary>Whether the entry covers only files that held no stored tag when they were read.</summary>
	public bool UntaggedOnly { get; init; }

	/// <summary>Whether the entry covers only a step after a save over the source made the object describe what it wrote.</summary>
	public bool AfterASaveOnly { get; init; }

	/// <summary>
	/// What the failure says, as <see cref="KnownFailureAttribute.Expect"/> does (every listed problem contains one
	/// alternative), or empty when the property alone says enough.
	/// </summary>
	public string Expect { get; init; } = "";

	/// <summary>Whether this entry covers sequences on <paramref name="fixture"/>.</summary>
	public bool CoversFixture (string fixture) => KnownFailureAttribute.Matches (Fixtures, fixture);

	/// <summary>Whether <paramref name="report"/> failed on this entry's fixture, read, edits and property.</summary>
	public bool Covers (SaveSequence.Report report) =>
		report.Failure is { } failure && failure.Property == Property && CoversFixture (report.Fixture)
		&& KnownFailureAttribute.Matches (Reads, report.Read) && (!UntaggedOnly || report.Untagged) && (!AfterASaveOnly || failure.AfterASave)
		&& failure.Pending.Any (edit => KnownFailureAttribute.Matches (Edits, edit));

	/// <summary>Whether one problem <paramref name="line"/> of a failure says what <see cref="Expect"/> says (any line, when there is no Expect).</summary>
	public bool ExplainsLine (string line) => Expect.Length == 0 || new KnownFailureAttribute (Issue) { Expect = Expect }.ExplainsLine (line);

	/// <summary>Whether one line is this failure, given the other lines. A longer fresh read counts for the emptied tag only with a frameless line.</summary>
	public bool ExplainsLineAmong (string line, IReadOnlyList<string> lines) =>
		Expect.Length == 0 || new KnownFailureAttribute (Issue) { Expect = Expect }.ExplainsIn (line, lines);

	/// <summary>Whether <paramref name="report"/> failed as this entry says, on every problem line.</summary>
	public bool Explains (SaveSequence.Report report) => Covers (report) && Lines (report) is var lines && lines.All (line => ExplainsLineAmong (line, lines));

	/// <summary>Whether <paramref name="report"/> failed as this entry says on some problem line: the entry's bug still happens.</summary>
	public bool Reaches (SaveSequence.Report report) => Covers (report) && Lines (report) is var lines && lines.Any (line => ExplainsLineAmong (line, lines));

	/// <summary>The problem lines of <paramref name="report"/>'s failure (<see cref="KnownFailureAttribute.Problems"/>), or its message.</summary>
	public static IReadOnlyList<string> Lines (SaveSequence.Report report) =>
		KnownFailureAttribute.ProblemLines (report.Failure?.Message);

	/// <inheritdoc/>
	public override string ToString () => $"#{Issue} ({Why})";
}
