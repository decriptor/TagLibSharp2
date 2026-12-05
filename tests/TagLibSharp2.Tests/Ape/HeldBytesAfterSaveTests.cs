// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Dsf;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.WavPack;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// WavPack, Monkey's Audio and Musepack objects read whole keep the file's bytes and render from them. After a save over
/// the source they hold the bytes they wrote instead, whether read from a path or from data, so a second save writes
/// what a save from a fresh read of the saved file writes (#280). The file ends with 128 bytes that start like an ID3v1
/// tag and an APE tag: a save that clears the APE tag leaves the 128 bytes last, and the tag a later save adds goes
/// where a read of that file puts it.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class HeldBytesAfterSaveTests
{
	static readonly string[] Extensions = [".wv", ".ape", ".mpc"];
	static readonly string[] Entries = ["format-path", "data", "media"];

	public static IEnumerable<object[]> Rows () =>
		from extension in Extensions from entry in Entries select new object[] { extension, entry };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void SecondSave_AfterASaveOverTheSource_WritesWhatAFreshReadWrites (string extension, string entry)
	{
		var notId3v1 = new byte[128];
		"TAG!"u8.CopyTo (notId3v1);
		byte[] original = [.. Audio (extension), .. notId3v1, .. new ApeTag { Title = "x" }.Render ().Span];
		var name = "/a" + extension;
		var files = new MockFileSystem ();
		files.AddFile (name, original);
		var held = Open (extension, entry, files, name);
		held.Tag!.Clear ();
		Assert.IsTrue (Save (held, files, name).IsSuccess, "first save");
		var afterFirst = files.ReadAllBytes (name);
		held.Tag.Title = "New";
		Assert.IsTrue (Save (held, files, name).IsSuccess, "second save");

		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile (name, afterFirst);
		var fresh = Open (extension, entry, freshFiles, name);
		fresh.Tag!.Title = "New";
		Assert.IsTrue (Save (fresh, freshFiles, name).IsSuccess, "fresh save");

		CollectionAssert.AreEqual (freshFiles.ReadAllBytes (name), files.ReadAllBytes (name));
	}

	// A save elsewhere leaves the source as it was, so the object still describes it: a later save over the source writes
	// what a save from a fresh read of the source writes, not what a read of the copy would.
	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void ASaveOverTheSource_AfterASaveElsewhere_WritesWhatAFreshReadOfTheSourceWrites (string extension, string entry)
	{
		var notId3v1 = new byte[128];
		"TAG!"u8.CopyTo (notId3v1);
		byte[] original = [.. Audio (extension), .. notId3v1, .. new ApeTag { Title = "x" }.Render ().Span];
		var name = "/a" + extension;
		var files = new MockFileSystem ();
		files.AddFile (name, original);
		var held = Open (extension, entry, files, name);
		held.Tag!.Clear ();
		Assert.IsTrue (Save (held, files, "/b" + extension).IsSuccess, "save elsewhere");
		held.Tag.Title = "New";
		Assert.IsTrue (Save (held, files, name).IsSuccess, "save over the source");

		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile (name, original);
		var fresh = Open (extension, entry, freshFiles, name);
		fresh.Tag!.Clear ();
		fresh.Tag.Title = "New";
		Assert.IsTrue (Save (fresh, freshFiles, name).IsSuccess, "fresh save");

		CollectionAssert.AreEqual (freshFiles.ReadAllBytes (name), files.ReadAllBytes (name));
	}

	// A read that holds no copy of the file (a path read through MediaFile streams it) does not start to hold one when a
	// span save over its source writes the file.
	[TestMethod]
	[DataRow (".wv")]
	[DataRow (".ape")]
	[DataRow (".mpc")]
	public void AReadThatHoldsNoBytes_HoldsNoneAfterASpanSaveOverTheSource (string extension)
	{
		var audio = Audio (extension);
		byte[] original = [.. audio, .. new ApeTag { Title = "x" }.Render ().Span];
		var name = "/a" + extension;
		var files = new MockFileSystem ();
		files.AddFile (name, original);
		var held = Open (extension, "media", files, name);
		Assert.IsNull (Kit.Retention.Find (held, audio), "the path read holds the audio");
		held.Tag!.Title = "Changed";

		var result = held switch {
			WavPackFile f => f.SaveToFile (name, original, files),
			MonkeysAudioFile f => f.SaveToFile (name, original, files),
			_ => ((MusepackFile)held).SaveToFile (name, original, files),
		};

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (Kit.Retention.Find (held, audio), "the save left the object holding the file");
	}

	// A copy saved elsewhere with no edit writes the bytes the object holds: there is nothing to take from it, and nothing
	// to read back.
	[TestMethod]
	[DataRow (".wv")]
	[DataRow (".ape")]
	[DataRow (".mpc")]
	public void ACopyWithNoEdit_ReadsNothingBack (string extension)
	{
		byte[] original = [.. Audio (extension), .. new ApeTag { Title = "x" }.Render ().Span];
		var files = new Kit.CountingFileSystem ();
		files.AddFile ("/a" + extension, original);
		var file = extension switch {
			".wv" => (IMediaFile)WavPackFile.ReadFromFile ("/a" + extension, files).File!,
			".ape" => MonkeysAudioFile.ReadFromFile ("/a" + extension, files).File!,
			_ => MusepackFile.ReadFromFile ("/a" + extension, files).File!,
		};
		var read = files.BytesRead;

		var result = file switch {
			WavPackFile f => f.SaveToFile ("/b" + extension, files),
			MonkeysAudioFile f => f.SaveToFile ("/b" + extension, files),
			_ => ((MusepackFile)file).SaveToFile ("/b" + extension, files),
		};

		Assert.IsTrue (result.IsSuccess, result.Error);
		CollectionAssert.AreEqual (original, files.Peek ("/b" + extension), "the copy");
		Assert.AreEqual (read, files.BytesRead, "bytes read back");
	}

	// A DSF path read holds its bytes too, and renders from them with the offsets it read them at: a tag cleared and a
	// tag set again, or a long title and a short one, against a fresh read.
	[TestMethod]
	[DataRow ("clear-then-title")]
	[DataRow ("long-then-short")]
	public void Dsf_SecondSave_AfterASaveOverTheSource_WritesWhatAFreshReadWrites (string edit)
	{
		var original = TestBuilders.Dsf.CreateMinimal ();
		var name = "/a.dsf";
		var files = new MockFileSystem ();
		files.AddFile (name, original);
		var held = DsfFile.ReadFromFile (name, files).File!;
		held.Tag!.Title = edit == "clear-then-title" ? "Old" : new string ('x', 5000);
		var setupResult = held.SaveToFile (name, files);
		Assert.IsTrue (setupResult.IsSuccess, "setup save: " + setupResult.Error);
		held = DsfFile.ReadFromFile (name, files).File!;
		if (edit == "clear-then-title")
			held.Tag!.Clear ();
		else
			held.Tag!.Title = "Short";
		Assert.IsTrue (held.SaveToFile (name, files).IsSuccess, "first save");
		var afterFirst = files.ReadAllBytes (name);
		held.Tag.Title = "New";
		Assert.IsTrue (held.SaveToFile (name, files).IsSuccess, "second save");

		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile (name, afterFirst);
		var fresh = DsfFile.ReadFromFile (name, freshFiles).File!;
		fresh.Tag!.Title = "New";
		Assert.IsTrue (fresh.SaveToFile (name, freshFiles).IsSuccess, "fresh save");

		CollectionAssert.AreEqual (freshFiles.ReadAllBytes (name), files.ReadAllBytes (name));
	}

	static byte[] Audio (string extension) => extension switch {
		".wv" => TestBuilders.WavPack.CreateMinimal (),
		".ape" => TestBuilders.MonkeysAudio.CreateMinimal (),
		_ => TestBuilders.Musepack.CreateMinimal (),
	};

	static IMediaFile Open (string extension, string entry, MockFileSystem files, string name)
	{
		IMediaFile? file = (extension, entry) switch {
			(_, "media") => (IMediaFile?)MediaFile.Read (name, files).File,
			(".wv", "format-path") => WavPackFile.ReadFromFile (name, files).File,
			(".ape", "format-path") => MonkeysAudioFile.ReadFromFile (name, files).File,
			(".mpc", "format-path") => MusepackFile.ReadFromFile (name, files).File,
			(".wv", _) => WavPackFile.Read (files.ReadAllBytes (name)).File,
			(".ape", _) => MonkeysAudioFile.Read (files.ReadAllBytes (name)).File,
			_ => MusepackFile.Read (files.ReadAllBytes (name)).File,
		};
		Assert.IsNotNull (file, $"read of {name} ({entry})");
		return file;
	}

	static FileWriteResult Save (IMediaFile file, MockFileSystem files, string name) => file switch {
		WavPackFile f => f.SaveToFile (name, files),
		MonkeysAudioFile f => f.SaveToFile (name, files),
		MusepackFile f => f.SaveToFile (name, files),
		_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
	};
}
