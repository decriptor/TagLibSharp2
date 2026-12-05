// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// #200: an ASF Header Object whose count is short of the objects it holds (review 5's base.wma with a count of 1 saved
/// 19,384 of its 19,744 bytes). The walk stopped at the count, so the read did not see the objects after it, and a save
/// dropped them. The header's objects are now the ones that fill its declared size, whatever the count says: every
/// entry point reads them all, and every save carries each of them across byte for byte, parsed or not. A header whose
/// objects do not fill it whole, because its size cuts the last object short or leaves bytes that are no object, would
/// lose bytes or write them twice, so the save fails and writes nothing.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class AsfHeaderObjectsSaveTests
{
	static readonly string[] Counts = ["count-0", "count-1", "count-past"];

	static readonly string[] NotWhole = ["size-cuts", "size-junk"];

	static readonly string[] Reads = ["stream", "path", "data", "async-path", "format-path"];

	static readonly string[] Saves = ["sync-path", "async-path", "span-sync", "span-async", "sync-in-place", "async-in-place"];

	public static IEnumerable<object[]> ReadRows () =>
		from shape in Counts.Concat (NotWhole)
		from read in Reads
		select new object[] { shape, read };

	[TestMethod]
	[DynamicData (nameof (ReadRows))]
	public void HeaderObjects_ReadAsTheirSizeSays (string shape, string read)
	{
		var expected = Describe (SpanSaveKit.Open (".wma", read, Build ("valid"), new MockFileSystem ()));

		var file = SpanSaveKit.Open (".wma", read, Build (shape), new MockFileSystem ());

		Assert.AreEqual (expected, Describe (file), read);
	}

	// The header size ends before the Content Description: the objects after it are not the header's, on every entry
	// point, so none reads the title (a read of the bytes walked on past the header to the end of the file).
	public static IEnumerable<object[]> EndRows () => Reads.Select (read => new object[] { read });

	[TestMethod]
	[DynamicData (nameof (EndRows))]
	public void HeaderSizeBeforeTheTitle_NoReadTakesTheTitle (string read)
	{
		var file = SpanSaveKit.Open (".wma", read, Build ("size-before-title"), new MockFileSystem ());

		Assert.AreEqual (TimeSpan.FromSeconds (1), file.AudioProperties?.Duration, read);
		Assert.IsTrue (string.IsNullOrEmpty (file.Tag?.Title), read + ": " + file.Tag?.Title);
	}

	public static IEnumerable<object[]> CountRows () =>
		from shape in Counts
		from save in Saves
		select new object[] { shape, save };

	[TestMethod]
	[DynamicData (nameof (CountRows))]
	public async Task CountShortOrLong_SaveCarriesEveryObject (string shape, string save)
	{
		var bytes = Build (shape);
		var (files, file, target) = Open (bytes, save);
		file.Tag!.Title = "New";

		var result = await Save (file, save, bytes, files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.ReadAllBytes (target);
		// The File Properties Object comes across with its File Size the length written (#253).
		var fileProperties = (byte[])FileProperties.Clone ();
		BinaryPrimitives.WriteUInt64LittleEndian (fileProperties.AsSpan (24 + 16), (ulong)written.Length);
		foreach (var kept in new[] { fileProperties, StreamProperties, Unknown })
			Assert.IsGreaterThanOrEqualTo (0, written.AsSpan ().IndexOf (kept), $"{shape} {save}: a header object was not carried across");
		var back = (IMediaFile)MediaFile.ReadFromData (written, "/back.wma").File!;
		Assert.AreEqual ("New", back.Tag?.Title);
		Assert.AreEqual (TimeSpan.FromSeconds (1), back.AudioProperties?.Duration);
	}

	public static IEnumerable<object[]> NotWholeRows () =>
		from shape in NotWhole
		from save in Saves
		select new object[] { shape, save };

	[TestMethod]
	[DynamicData (nameof (NotWholeRows))]
	public async Task HeaderNotFilledWhole_SaveFailsAndWritesNothing (string shape, string save)
	{
		var bytes = Build (shape);
		var (files, file, target) = Open (bytes, save);
		file.Tag!.Title = "New";

		var result = await Save (file, save, bytes, files);

		Assert.IsFalse (result.IsSuccess, $"{shape} {save}: the save dropped or doubled header bytes and reported success");
		Assert.AreEqual ("Cannot save an ASF file whose header objects do not fill its header.", result.Error);
		CollectionAssert.AreEqual (bytes, files.ReadAllBytes ("/in.wma"), "the source changed");
		if (target != "/in.wma")
			Assert.IsFalse (files.FileExists (target), "a failed save wrote");
	}

	static (MockFileSystem Files, IMediaFile File, string Target) Open (byte[] bytes, string save)
	{
		var files = new MockFileSystem ();
		var read = save.StartsWith ("span", StringComparison.Ordinal) ? "data" : "path";
		var file = SpanSaveKit.Open (".wma", read, bytes, files);
		return (files, file, save.EndsWith ("path", StringComparison.Ordinal) ? "/out.wma" : "/in.wma");
	}

	static Task<FileWriteResult> Save (IMediaFile file, string save, byte[] bytes, MockFileSystem files) => save switch {
		"sync-path" => SpanSaveKit.SavePath (file, "/out.wma", sync: true, files),
		"async-path" => SpanSaveKit.SavePath (file, "/out.wma", sync: false, files),
		"span-sync" => SpanSaveKit.SaveSpan (file, "/in.wma", bytes, sync: true, files),
		"span-async" => SpanSaveKit.SaveSpan (file, "/in.wma", bytes, sync: false, files),
		"sync-in-place" => SpanSaveKit.SavePath (file, null, sync: true, files),
		_ => SpanSaveKit.SavePath (file, null, sync: false, files),
	};

	static string Describe (IMediaFile file) =>
		$"{file.AudioProperties?.Duration.Ticks}/{file.AudioProperties?.SampleRate}/{file.AudioProperties?.Channels}/{file.Tag?.Title}";

	static readonly byte[] FileProperties = AsfTestBuilder.CreateFilePropertiesObject (1000, 128000);

	static readonly byte[] StreamProperties = AsfTestBuilder.CreateAudioStreamPropertiesObject (44100, 2, 16);

	// An object no reader parses: its own GUID, then 40 bytes.
	static readonly byte[] Unknown = AsfTestBuilder.CreateObject (AsfGuid.Parse ([.. Enumerable.Range (0, 16).Select (i => (byte)(0xA0 + i))]).Value, SpanSaveKit.Sound (40));

	// A WMA header of File Properties, Stream Properties, a Content Description with the title "Title" and an unknown
	// object, then the Data Object. count-*: the header's count is 0, 1, or 9 past the four objects. size-cuts: the
	// header size ends 10 bytes into the unknown object. size-junk: 10 bytes that are no object end the header.
	// size-before-title: the header size ends after Stream Properties.
	static byte[] Build (string shape)
	{
		var description = AsfTestBuilder.CreateContentDescriptionObject ("Title", null);
		var header = AsfTestBuilder.CreateHeaderObject (FileProperties, StreamProperties, description, Unknown);
		if (shape == "size-junk") {
			header = [.. header, .. Enumerable.Repeat ((byte)0x55, 10)];
			BinaryPrimitives.WriteUInt64LittleEndian (header.AsSpan (16), (ulong)header.Length);
		}

		var count = shape switch {
			"count-0" => 0u,
			"count-1" => 1u,
			"count-past" => 13u,
			_ => 4u,
		};
		BinaryPrimitives.WriteUInt32LittleEndian (header.AsSpan (24), count);
		if (shape == "size-cuts")
			BinaryPrimitives.WriteUInt64LittleEndian (header.AsSpan (16), (ulong)(header.Length - Unknown.Length + 10));
		if (shape == "size-before-title")
			BinaryPrimitives.WriteUInt64LittleEndian (header.AsSpan (16), (ulong)(30 + FileProperties.Length + StreamProperties.Length));
		return [.. header, .. AsfTestBuilder.CreateDataObject (0)];
	}
}
