// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// An <see cref="AsfFile"/> exposes the File Properties Object it read (#250), so a caller can see why a broadcast file
/// reads a duration of 0 (<see cref="AsfFileProperties.IsBroadcast"/>) without parsing the file again. It is null when
/// the header has none, the same on every read entry point, and still the file's after a save over the source.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfFilePropertiesExposedTests
{
	// The Flags field of the File Properties Object CreateMinimalWma writes: the 30-byte Header Object, the object's
	// 24-byte header, then File ID (16), File Size, Creation Date, Data Packets Count, Play Duration, Send Duration and
	// Preroll (8 each) (ASF Specification 01.20.03, File Properties Object).
	const int FlagsOffset = 30 + 24 + 16 + (6 * 8);

	static readonly string[] Entries = ["span", "stream", "path", "async-path", "data", "skip-stream", "skip-path", "skip-data"];

	static readonly bool[] Broadcasts = [false, true];

	public static IEnumerable<object[]> Cases =>
		from broadcast in Broadcasts
		from entry in Entries
		select new object[] { broadcast, entry };

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void Read_ExposesTheFilePropertiesObject (bool broadcast, string entry)
	{
		var bytes = AsfTestBuilder.CreateMinimalWma (title: "T", durationMs: 2500, bitrate: 96000);
		BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (FlagsOffset), broadcast ? 0x03u : 0x02u);

		var file = ReadOn (entry, bytes);

		var cell = $"broadcast {broadcast}, {entry}";
		Assert.IsNotNull (file.FileProperties, cell);
		Assert.AreEqual (broadcast, file.FileProperties.IsBroadcast, cell);
		Assert.IsTrue (file.FileProperties.IsSeekable, cell);
		Assert.AreEqual (25_000_000UL, file.FileProperties.PlayDurationNs, cell);
		Assert.AreEqual (96000u, file.FileProperties.MaxBitrate, cell);
		Assert.AreEqual (file.FileProperties.Duration, file.Properties.Duration, $"{cell}: the duration comes from this object");
		Assert.AreEqual (broadcast ? TimeSpan.Zero : TimeSpan.FromMilliseconds (2500), file.Properties.Duration, cell);
	}

	/// <summary>A header without a File Properties Object reads, with no file properties.</summary>
	[TestMethod]
	public void Read_HeaderWithoutFileProperties_IsNull ()
	{
		var header = AsfTestBuilder.CreateHeaderObject (AsfTestBuilder.CreateAudioStreamPropertiesObject (44100, 2, 16));
		byte[] bytes = [.. header, .. AsfTestBuilder.CreateDataObject (0)];

		foreach (var entry in Entries) {
			var file = ReadOn (entry, bytes);
			Assert.IsNull (file.FileProperties, entry);
		}
	}

	/// <summary>
	/// After a save over the source that grows the header, the object's file properties are a fresh read's of the
	/// saved file, on the sync and async path saves.
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void SaveOverSource_KeepsTheFilePropertiesOfTheSavedFile (bool async)
	{
		var bytes = AsfTestBuilder.CreateMinimalWma (title: "T", durationMs: 2500);
		BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (FlagsOffset), 0x03u);
		var files = new MockFileSystem ();
		files.AddFile ("/f.wma", bytes);
		var file = AsfFile.ReadFromFile ("/f.wma", files).File!;

		file.Tag.Title = new string ('L', 4000);
		var saved = async ? file.SaveToFileAsync (files).GetAwaiter ().GetResult () : file.SaveToFile (files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var fresh = AsfFile.Read (files.ReadAllBytes ("/f.wma")).File!;
		Assert.IsNotNull (file.FileProperties);
		Assert.IsNotNull (fresh.FileProperties);
		Assert.IsTrue (file.FileProperties.IsBroadcast);
		Assert.AreEqual (Describe (fresh.FileProperties), Describe (file.FileProperties));
	}

	static string Describe (AsfFileProperties p) =>
		$"{p.FileId}/{p.FileSize}/{p.CreationDateFiletime}/{p.DataPacketsCount}/{p.PlayDurationNs}/{p.SendDurationNs}/"
		+ $"{p.PrerollMs}/{p.Flags}/{p.MinPacketSize}/{p.MaxPacketSize}/{p.MaxBitrate}";

	static AsfFile ReadOn (string entry, byte[] bytes)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f.wma", bytes);
		var skip = new MediaReadOptions { SkipPictures = true };
		var read = entry switch {
			"span" => AsfFile.Read (bytes).File,
			"stream" => (AsfFile?)MediaFile.Read (new MemoryStream (bytes, writable: false), "f.wma").File,
			"path" => AsfFile.ReadFromFile ("/f.wma", files).File,
			"async-path" => AsfFile.ReadFromFileAsync ("/f.wma", files).GetAwaiter ().GetResult ().File,
			"data" => (AsfFile?)MediaFile.ReadFromData (bytes, "f.wma").File,
			"skip-stream" => (AsfFile?)MediaFile.Read (new MemoryStream (bytes, writable: false), skip, "f.wma").File,
			"skip-path" => (AsfFile?)MediaFile.Read ("/f.wma", skip, files).File,
			_ => (AsfFile?)MediaFile.ReadFromData (bytes, skip, "f.wma").File,
		};
		Assert.IsNotNull (read, entry);
		return read;
	}
}
