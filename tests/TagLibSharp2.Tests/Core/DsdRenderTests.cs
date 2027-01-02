// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A path or stream read of a DSF or DFF file leaves the sound on disk. Render returns the whole file all the
/// same, reading the sound from the source as a path save does, or says why it cannot (#176).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class DsdRenderTests
{
	[TestMethod]
	[DataRow (".dsf")]
	[DataRow (".dff")]
	public void Render_AfterAPathRead_IsTheRenderOfTheWholeFile (string extension)
	{
		var bytes = Build (extension);
		var files = new MockFileSystem ();
		files.AddFile ("/a" + extension, bytes);
		var held = MediaFile.ReadFromData (bytes, "a" + extension);
		var read = MediaFile.Read ("/a" + extension, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.Tag!.Title = "Edited";
		held.Tag!.Title = "Edited";

		var rendered = Render (read.File!);

		CollectionAssert.AreEqual (Render (held.File!), rendered);
		var saved = Save (read.File!, "/b" + extension, files);
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		CollectionAssert.AreEqual (files.ReadAllBytes ("/b" + extension), rendered);
	}

	[TestMethod]
	[DataRow (".dsf")]
	[DataRow (".dff")]
	public void Render_AfterAStreamRead_SaysTheSoundWasNotLoaded (string extension)
	{
		using var stream = new MemoryStream (Build (extension));
		var read = MediaFile.Read (stream, "a" + extension);
		Assert.IsTrue (read.IsSuccess, read.Error);

		var thrown = Assert.ThrowsExactly<InvalidOperationException> (() => Render (read.File!));

		Assert.Contains ("source", thrown.Message);
		// Both messages of this class hold "source". This is the one for a stream read: it names the format, says
		// where the sound is and what to do.
		Assert.AreEqual (
			$"Cannot render this {(extension == ".dsf" ? "DSF" : "DFF")} file: its sound stayed in the stream it was read from, and a render needs a " +
			"source path to read it from. Read the file from a path, or with ReadFromData without SkipPictures.",
			thrown.Message);
	}

	[TestMethod]
	[DataRow (".dsf")]
	[DataRow (".dff")]
	public void Render_WhenTheSourceIsGone_SaysSo (string extension)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/a" + extension, Build (extension));
		var read = MediaFile.Read ("/a" + extension, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		files.Delete ("/a" + extension);

		var thrown = Assert.ThrowsExactly<InvalidOperationException> (() => Render (read.File!));

		Assert.Contains ("source", thrown.Message);
		// Both messages of this class hold "source". This is the one for a source that is gone: it names the format
		// and gives the reason the read of the source failed, with its path.
		Assert.AreEqual (
			$"Cannot render this {(extension == ".dsf" ? "DSF" : "DFF")} file: its sound is read from the source file, which could not be read " +
			$"(File not found: /a{extension}).",
			thrown.Message);
	}

	// A path render reads the sound from the source. A source cut short since the read no longer holds it: before
	// the metadata offset of a tagged file, or before the sound's start in an untagged one.
	[TestMethod]
	[DataRow (true, 2_000)]
	[DataRow (false, 50)]
	public void DsfRender_WhenTheSourceNoLongerHoldsTheSound_SaysSo (bool tagged, int cutTo)
	{
		var bytes = tagged ? TestBuilders.Dsf.CreateWithMetadata (title: "Title") : TestBuilders.Dsf.CreateMinimal ();
		var files = new MockFileSystem ();
		files.AddFile ("/a.dsf", bytes);
		var read = MediaFile.Read ("/a.dsf", files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		files.AddFile ("/a.dsf", bytes[..cutTo]);

		var thrown = Assert.ThrowsExactly<InvalidOperationException> (() => ((DsfFile)read.File!).Render ());

		Assert.AreEqual ("Cannot render this DSF file: the source no longer holds the sound it was read with.", thrown.Message);
	}

	// The mock file system hands back the bytes it holds, so a path render allocates only what the render adds to
	// the file: a DSF render is one buffer of the result, a DFF render its stream and the result. Measured at
	// 1 MiB and 4 MiB of sound, so the bound is per byte of the file.
	[TestMethod]
	[DataRow (".dsf", 1 << 20, 1.1)]
	[DataRow (".dsf", 4 << 20, 1.1)]
	[DataRow (".dff", 1 << 20, 2.1)]
	[DataRow (".dff", 4 << 20, 2.1)]
	public void Render_AfterAPathRead_DoesNotCopyTheSource (string extension, int audioBytes, double perByte)
	{
		var bytes = Build (extension, audioBytes);
		var files = new MockFileSystem ();
		files.AddFile ("/a" + extension, bytes);
		var read = MediaFile.Read ("/a" + extension, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Render (read.File!);

		var before = GC.GetAllocatedBytesForCurrentThread ();
		var rendered = RenderData (read.File!);
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		Assert.IsGreaterThan (audioBytes, rendered.Length, "the render holds the sound");
		Assert.IsLessThanOrEqualTo (
			(long)(perByte * bytes.Length), allocated, $"allocated {allocated} bytes to render a {bytes.Length} byte file");
	}

	// The render's stream is sized for its largest result: a DFF file of odd length (a writer that left out the sound
	// chunk's pad byte) with no ID3 chunk takes a pad byte before the new chunk and, for a tag of odd length, one after
	// it. A stream one byte short grows by doubling.
	[TestMethod]
	public void Render_OfAnOddDffWithAnOddTag_DoesNotGrowItsStream ()
	{
		var bytes = TestBuilders.Dff.CreateWithUnpaddedSound ((1 << 20) + 1);
		Assert.AreEqual (1, bytes.Length & 1);
		var files = new MockFileSystem ();
		files.AddFile ("/odd.dff", bytes);
		var read = MediaFile.Read ("/odd.dff", files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (DffFile)read.File!;
		var tag = file.EnsureId3v2Tag ();
		tag.Title = "T";
		while ((tag.Render ().Length & 1) == 0)
			tag.Title += "T";
		file.Render ();

		var before = GC.GetAllocatedBytesForCurrentThread ();
		var rendered = file.Render ();
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		Assert.IsGreaterThan (bytes.Length, rendered.Length);
		Assert.IsLessThanOrEqualTo ((long)(2.1 * bytes.Length), allocated, $"allocated {allocated} bytes to render a {bytes.Length} byte file");
	}

	static byte[] Build (string extension, int audioBytes = 4096) => extension == ".dsf"
		? TestBuilders.Dsf.CreateWithMetadata (title: "Title", artist: "Artist", audioBytes: audioBytes)
		: WithTag (TestBuilders.Dff.CreateMinimal (audioBytes: audioBytes));

	static byte[] WithTag (byte[] dff)
	{
		var file = DffFile.Read (dff).File!;
		file.EnsureId3v2Tag ().Title = "Title";
		return file.Render ().ToArray ();
	}

	static byte[] Render (object file) => RenderData (file).ToArray ();

	static BinaryData RenderData (object file) => file switch {
		DsfFile dsf => dsf.Render (),
		DffFile dff => dff.Render (),
		_ => throw new ArgumentException ("not a DSD file", nameof (file)),
	};

	static FileWriteResult Save (object file, string path, MockFileSystem files) => file switch {
		DsfFile dsf => dsf.SaveToFile (path, files),
		DffFile dff => dff.SaveToFile (path, files),
		_ => throw new ArgumentException ("not a DSD file", nameof (file)),
	};
}
