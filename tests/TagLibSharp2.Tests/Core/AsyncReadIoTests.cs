// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Audible;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Audible;
using TagLibSharp2.Tests.Id3;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Riff;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// Every async stream reader reads its stream through <c>ReadAsync</c> alone: over a stream whose synchronous reads throw,
/// each reads the file it reads from memory. Each row is a shape that takes a reader down a path of its own: a stack of
/// ID3v2 tags and a run of ID3v1 tags (#195), and an ID3v2.4 tag that flags a footer (#202).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class AsyncReadIoTests
{
	// Longer than the MP3 read's first window (32 KB of audio after the tags), so the read takes its windowed path, where
	// it reads a stack and a run from the stream, rather than reading the whole file at once.
	static readonly byte[] LongMp3 = AacTestBuilder.Mp3Frames (400);

	public static IEnumerable<object[]> Shapes () => [
		["mp3-stack"], ["mp3-run"], ["mp3-stack-and-run"], ["mpg-stack"], ["mpg-run"], ["mpg-footer"], ["flac"], ["avi"],
		["audible"],
	];

	[TestMethod]
	[DynamicData (nameof (Shapes))]
	public async Task AsyncRead_OfAStreamThatOnlyReadsAsynchronously_ReadsTheFile (string shape)
	{
		var (bytes, expected) = Build (shape);
		using var stream = new AsyncOnlyStream (bytes);

		var (success, error, read) = await ReadAsync (shape, stream);

		Assert.IsTrue (success, $"{shape}: {error}");
		Assert.AreEqual (expected, read, shape);
	}

	// The file of each shape, and the title and album a reader shows for it. A stack's album is the inner tag's and a
	// run's the earlier tag's, so only a read that merged the whole stack or run shows it: the first ID3v2 tag's title
	// for a stack, the last ID3v1 tag's for a run, and the ID3v2 values when both are there (#195).
	static (byte[] Bytes, (string?, string?) TitleAndAlbum) Build (string shape) => shape switch {
		"mp3-stack" => (Id3StackTests.Stacked ("mp3", run: false, payload: LongMp3), ("OuterTitle", "InnerAlbum")),
		"mp3-run" => (Id3StackTests.Stacked ("mp3", head: false, payload: LongMp3), ("V1Outer", "V1Album")),
		"mp3-stack-and-run" => (Id3StackTests.Stacked ("mp3", payload: LongMp3), ("OuterTitle", "InnerAlbum")),
		"mpg-stack" => (Id3StackTests.Stacked ("mpg", run: false), ("OuterTitle", "InnerAlbum")),
		"mpg-run" => (Id3StackTests.Stacked ("mpg", head: false), ("V1Outer", "V1Album")),
		"mpg-footer" => (Nesting.Concat (
			new Id3v2Tag (Id3v2Version.V24) { Title = "Footed", Album = "FootAlbum" }.Render (0, withFooter: true).ToArray (),
			Mpeg.MpegPsTestBuilder.ProgramStream ()), ("Footed", "FootAlbum")),
		"flac" => (FlacWithTitle (), ("FlacTitle", null)),
		"avi" => (AviWithTitle (), ("AviTitle", null)),
		"audible" => (AudibleTestBuilder.Create (), ("A Test Book (Unabridged)", null)),
		_ => throw new ArgumentOutOfRangeException (nameof (shape), shape, null),
	};

	static async Task<(bool Success, string? Error, (string?, string?) TitleAndAlbum)> ReadAsync (string shape, Stream stream)
	{
		var none = CancellationToken.None;
		switch (shape.Split ('-')[0]) {
			case "mp3": {
					var read = await Mp3File.ReadAsync (stream, none);
					return (read.IsSuccess, read.Error, (read.File?.Tag?.Title, read.File?.Tag?.Album));
				}
			case "mpg": {
					var read = await MpegPsFile.ReadAsync (stream, null, null, none);
					return (read.IsSuccess, read.Error, (read.File?.Tag?.Title, read.File?.Tag?.Album));
				}
			case "flac": {
					var read = await FlacFile.ReadAsync (stream, none);
					return (read.IsSuccess, read.Error, (read.File?.Tag?.Title, read.File?.Tag?.Album));
				}
			case "avi": {
					var read = await AviFile.ReadAsync (stream, null, null, none);
					return (read.IsSuccess, read.Error, (read.File?.Tag.Title, read.File?.Tag.Album));
				}
			default: {
					var read = await AudibleFile.ReadAsync (stream, null, null, none);
					return (read.IsSuccess, read.Error, (read.File?.Tag?.Title, read.File?.Tag?.Album));
				}
		}
	}

	static byte[] FlacWithTitle ()
	{
		var minimal = TestBuilders.Flac.CreateMinimal ();
		var flac = FlacFile.Read (minimal).File!;
		flac.Tag!.Title = "FlacTitle";
		return flac.Render (minimal).ToArray ();
	}

	static byte[] AviWithTitle ()
	{
		var builder = new AviTestBuilder ();
		builder.Info.Add (("INAM", "AviTitle"));
		return builder.Build ();
	}
}
