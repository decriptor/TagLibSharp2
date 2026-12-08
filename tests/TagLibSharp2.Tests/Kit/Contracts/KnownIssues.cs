// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// What the failures of the filed issues that reach several contracts say (each a <see cref="KnownFailureAttribute.Expect"/>),
/// and why they fail: one place, so the contracts' entries for an issue cannot drift apart.
/// </summary>
internal static class KnownIssues
{
	/// <summary>#269: a saved ID3v2 tag with no frame (<see cref="SavedOutput"/>).</summary>
	public const string Frameless = "the tag holds no frame";

	/// <summary>#269.</summary>
	public const string FramelessWhy = "a save writes an ID3v2 tag left with no frame as a frameless tag (ID3v2.4.0 structure 4: a tag holds at least one frame); the fix writes no tag";

	/// <summary>Built ID3v2 carrier families (wildcarded so future variants such as <c>avi.id3</c> match).</summary>
	public const string Id3v2CarrierFamilies = "aac|aac.*|aif|aif.*|avi|avi.*|dff|dff.*|dsf|dsf.*|mp3|mp3.*|mpg|mpg.*|wav|wav.*";

	/// <summary>Corpus MPEG-PS extensions.</summary>
	public const string CorpusMpegPs = "corpus:*.mpe|corpus:*.mpeg|corpus:*.mpg|corpus:*.mpv|corpus:*.m1v|corpus:*.m2v|corpus:*.vob";

	/// <summary>Corpus AIFF extensions.</summary>
	public const string CorpusAiff = "corpus:*.aif|corpus:*.aifc|corpus:*.aiff";

	/// <summary>Corpus ASF / WMA / WMV extensions.</summary>
	public const string CorpusAsf = "corpus:*.asf|corpus:*.wma|corpus:*.wmv";

	/// <summary>Corpus Musepack extensions.</summary>
	public const string CorpusMpc = "corpus:*.mp+|corpus:*.mpc|corpus:*.mpp";

	/// <summary>Corpus MP4 / QuickTime extensions.</summary>
	public const string CorpusMp4 = "corpus:*.aax|corpus:*.m4a|corpus:*.m4b|corpus:*.m4p|corpus:*.m4v|corpus:*.mov|corpus:*.mp4";

	/// <summary>Corpus files that carry an ID3v2 tag.</summary>
	public const string CorpusId3v2 = "corpus:*.aac|" + CorpusAiff + "|corpus:*.avi|corpus:*.dff|corpus:*.dsf|corpus:*.mp3|" + CorpusMpegPs + "|corpus:*.wav";

	/// <summary>Corpus ID3v2 formats that hit #269 when initially untagged.</summary>
	public const string CorpusId3v2Bare = "corpus:*.aac|corpus:*.dff|corpus:*.dsf|corpus:*.mp3|" + CorpusMpegPs;

	/// <summary>Corpus formats whose second span save after a stream/data read refuses (#280).</summary>
	public const string CorpusRefusedSpan = "corpus:*.aa|corpus:*.aac|corpus:*.flac|corpus:*.mp3|" + CorpusMpegPs;
}
