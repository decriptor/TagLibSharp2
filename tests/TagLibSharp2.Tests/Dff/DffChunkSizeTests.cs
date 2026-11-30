// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Globalization;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Dff;

/// <summary>
/// DSDIFF 1.5 §2: a chunk's ckDataSize is a 64-bit unsigned count. A size near 2^64 does not fit the file, and the
/// chunk walk must end there instead of wrapping the size into an end that is back on the chunk (#177).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Dff")]
public sealed class DffChunkSizeTests
{
	// Each read runs in a child, so a walk that never ends fails the test at the timeout instead of hanging the run.
	[TestMethod]
	[DataRow ("COMT", "FFFFFFFFFFFFFFF4")]
	[DataRow ("COMT", "FFFFFFFFFFFFFFF3")]
	[DataRow ("DSD ", "FFFFFFFFFFFFFFF4")]
	[DataRow ("DSD ", "FFFFFFFFFFFFFFF3")]
	[DataRow ("DST ", "FFFFFFFFFFFFFFF4")]
	[DataRow ("ID3 ", "FFFFFFFFFFFFFFF4")]
	[DataRow ("ID3 ", "FFFFFFFFFFFFFFF3")]
	[DataRow ("ID3 ", "8000000000000000")]
	public void Read_ChunkSizePastTheFile_EndsTheWalkOnEveryEntryPoint (string id, string size)
	{
		var result = KitChild.Run (TimeSpan.FromSeconds (60), "kit-dff-chunk", id, size);

		Assert.AreEqual (0, result.ExitCode, result.Describe ());
		var lines = result.Output.Split ('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		Assert.HasCount (4, lines, result.Describe ());
		var span = lines.Single (l => l.StartsWith ("span ", StringComparison.Ordinal))["span ".Length..];
		foreach (var line in lines)
			Assert.AreEqual (span, line[(line.IndexOf (' ', StringComparison.Ordinal) + 1)..], result.Describe ());
	}

	/// <summary>The child side: a span, stream, path and in-memory read of the minimal file with one such chunk.</summary>
	public static int ReadEveryWay (string id, ulong size)
	{
		var chunk = new byte[12];
		System.Text.Encoding.ASCII.GetBytes (id).CopyTo (chunk, 0);
		BinaryPrimitives.WriteUInt64BigEndian (chunk.AsSpan (4), size);
		var bytes = TestBuilders.Dff.CreateMinimal ().Concat (chunk).ToArray ();
		var files = new MockFileSystem ();
		files.AddFile ("/huge.dff", bytes);

		Console.WriteLine ("span " + Describe (DffFile.Read (bytes)));
		Console.WriteLine ("stream " + Describe (MediaFile.Read (new MemoryStream (bytes), "huge.dff")));
		Console.WriteLine ("path " + Describe (MediaFile.Read ("/huge.dff", files)));
		Console.WriteLine ("data " + Describe (MediaFile.ReadFromData (bytes, "huge.dff")));
		return 0;
	}

	static string Describe (DffFileReadResult result) =>
		result.IsSuccess ? Describe (result.File!) : "failed: " + result.Error;

	static string Describe (MediaFileResult result) =>
		result.IsSuccess ? Describe ((DffFile)result.File!) : "failed: " + result.Error;

	static string Describe (DffFile file) => string.Create (CultureInfo.InvariantCulture,
		$"ok rate={file.SampleRate} channels={file.Channels} duration={file.Properties?.Duration} compressed={file.IsCompressed} id3={file.Id3v2Tag is not null}");
}
