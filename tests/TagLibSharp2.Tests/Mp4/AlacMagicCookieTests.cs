// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// The ALAC magic cookie: an "alac" full box (version and flags) holding ALACSpecificConfig, whose frame length,
/// compatible version, bit depth, rice parameters, channel count, max run, max frame bytes, average bitrate and sample
/// rate sit at body offsets 4, 8, 9, 10-12, 13, 14, 16, 20 and 24.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class AlacMagicCookieTests
{
	[ContractTestMethod]
	[DataRow ("24-bit stereo at 48 kHz")]
	[KnownFailure (294, "24-bit stereo at 48 kHz", Expect = "parses the cookie as null",
		Why = "the cookie is read one byte early, so a real file's cookie is rejected and its Bitrate is 0")]
	public void Parse_ReadsEachFieldWhereTheMagicCookieHasIt (string cookie)
	{
		var box = TestBuilders.Mp4.CreateAlacCookieBox (48000, 2, 24, averageBitrate: 1_536_000);

		var config = AlacMagicCookie.Parse (box.AsSpan (8));

		var parsed = config is { } c ? $"{c.SampleSize} bits, {c.Channels} channels, {c.AvgBitrate} bps, {c.SampleRate} Hz" : "null";
		Assert.AreEqual ("24 bits, 2 channels, 1536000 bps, 48000 Hz", parsed, $"{cookie}: parses the cookie as {parsed}");
	}
}
