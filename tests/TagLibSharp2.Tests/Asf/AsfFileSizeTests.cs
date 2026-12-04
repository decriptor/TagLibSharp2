// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// A save that changes an ASF file's length keeps the File Properties Object's File Size, "the size, in bytes, of the
/// entire file" (ASF Specification 01.20.03, File Properties Object), true (#253): on every save entry point, growing
/// or shrinking the header; a save with no edit stays byte for byte; and the object's
/// <see cref="AsfFile.FileProperties"/> after a save over its source is what a fresh read of the file shows.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfFileSizeTests
{
	// The 30-byte Header Object, the File Properties Object's 24-byte header, then its File ID (16).
	const int FileSizeOffset = 30 + 24 + 16;
	const int FlagsOffset = FileSizeOffset + (6 * 8);

	static readonly string[] Edits = ["grow", "shrink", "none"];
	static readonly string[] Entries = ["span", "async-span", "path", "async-path", "source", "async-source", "stream-path", "stream-async-path"];

	public static IEnumerable<object[]> Cases =>
		from edit in Edits
		from entry in Entries
		select new object[] { edit, entry };

	/// <summary>A WMA whose File Size is its length, as Windows Media writers leave it.</summary>
	static byte[] Wma ()
	{
		var bytes = AsfTestBuilder.CreateMinimalWma (title: "A title of some length", artist: "Artist");
		BinaryPrimitives.WriteUInt64LittleEndian (bytes.AsSpan (FileSizeOffset), (ulong)bytes.Length);
		return bytes;
	}

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void Save_FileSizeIsTheLengthWritten (string edit, string entry)
	{
		var original = Wma ();
		var files = new MockFileSystem ();
		files.AddFile ("/f.wma", original);
		var file = Read (entry, original, files);
		Apply (edit, file);

		Save (entry, file, original, files);

		var saved = files.ReadAllBytes ("/f.wma");
		var cell = $"{edit}, {entry}";
		Assert.AreEqual ((ulong)saved.Length, BinaryPrimitives.ReadUInt64LittleEndian (saved.AsSpan (FileSizeOffset)), cell);
		if (edit == "none")
			CollectionAssert.AreEqual (original, saved, $"{cell}: a save with no edit is byte for byte");
		else
			Assert.AreNotEqual (original.Length, saved.Length, $"{cell}: the edit changes the length");
		// An object read from bytes has no source to save over: it still describes the bytes read (contract suite round 3).
		var described = entry is "span" or "async-span" ? original : saved;
		Assert.AreEqual (AsfFile.Read (described).File!.FileProperties!.FileSize, file.FileProperties!.FileSize, $"{cell}: the object describes the file it saved over, or the bytes it read");
	}

	/// <summary>A second save after a save over the source keeps the File Size true too, as a fresh read's save does.</summary>
	[TestMethod]
	[DataRow ("path")]
	[DataRow ("source")]
	public void SaveAfterSave_IsTheFreshReadsSave (string entry)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f.wma", Wma ());
		var file = Read (entry, files.ReadAllBytes ("/f.wma"), files);
		Apply ("grow", file);
		Save (entry, file, files.ReadAllBytes ("/f.wma"), files);
		var fresh = new MockFileSystem ();
		fresh.AddFile ("/f.wma", files.ReadAllBytes ("/f.wma"));

		Apply ("shrink", file);
		Save (entry, file, files.ReadAllBytes ("/f.wma"), files);
		var reread = Read (entry, fresh.ReadAllBytes ("/f.wma"), fresh);
		Apply ("shrink", reread);
		Save (entry, reread, fresh.ReadAllBytes ("/f.wma"), fresh);

		CollectionAssert.AreEqual (fresh.ReadAllBytes ("/f.wma"), files.ReadAllBytes ("/f.wma"), entry);
	}

	/// <summary>
	/// A File Size that was not the file's length before (0, larger than the file as a file cut short holds, or smaller,
	/// as another tagger that grew the header left it) is the written length after a save that changes the length, and
	/// stays as it was after a save that does not. A broadcast file's, which the specification calls invalid, stays.
	/// </summary>
	[TestMethod]
	[DataRow ("broadcast", true)]
	[DataRow ("zero", true)]
	[DataRow ("cut short", true)]
	[DataRow ("stale", true)]
	[DataRow ("zero", false)]
	[DataRow ("stale", false)]
	public void Save_FileSizeThatWasNotTheLength (string kind, bool grow)
	{
		var original = Wma ();
		var declared = kind switch {
			"zero" => 0UL,
			"cut short" => (ulong)original.Length + 5000,
			"stale" => (ulong)original.Length - 100,
			_ => (ulong)original.Length,
		};
		BinaryPrimitives.WriteUInt64LittleEndian (original.AsSpan (FileSizeOffset), declared);
		if (kind == "broadcast")
			BinaryPrimitives.WriteUInt32LittleEndian (original.AsSpan (FlagsOffset), 0x03);
		var file = AsfFile.Read (original).File!;
		if (grow)
			Apply ("grow", file);

		var saved = file.Render (original);

		var expected = kind == "broadcast" || !grow ? declared : (ulong)saved.Length;
		Assert.AreEqual (expected, BinaryPrimitives.ReadUInt64LittleEndian (saved.AsSpan (FileSizeOffset)), $"{kind}, grow {grow}");
		if (!grow)
			CollectionAssert.AreEqual (original, saved, $"{kind}: a save with no edit is byte for byte");
	}

	/// <summary>
	/// An object read from bytes whose File Size is stale: a save that grows the title, then one that sets another. An
	/// object read from bytes has no source to save over, so both saves go elsewhere and it still describes the bytes
	/// read: the second save writes what a fresh read of them, given both edits, writes, whichever bytes it copies the
	/// payload from (review 1 N4; contract suite round 3 R3 for the oracle), and its File Properties stay the ones read.
	/// </summary>
	[TestMethod]
	[DataRow ("path")]
	[DataRow ("span")]
	[DataRow ("span-saved")]
	public void GrowThenRevert_FromBytesWithAStaleFileSize_IsTheFreshReadsSave (string entry)
	{
		var original = Wma ();
		BinaryPrimitives.WriteUInt64LittleEndian (original.AsSpan (FileSizeOffset), 1234);
		var files = new MockFileSystem ();
		var file = AsfFile.Read (original).File!;
		file.Tag.Title = new string ('L', 3000);
		Assert.IsTrue (Save (entry, file, original, files).IsSuccess);
		var firstWritten = files.ReadAllBytes ("/f.wma");

		file.Tag.Title = "A title of some length";
		Assert.IsTrue (Save (entry, file, entry == "span-saved" ? firstWritten : original, files).IsSuccess);
		var reread = AsfFile.Read (original).File!;
		reread.Tag.Title = new string ('L', 3000);
		reread.Tag.Title = "A title of some length";
		var fresh = new MockFileSystem ();
		Assert.IsTrue (reread.SaveToFile ("/f.wma", original, fresh).IsSuccess);

		CollectionAssert.AreEqual (fresh.ReadAllBytes ("/f.wma"), files.ReadAllBytes ("/f.wma"), entry);
		Assert.AreEqual (1234UL, file.FileProperties!.FileSize, entry);

		static FileWriteResult Save (string entry, AsfFile file, byte[] payload, MockFileSystem files) =>
			entry == "path" ? file.SaveToFile ("/f.wma", files) : file.SaveToFile ("/f.wma", payload, files);
	}

	/// <summary>
	/// A header with two File Properties Objects (the specification allows one): a save that changes the length writes it
	/// into the last, the one the read takes, and leaves the other as stored, so a save with no edit is byte for byte
	/// (review 1 N4, review 2). The object, read from bytes, saved elsewhere, so its File Properties stay the last one as
	/// read, as a fresh read of those bytes shows (contract suite round 3).
	/// </summary>
	[TestMethod]
	public void TwoFilePropertiesObjects_TheLastHoldsTheLengthWritten ()
	{
		var first = AsfTestBuilder.CreateFilePropertiesObject (1000, 128000);
		var second = AsfTestBuilder.CreateFilePropertiesObject (1000, 128000);
		BinaryPrimitives.WriteUInt64LittleEndian (first.AsSpan (24 + 16), 111);
		BinaryPrimitives.WriteUInt64LittleEndian (second.AsSpan (24 + 16), 222);
		byte[] original = [
			.. AsfTestBuilder.CreateHeaderObject (first, AsfTestBuilder.CreateAudioStreamPropertiesObject (44100, 2, 16), second),
			.. AsfTestBuilder.CreateDataObject (0)];
		var file = AsfFile.Read (original).File!;
		Assert.AreEqual (222UL, file.FileProperties!.FileSize, "the read takes the last");
		var files = new MockFileSystem ();
		Assert.IsTrue (file.SaveToFile ("/same.wma", original, files).IsSuccess);
		CollectionAssert.AreEqual (original, files.ReadAllBytes ("/same.wma"), "a save with no edit is byte for byte");
		file.Tag.Title = new string ('L', 300);

		Assert.IsTrue (file.SaveToFile ("/f.wma", original, files).IsSuccess);

		var saved = files.ReadAllBytes ("/f.wma");
		var at = saved.AsSpan ().IndexOf (AsfGuids.FilePropertiesObject.Render ().Span);
		var next = saved.AsSpan (at + 24).IndexOf (AsfGuids.FilePropertiesObject.Render ().Span) + at + 24;
		Assert.AreEqual (111UL, BinaryPrimitives.ReadUInt64LittleEndian (saved.AsSpan (at + 24 + 16)), "first, as stored");
		Assert.AreEqual ((ulong)saved.Length, BinaryPrimitives.ReadUInt64LittleEndian (saved.AsSpan (next + 24 + 16)), "last");
		Assert.AreEqual ((ulong)saved.Length, AsfFile.Read (saved).File!.FileProperties!.FileSize, "a fresh read");
		Assert.AreEqual (222UL, file.FileProperties.FileSize, "a save elsewhere leaves the object describing the bytes read");
	}

	/// <summary>
	/// A File Properties Object too short to hold its fields, beside a whole one, is not written into: the save writes
	/// the File Size into the whole one and leaves the short one and the bytes of the object after it as they were
	/// (review 1 N5).
	/// </summary>
	[TestMethod]
	public void ShortFilePropertiesObject_IsNotWrittenInto ()
	{
		var shortObject = new byte[24 + 20];
		AsfGuids.FilePropertiesObject.Render ().Span.CopyTo (shortObject);
		BinaryPrimitives.WriteUInt64LittleEndian (shortObject.AsSpan (16), (ulong)shortObject.Length);
		var stream = AsfTestBuilder.CreateAudioStreamPropertiesObject (44100, 2, 16);
		byte[] original = [
			.. AsfTestBuilder.CreateHeaderObject (AsfTestBuilder.CreateFilePropertiesObject (1000, 128000), shortObject, stream),
			.. AsfTestBuilder.CreateDataObject (0)];
		var file = AsfFile.Read (original).File!;
		Assert.IsNotNull (file.FileProperties);
		file.Tag.Title = new string ('L', 300);

		var saved = file.Render (original);

		Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf ([.. shortObject, .. stream]), "the short object and the one after it are kept");
	}

	/// <summary>A save that fails changes neither the object's File Properties nor the length it describes (review 1 N5).</summary>
	[TestMethod]
	public void FailedSave_LeavesTheFileProperties ()
	{
		var original = Wma ();
		var files = new MockFileSystem ();
		files.AddFile ("/f.wma", original);
		var file = AsfFile.ReadFromFile ("/f.wma", files).File!;
		file.Tag.Title = new string ('L', 3000);

		var failed = file.SaveToFile ("/f.wma", original, FaultFileSystem.Io (new IOException ("disk full")));

		Assert.IsFalse (failed.IsSuccess);
		Assert.AreEqual ((ulong)original.Length, file.FileProperties!.FileSize);
		Assert.IsTrue (file.SaveToFile (files).IsSuccess);
		Assert.AreEqual ((ulong)files.ReadAllBytes ("/f.wma").Length, file.FileProperties.FileSize);
	}

	static void Apply (string edit, AsfFile file)
	{
		if (edit == "grow")
			file.Tag.Title = new string ('L', 3000);
		else if (edit == "shrink")
			file.Tag.Title = "T";
	}

	static AsfFile Read (string entry, byte[] bytes, MockFileSystem files) => entry switch {
		"span" or "async-span" => AsfFile.Read (bytes).File!,
		"stream-path" or "stream-async-path" or "source" or "async-source" => (AsfFile)MediaFile.Read ("/f.wma", files).File!,
		_ => AsfFile.ReadFromFile ("/f.wma", files).File!,
	};

	static void Save (string entry, AsfFile file, byte[] original, MockFileSystem files)
	{
		var result = entry switch {
			"span" => file.SaveToFile ("/f.wma", original, files),
			"async-span" => file.SaveToFileAsync ("/f.wma", original, files).GetAwaiter ().GetResult (),
			"path" or "stream-path" => file.SaveToFile ("/f.wma", files),
			"async-path" or "stream-async-path" => file.SaveToFileAsync ("/f.wma", files).GetAwaiter ().GetResult (),
			"source" => file.SaveToFile (files),
			_ => file.SaveToFileAsync (files).GetAwaiter ().GetResult (),
		};
		Assert.IsTrue (result.IsSuccess, $"{entry}: {result.Error}");
	}
}
