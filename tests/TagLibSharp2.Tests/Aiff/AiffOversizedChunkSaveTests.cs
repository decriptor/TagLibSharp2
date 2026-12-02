// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Aiff;

/// <summary>
/// The review's aif-ssnd-ffff.aif (an SSND size of 0xFFFFFFFF, the placeholder a streamed writer leaves) and
/// aif-comm-19.aif (a COMM size of 19, so COMM takes a byte of SSND's header): a save threw
/// <see cref="InvalidOperationException"/> ("Cannot render an AIFF file larger than supported memory."), because it
/// sized the file by each chunk's declared size. It now writes each chunk with the bytes it holds, as a WAV save does
/// (#197): the save succeeds on every read and save entry point, and the file it writes reads as the source did.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Aiff")]
public sealed class AiffOversizedChunkSaveTests
{
	static byte[] Placeholder ()
	{
		var aiff = TestBuilders.Aiff.CreateMinimal (soundBytes: 64);
		BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (aiff.AsSpan ().IndexOf ("SSND"u8) + 4), uint.MaxValue);
		return aiff;
	}

	static byte[] Comm19 ()
	{
		var aiff = TestBuilders.Aiff.CreateMinimal (soundBytes: 64);
		BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (aiff.AsSpan ().IndexOf ("COMM"u8) + 4), 19);
		return aiff;
	}

	static readonly string[] Files = ["ssnd-ffff", "comm-19"];

	static readonly string[] Reads = ["format-path", "path", "data"];

	static readonly string[] Overloads = ["sync", "async", "source"];

	public static IEnumerable<object[]> Rows () =>
		from file in Files
		from read in Reads
		from overload in Overloads
		select new object[] { file, read, overload };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task Save_WritesTheBytesPresent (string file, string read, string overload)
	{
		var original = file == "ssnd-ffff" ? Placeholder () : Comm19 ();
		var files = new MockFileSystem ();
		files.AddFile ("/in.aif", original);
		var aiff = read switch {
			"format-path" => AiffFile.ReadFromFile ("/in.aif", files).File!,
			"path" => (AiffFile)MediaFile.Read ("/in.aif", files).File!,
			_ => (AiffFile)MediaFile.ReadFromData (original, "/in.aif").File!,
		};
		var before = Describe (aiff);

		var saved = overload switch {
			"sync" => aiff.SaveToFile ("/out.aif", files),
			"async" => await aiff.SaveToFileAsync ("/out.aif", files),
			_ => aiff.SaveToFile (read == "data" ? "/out.aif" : "/in.aif", files),
		};

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var written = files.ReadAllBytes (files.FileExists ("/out.aif") ? "/out.aif" : "/in.aif");
		Assert.AreEqual ((uint)(written.Length - 8), BinaryPrimitives.ReadUInt32BigEndian (written.AsSpan (4)), "the FORM size is the file's");
		for (var at = 12; at < written.Length;) {
			var size = BinaryPrimitives.ReadUInt32BigEndian (written.AsSpan (at + 4));
			Assert.IsLessThanOrEqualTo ((long)written.Length, at + 8L + size + (size & 1), $"the chunk at {at} is written with the size of its bytes");
			at += 8 + (int)size + (int)(size & 1);
		}
		Assert.AreEqual (before, Describe (AiffFile.Read (written).File!));
	}

	static string Describe (AiffFile file) =>
		$"{file.Properties?.Duration}/{file.Properties?.SampleRate}/{file.Properties?.Channels}";
}
