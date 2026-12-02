// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Aiff;

/// <summary>
/// Review 4's N2: an AIFF file with no COMM chunk, such as aif-form-0.aif (a FORM size of 0, so the form ends before
/// its chunks), read as one with no audio properties, and a save reported success and wrote the 12 bytes of the FORM
/// header. Every AIFF file needs a COMM chunk, so the save is refused on every read and save entry point, and nothing
/// is written.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Aiff")]
public sealed class AiffSaveRefusalTests
{
	const string Source = "/in.aif";
	const string Target = "/out.aif";

	static readonly string[] Files = ["form-0", "form-4", "form-12", "no-comm"];

	static readonly string[] Reads = ["path", "async-path", "data", "stream", "format-path"];

	static readonly string[] Saves = ["sync-path", "async-path", "sync-source", "async-in-place"];

	public static IEnumerable<object[]> Rows () =>
		from file in Files
		from read in Reads
		from save in Saves
		select new object[] { file, read, save };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task NoComm_SaveIsRefusedAndWritesNothing (string file, string read, string save)
	{
		var bytes = Build (file);
		var files = new MockFileSystem ();
		files.AddFile (Source, bytes);
		var aiff = Open (read, bytes, files);
		Assert.IsNull (((IMediaFile)aiff).AudioProperties, "the read finds no COMM");

		var result = save switch {
			"sync-path" => aiff.SaveToFile (Target, files),
			"async-path" => await aiff.SaveToFileAsync (Target, files),
			"sync-source" => aiff.SaveToFile (Source, files),
			_ => await aiff.SaveToFileAsync (files),
		};

		Assert.IsFalse (result.IsSuccess);
		if (save != "async-in-place" || read is "path" or "async-path" or "format-path")
			Assert.AreEqual ("Cannot save an AIFF file that has no valid COMM chunk.", result.Error);
		Assert.IsFalse (files.FileExists (Target));
		CollectionAssert.AreEqual (bytes, files.ReadAllBytes (Source));
	}

	static AiffFile Open (string read, byte[] bytes, MockFileSystem files)
	{
		var result = read switch {
			"format-path" => AiffFile.ReadFromFile (Source, files),
			"stream" => AiffFile.Read (new MemoryStream (bytes, writable: false), null, null),
			"data" => AiffFile.Read (bytes),
			"async-path" => AiffFile.ReadFromFileAsync (Source, files).GetAwaiter ().GetResult (),
			_ => AsAiff (MediaFile.Read (Source, files)),
		};
		Assert.IsTrue (result.IsSuccess, read + ": " + result.Error);
		return result.File!;
	}

	static AiffFileReadResult AsAiff (MediaFileResult result) =>
		result.IsSuccess ? AiffFileReadResult.Success ((AiffFile)result.File!) : AiffFileReadResult.Failure (result.Error!);

	// The review's aif-form-0.aif and its siblings: a whole file whose FORM size ends the form before its chunks; and a
	// FORM that holds an SSND but no COMM.
	static byte[] Build (string file)
	{
		var aiff = TestBuilders.Aiff.CreateMinimal (soundBytes: 64);
		switch (file) {
			case "no-comm": {
					var comm = aiff.AsSpan ().IndexOf ("COMM"u8);
					byte[] without = [.. aiff.AsSpan (0, comm), .. aiff.AsSpan (comm + 8 + 18)];
					BinaryPrimitives.WriteUInt32BigEndian (without.AsSpan (4), (uint)(without.Length - 8));
					return without;
				}
			default:
				BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (4), uint.Parse (file[5..], System.Globalization.CultureInfo.InvariantCulture));
				return aiff;
		}
	}
}
