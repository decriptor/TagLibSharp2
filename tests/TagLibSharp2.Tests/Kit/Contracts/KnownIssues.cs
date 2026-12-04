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

	/// <summary>#263: the performer-role frames of ID3v2.4 in a v2.3 tag (<see cref="SavedOutput"/>).</summary>
	public const string PerformerRoleFrames = "frame TMCL, which only v2.4 defines|frame TIPL, which only v2.4 defines";

	/// <summary>#263.</summary>
	public const string PerformerRoleFramesWhy = "an ID3v2.3 tag is written with the v2.4-only TMCL and TIPL frames for performer roles";

	/// <summary>#271: the other frames only ID3v2.4 defines, in a v2.3 tag (<see cref="SavedOutput"/>).</summary>
	public const string V24Frames = "frame TDTG, which only v2.4|frame TMOO, which only v2.4|frame TSOA, which only v2.4|frame TSOP, which only v2.4|frame TSOT, which only v2.4|frame TSST, which only v2.4";

	/// <summary>#271.</summary>
	public const string V24FramesWhy = "an ID3v2.3 tag is written with v2.4-only frames (TSST, TMOO, TDTG and the sort frames)";

	/// <summary>#298: a chained Ogg file saved as one logical stream (<see cref="SavedOutput"/>).</summary>
	public const string ChainMerged = "has a BOS flag, but it is not stream|follows stream";

	/// <summary>#298.</summary>
	public const string ChainMergedWhy = "a save merges the links of a chained Ogg stream into one logical stream";

	/// <summary>#299: a header-only Ogg stream saved with no page flagged EOS (<see cref="SavedOutput"/>).</summary>
	public const string EosLost = "has no page with the EOS flag";

	/// <summary>#299.</summary>
	public const string EosLostWhy = "a save of a stream whose last page is a header page clears that page's EOS flag, so no page ends the stream";

	/// <summary>#299's fixtures: the header-only Ogg Vorbis and Ogg FLAC streams.</summary>
	public const string HeaderOnlyOgg = "ogg.headers|oga.headers";

	/// <summary>
	/// #263 and #271's fixtures: the built files that carry an ID3v2 tag the view or a variant writes at v2.3, and their
	/// corpus formats.
	/// </summary>
	public const string Id3v2Carriers = "aac|aac.ape|aac.bare|aif|aif.id3|avi|dff|dff.bare|dsf|dsf.bare|mp3.bare|mp3.v1|mp3.v23|mp3.v24|mp3.v24+v1|mpg|mpg.bare|wav|wav.id3v23|wav.info";

	/// <summary>#298's fixtures: the built chained file, and the corpus files with more than one link.</summary>
	public const string Chained = "opus.chained|corpus:opus/chain_nooffset.opus|corpus:opus/chain_offset.opus|corpus:opus/test-multichannel.opus|corpus:ybrid/opus/440Hz-v1.opus";
}
