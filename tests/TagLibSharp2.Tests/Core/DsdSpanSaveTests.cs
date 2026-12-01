// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A path or stream read of a DSF or DFF file leaves the sound on disk, so a save from a span takes the sound from
/// that span. A span that is not the file the read saw fails with a result and writes nothing; it does not throw,
/// and it does not write a file without its sound (#178).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class DsdSpanSaveTests
{
	public static IEnumerable<object[]> WrongSpans ()
	{
		foreach (var shape in new[] { "dsf", "dsf-untagged", "dff" })
			foreach (var read in new[] { "stream", "path", "format-stream", "format-noseek" })
				foreach (var span in new[] { "empty", "one-short", "one-long", "half" })
					foreach (var overload in new[] { "sync", "async" })
						yield return [shape, read, span, overload];
	}

	[TestMethod]
	[DynamicData (nameof (WrongSpans))]
	public async Task SpanThatIsNotTheReadFile_FailsAndWritesNothing (string shape, string read, string span, string overload)
	{
		var extension = Extension (shape);
		var bytes = Build (shape);
		var files = new MockFileSystem ();
		var file = Open (extension, read, bytes, files);
		var wrong = Wrong (bytes, span);

		var saved = await Save (file, "/out" + extension, wrong, overload, files);

		Assert.IsFalse (saved.IsSuccess, "the save reported success");
		Assert.AreEqual (
			$"Cannot save this {Format (extension)} file: the original data is {wrong.Length} bytes, but the file it was read from was {bytes.Length} bytes.",
			saved.Error);
		Assert.IsFalse (files.FileExists ("/out" + extension), "the save wrote a file");
	}

	[TestMethod]
	[DataRow ("dsf", "stream", "sync")]
	[DataRow ("dsf", "stream", "async")]
	[DataRow ("dsf", "path", "sync")]
	[DataRow ("dsf", "path", "async")]
	[DataRow ("dsf-untagged", "stream", "sync")]
	[DataRow ("dsf-untagged", "path", "async")]
	[DataRow ("dff", "stream", "sync")]
	[DataRow ("dff", "stream", "async")]
	[DataRow ("dff", "path", "sync")]
	[DataRow ("dff", "path", "async")]
	[DataRow ("dsf", "format-noseek", "sync")]
	[DataRow ("dsf-untagged", "format-noseek", "async")]
	[DataRow ("dff", "format-noseek", "sync")]
	public async Task SpanThatIsTheReadFile_SavesTheRenderOfTheWholeFile (string shape, string read, string overload)
	{
		var extension = Extension (shape);
		var bytes = Build (shape);
		var files = new MockFileSystem ();
		var file = Open (extension, read, bytes, files);
		var held = Open (extension, "data", bytes, files);
		Retitle (file);
		Retitle (held);

		var saved = await Save (file, "/out" + extension, bytes, overload, files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		CollectionAssert.AreEqual (Render (held), files.ReadAllBytes ("/out" + extension));
	}

	// A file read from memory holds its bytes and saves them; the span is not used.
	[TestMethod]
	[DataRow ("dsf")]
	[DataRow ("dsf-untagged")]
	[DataRow ("dff")]
	public async Task HeldBytes_SaveWhateverTheSpan (string shape)
	{
		var extension = Extension (shape);
		var bytes = Build (shape);
		var files = new MockFileSystem ();
		var held = Open (extension, "data", bytes, files);

		var saved = await Save (held, "/out" + extension, [], "sync", files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		CollectionAssert.AreEqual (Render (held), files.ReadAllBytes ("/out" + extension));
	}

	static string Format (string extension) => extension == ".dsf" ? "DSF" : "DFF";

	static string Extension (string shape) => shape == "dff" ? ".dff" : ".dsf";

	static byte[] Build (string shape) => SpanSaveKit.Fixtures[shape switch {
		"dsf" => ".dsf",
		"dsf-untagged" => ".untagged.dsf",
		_ => ".dff",
	}].Build ();

	static byte[] Wrong (byte[] bytes, string span) => span switch {
		"empty" => [],
		"one-short" => bytes[..^1],
		"one-long" => [.. bytes, 0],
		_ => bytes[..(bytes.Length / 2)],
	};

	static object Open (string extension, string read, byte[] bytes, MockFileSystem files)
	{
		var name = "/in" + extension;
		files.AddFile (name, bytes);
		if (read == "format-stream")
			return FormatStreamRead (extension, new MemoryStream (bytes, writable: false), name, files);
		if (read == "format-noseek")
			return FormatStreamRead (extension, new NoSeek (bytes), name, files);
		var result = read switch {
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), name),
			"path" => MediaFile.Read (name, files),
			_ => MediaFile.ReadFromData (bytes, name),
		};
		Assert.IsTrue (result.IsSuccess, result.Error);
		return result.File!;
	}

	// The format's own stream reader, without MediaFile: the file records the length of the stream itself. A stream
	// that cannot seek is read whole, and with a source path the copy is dropped, so its length is the bytes read.
	static object FormatStreamRead (string extension, Stream stream, string name, MockFileSystem files)
	{
		using var owned = stream;
		if (extension == ".dsf") {
			var dsf = DsfFile.Read (stream, name, files);
			Assert.IsTrue (dsf.IsSuccess, dsf.Error);
			return dsf.File!;
		}

		var dff = DffFile.Read (stream, name, files);
		Assert.IsTrue (dff.IsSuccess, dff.Error);
		return dff.File!;
	}

	static void Retitle (object file)
	{
		if (file is DsfFile dsf)
			dsf.EnsureId3v2Tag ();
		((IMediaFile)file).Tag!.Title = "Edited";
	}

	static byte[] Render (object file) => file switch {
		DsfFile dsf => dsf.Render ().ToArray (),
		DffFile dff => dff.Render ().ToArray (),
		_ => throw new ArgumentException ("not a DSD file", nameof (file)),
	};

	static Task<FileWriteResult> Save (object file, string path, byte[] span, string overload, MockFileSystem files) =>
		SpanSaveKit.SaveSpan (file, path, span, overload == "sync", files);

	// A read-only stream that cannot seek.
	sealed class NoSeek (byte[] bytes) : Stream
	{
		readonly MemoryStream _inner = new (bytes, writable: false);

		public override bool CanRead => true;

		public override bool CanSeek => false;

		public override bool CanWrite => false;

		public override long Length => throw new NotSupportedException ();

		public override long Position { get => throw new NotSupportedException (); set => throw new NotSupportedException (); }

		public override void Flush ()
		{
		}

		public override int Read (byte[] buffer, int offset, int count) => _inner.Read (buffer, offset, count);

		public override long Seek (long offset, SeekOrigin origin) => throw new NotSupportedException ();

		public override void SetLength (long value) => throw new NotSupportedException ();

		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}
}
