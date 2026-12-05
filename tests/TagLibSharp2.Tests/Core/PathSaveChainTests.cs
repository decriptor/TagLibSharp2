// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Mpeg;
using TagLibSharp2.Xiph;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A file read from a path is saved, edited and saved again (#179). Each save after the first reads the file the save
/// before it left on disk, so it must write what a fresh read of that file, given the same edit, writes. On 01b8d6cc
/// an MP3, FLAC, AAC or untagged DSF file applied the offsets of the first read to the file the first save wrote and
/// wrote a damaged file, and MPEG-PS refused the second save.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class PathSaveChainTests
{
	// Each title has a length of its own, so each save moves what follows the tag. The first outgrows the padding
	// a format keeps for its tags.
	static readonly string[] Titles = [
		"A first title that is longer than the one it was read with " + new string ('x', 4000),
		"Second",
		"A third title, longer than the second " + new string ('y', 700),
	];

	// How the first save is made. Every later save is over the source, by SourcePath.
	// in-place: over the source by SourcePath. alias: over the source by another spelling of its path (MockFileSystem
	// compares paths without case). elsewhere: to another file. span: a span save over the source from the bytes read.
	static readonly string[] FirstSaves = ["in-place", "alias", "elsewhere", "span"];

	// Tag layouts beyond SpanSaveKit's one file per format: each part a save moves or keeps (an ID3v1 tag, an APEv2
	// tag with and without a header, a Lyrics3 block, a tag appended after an MPEG stream, an update tag, the ID3 tag
	// a save gives an untagged DSD file) has to be where the next save looks for it.
	static readonly Dictionary<string, Func<byte[]>> Shapes = new () {
		[".v1only.mp3"] = () => [.. AacTestBuilder.Mp3Frames (100), .. TestBuilders.Id3v1.CreateTag (title: "Title")],
		[".bare.mp3"] = () => AacTestBuilder.Mp3Frames (100),
		[".tails.aac"] = () => [
			.. AacTestBuilder.Id3v2Bytes ("Title"), .. AacTestBuilder.Adts (8),
			.. new ApeTag { Title = "Ape" }.RenderWithOptions (includeHeader: false).Span,
			.. TestBuilders.Lyrics3.CreateV2WithLyrics ("la la la"), .. TestBuilders.Id3v1.CreateTag ("Back")],
		// A tag in front far longer than the ones the chain writes, so a tail found from the read's audio start
		// would start past the trailing tags of a later save.
		[".big.tails.aac"] = () => [
			.. AacTestBuilder.Id3v2Bytes ("Big " + new string ('b', 9000)), .. AacTestBuilder.Adts (8),
			.. new ApeTag { Title = "Ape" }.RenderWithOptions (includeHeader: false).Span,
			.. TestBuilders.Lyrics3.CreateV2WithLyrics ("la la la"), .. TestBuilders.Id3v1.CreateTag ("Back")],
		[".ape.aac"] = () => [.. AacTestBuilder.Adts (8), .. AacTestBuilder.ApeBytes ("Ape"), .. TestBuilders.Id3v1.CreateTag ("Back")],
		[".appended.mpg"] = () => [
			.. MpegPsTestBuilder.ProgramStream (), .. MpegPsAppendedTagTests.Appended ("Appended"),
			.. TestBuilders.Ape.CreateTag (title: "Ape"), .. TestBuilders.Id3v1.CreateTag ("Footer")],
		[".untagged.dff"] = () => TestBuilders.Dff.CreateMinimal (),
		[".update.mpg"] = () => [
			.. new Id3v2Tag (Id3v2Version.V24) { Title = "Front", Album = "Front Album" }.Render ().Span,
			.. MpegPsTestBuilder.ProgramStream (), .. MpegPsAppendedTagTests.UpdateTag ("Back")],
	};

	static byte[] Build (string fixture) => Shapes.TryGetValue (fixture, out var build) ? build () : Fixtures[fixture].Build ();

	public static IEnumerable<object[]> Rows ()
	{
		foreach (var fixture in Fixtures.Keys.Concat (Shapes.Keys))
			foreach (var read in new[] { "path", "async-path", "format-path" })
				foreach (var first in FirstSaves)
					foreach (var overload in new[] { "sync", "async" })
						yield return [fixture, read, first, overload];
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task LaterSaves_WriteWhatAFreshReadOfTheFileOnDiskWrites (string fixture, string read, string first, string overload)
	{
		var original = Build (fixture);
		var files = new MockFileSystem ();
		var source = "/in" + Extension (fixture);
		var file = Open (fixture, read, original, files);
		var sync = overload == "sync";

		Retitle (file, Titles[0]);
		var saved = first switch {
			"alias" => await SavePath (file, source.ToUpperInvariant (), sync, files),
			"elsewhere" => await SavePath (file, "/else" + Extension (fixture), sync, files),
			"span" => await SaveSpan (file, source, original, sync, files),
			_ => await SavePath (file, null, sync, files),
		};
		Assert.IsTrue (saved.IsSuccess, "first save: " + saved.Error);

		for (var i = 1; i < Titles.Length; i++) {
			var before = files.ReadAllBytes (source);
			Retitle (file, Titles[i]);

			var again = await SavePath (file, null, sync, files);

			Assert.IsTrue (again.IsSuccess, $"save {i + 1}: {again.Error}");
			CollectionAssert.AreEqual (FreshPathSave (fixture, before, Titles[i], files), files.ReadAllBytes (source), $"save {i + 1}");
		}
	}

	// The whole tags a file holds, by property: each is dropped and then given back as a new tag, one save per step,
	// so each save adds or removes a tag where the save before it left one (or none).
	static readonly string[] WholeTags = ["Id3v2Tag", "Id3v1Tag", "ApeTag", "VorbisComment"];

	public static IEnumerable<object[]> TagRows ()
	{
		foreach (var fixture in Fixtures.Keys.Concat (Shapes.Keys))
			foreach (var first in FirstSaves)
				foreach (var overload in new[] { "sync", "async" })
					yield return [fixture, first, overload];
	}

	[TestMethod]
	[DynamicData (nameof (TagRows))]
	public async Task WholeTagSteps_WriteWhatAFreshReadOfTheFileOnDiskWrites (string fixture, string first, string overload)
	{
		var original = Build (fixture);
		var files = new MockFileSystem ();
		var source = "/in" + Extension (fixture);
		var file = Open (fixture, "path", original, files);
		var sync = overload == "sync";
		var steps = TagSteps (file);
		if (steps.Count == 0)
			return;

		steps[0] (file);
		var saved = first switch {
			"alias" => await SavePath (file, source.ToUpperInvariant (), sync, files),
			"elsewhere" => await SavePath (file, "/else" + Extension (fixture), sync, files),
			"span" => await SaveSpan (file, source, original, sync, files),
			_ => await SavePath (file, null, sync, files),
		};
		Assert.IsTrue (saved.IsSuccess, "first save: " + saved.Error);

		for (var i = 1; i < steps.Count; i++) {
			var before = files.ReadAllBytes (source);
			steps[i] (file);

			var again = await SavePath (file, null, sync, files);

			Assert.IsTrue (again.IsSuccess, $"step {i + 1}: {again.Error}");
			CollectionAssert.AreEqual (FreshPathSave (fixture, before, steps[i], files), files.ReadAllBytes (source), $"step {i + 1}");
		}
	}

	// Drop, then add, each whole tag the file's type can set.
	static List<Action<object>> TagSteps (object file)
	{
		var steps = new List<Action<object>> ();
		foreach (var name in WholeTags) {
			var property = file.GetType ().GetProperty (name);
			if (property?.SetMethod is not { IsPublic: true })
				continue;
			var title = "New " + name;
			steps.Add (target => target.GetType ().GetProperty (name)!.SetValue (target, null));
			steps.Add (target => {
				Tag tag = name switch {
					"Id3v2Tag" => new Id3v2Tag (),
					"Id3v1Tag" => new Id3v1Tag (),
					"ApeTag" => new ApeTag (),
					_ => new VorbisComment ("New"),
				};
				tag.Title = title;
				target.GetType ().GetProperty (name)!.SetValue (target, tag);
			});
		}

		return steps;
	}

	// The bytes a fresh path read of `bytes`, given `title` and saved over its source, writes.
	static byte[] FreshPathSave (string fixture, byte[] bytes, string title, MockFileSystem files) =>
		FreshPathSave (fixture, bytes, file => Retitle ((IMediaFile)file, title), files);

	// The bytes a fresh path read of `bytes`, given `edit` and saved over its source, writes.
	static byte[] FreshPathSave (string fixture, byte[] bytes, Action<object> edit, MockFileSystem files)
	{
		var path = "/oracle" + Extension (fixture);
		files.AddFile (path, bytes);
		var read = MediaFile.Read (path, files);
		Assert.IsTrue (read.IsSuccess, "oracle read: " + read.Error);
		var fresh = read.File!;
		edit (fresh);
		var saved = SavePath (fresh, null, sync: true, files).GetAwaiter ().GetResult ();
		Assert.IsTrue (saved.IsSuccess, "oracle save: " + saved.Error);
		return files.ReadAllBytes (path);
	}
}
