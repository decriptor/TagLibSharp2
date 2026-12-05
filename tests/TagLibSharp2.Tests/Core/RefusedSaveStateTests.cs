// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A save that fails leaves the object exactly as it was: the same <c>Tag</c> view, the same stored tags and the same
/// values (#281). Every tagless format × an edit that leaves a view's tag creation in each state × a read after which
/// some saves fail (a <see cref="MediaReadOptions.SkipPictures"/> read fails them all; a read with no source fails the
/// save over the source, and may fail a path save) × every save entry, each on a fresh object.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class RefusedSaveStateTests
{
	// Each edit leaves the view's tag creation in another state.
	static readonly Dictionary<string, Action<IMediaFile>> Edits = new () {
		// The view created the tag and it holds a value.
		["view write"] = file => file.Tag!.Title = "T",
		// The view created the tag, then the caller replaced it (#281: a refused save made the view the new tag).
		["view write, then a new stored tag"] = file => {
			file.Tag!.Title = "T";
			var stored = Created (file);
			var replacement = New (stored.PropertyType);
			replacement.Title = "New";
			stored.SetValue (file, replacement);
		},
		// The view created the tag, then the caller removed it.
		["view write, then the stored tag removed"] = file => {
			file.Tag!.Title = "T";
			Created (file).SetValue (file, null);
		},
		// The view created the tag and a later write through the view emptied it again.
		["view write, then a clear"] = file => {
			file.Tag!.Title = "T";
			file.Tag!.Clear ();
		},
		// The view created the tag, then the caller emptied it through the stored-tag property: a save drops it.
		["view write, then emptied through the stored tag"] = file => {
			file.Tag!.Title = "T";
			((Tag)Created (file, settable: false)!.GetValue (file)!).Title = null;
		},
	};

	static readonly string[] Reads = ["skip-path", "skip-stream", "stream", "data"];

	static readonly string[] Saves = ["inplace", "inplace-async", "path", "path-async", "span", "span-async", "span-wrong-length",
		"span-write-fault", "span-async-write-fault", "path-write-fault", "path-async-write-fault"];

	// An edit through a stored-tag property applies to the formats whose view stores the tag it creates in one the
	// caller can set; the others always hold their tag structure, or keep it out of reach.
	public static IEnumerable<object[]> Rows () =>
		from fixture in TaglessFixtures.All.Keys
		from edit in Edits.Keys
		where edit is "view write" or "view write, then a clear"
			|| HasCreatedProperty (fixture, settable: edit != "view write, then emptied through the stored tag")
		from read in Reads
		select new object[] { fixture, edit, read };

	static bool HasCreatedProperty (string fixture, bool settable)
	{
		var bytes = TaglessFixtures.All[fixture].Build ();
		using var file = MediaFile.ReadFromData (bytes, "/in" + TaglessFixtures.All[fixture].Extension).File as IDisposable;
		var media = (IMediaFile)file!;
		media.Tag!.Title = "T";
		return Created (media, settable) is not null;
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task FailedSave_LeavesTheObjectAsItWas (string fixture, string edit, string read)
	{
		var problems = new List<string> ();
		foreach (var save in Saves) {
			var files = new MockFileSystem ();
			var bytes = TaglessFixtures.All[fixture].Build ();
			using var file = Open (fixture, read, bytes, files) as IDisposable;
			var media = (IMediaFile)file!;
			Edits[edit] (media);

			var before = Facts.Of (media, withoutPictures: false);
			FileWriteResult? result;
			try {
				result = await Save (media, save, "/in" + TaglessFixtures.All[fixture].Extension, bytes, files);
			} catch (Exception ex) when (ex is not UnitTestAssertException) {
				problems.Add ($"{save}: threw {ex.GetType ().Name}: {ex.Message}");
				continue;
			}
			if (result is not { IsSuccess: false } failed)
				continue;
			var after = Facts.Of (media, withoutPictures: false);
			if (after != before)
				problems.Add ($"{save} failed ({failed.Error}) and changed the object, {Facts.FirstDifference (before, after)}");
		}

		if (problems.Count > 0)
			Assert.Fail (string.Join ("\n", problems));
	}

	/// <summary>
	/// A tag the caller stores in place of the one the view created is the file's tag at once, as it is when the caller
	/// stores it with no view write first: what <c>Tag</c> returns does not wait for a save to notice (#281).
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Replaceable))]
	public void ReplacedCreatedTag_IsTheTagAsIfStoredDirectly (string fixture)
	{
		var bytes = TaglessFixtures.All[fixture].Build ();
		var name = "/in" + TaglessFixtures.All[fixture].Extension;
		using var viewFirst = MediaFile.ReadFromData (bytes, name).File as IDisposable;
		using var direct = MediaFile.ReadFromData (bytes, name).File as IDisposable;
		var first = (IMediaFile)viewFirst!;
		Edits["view write, then a new stored tag"] (first);
		var stored = Created (first);
		var second = (IMediaFile)direct!;
		stored.SetValue (second, stored.GetValue (first));

		Assert.AreEqual (second.Tag!.GetType (), first.Tag!.GetType ());
		Assert.AreEqual (ReferenceEquals (second.Tag, stored.GetValue (second)), ReferenceEquals (first.Tag, stored.GetValue (first)));
	}

	public static IEnumerable<object[]> PathSourceRefusalFixtures () =>
		TaglessFixtures.All.Keys
			.Where (fixture => HasCreatedProperty (fixture, settable: false))
			.Select (fixture => new object[] { fixture });

	[TestMethod]
	[DynamicData (nameof (PathSourceRefusalFixtures))]
	public async Task PathSave_WhenSourceMissingOrChanged_LeavesEmptiedCreatedTagAsItWas (string fixture)
	{
		var ext = TaglessFixtures.All[fixture].Extension;
		var name = "/in" + ext;
		var bytes = TaglessFixtures.All[fixture].Build ();
		var problems = new List<string> ();

		foreach (var refusal in new[] { "missing", "changed" }) {
			foreach (var save in new[] { "inplace", "inplace-async", "path", "path-async" }) {
				var files = new MockFileSystem ();
				files.AddFile (name, bytes);
				var opened = MediaFile.Read (name, files);
				Assert.IsTrue (opened.IsSuccess, $"{fixture}: {opened.Error}");
				using var disposable = opened.File as IDisposable;
				var media = (IMediaFile)opened.File!;
				Edits["view write, then emptied through the stored tag"] (media);

				if (refusal == "missing")
					files.Delete (name);
				else
					files.AddFile (name, bytes.Length > 1 ? bytes[..^1] : []);

				var before = Facts.Of (media, withoutPictures: false);
				var result = await Save (media, save, name, bytes, files);
				if (result is not { IsSuccess: false } failed)
					continue;
				var after = Facts.Of (media, withoutPictures: false);
				if (after != before)
					problems.Add ($"{refusal}/{save} failed ({failed.Error}) and changed the object, {Facts.FirstDifference (before, after)}");
			}
		}

		if (problems.Count > 0)
			Assert.Fail (string.Join ("\n", problems));
	}

	[TestMethod]
	[DynamicData (nameof (PathSourceRefusalFixtures))]
	public async Task PreCancelledAsyncSave_LeavesEmptiedCreatedTagAsItWas (string fixture)
	{
		var ext = TaglessFixtures.All[fixture].Extension;
		var name = "/in" + ext;
		var bytes = TaglessFixtures.All[fixture].Build ();
		var problems = new List<string> ();
		using var cts = new CancellationTokenSource ();
		cts.Cancel ();

		foreach (var save in new[] { "path-async", "inplace-async", "span-async" }) {
			var files = new MockFileSystem ();
			files.AddFile (name, bytes);
			var opened = MediaFile.Read (name, files);
			Assert.IsTrue (opened.IsSuccess, $"{fixture}: {opened.Error}");
			using var disposable = opened.File as IDisposable;
			var media = (IMediaFile)opened.File!;
			Edits["view write, then emptied through the stored tag"] (media);
			var before = Facts.Of (media, withoutPictures: false);

			FileWriteResult? result = null;
			var cancelledByException = false;
			try {
				if (save == "path-async") {
					result = await SpanSaveKit.SavePath (media, "/out" + ext, sync: false, files, cts.Token);
				} else if (save == "inplace-async") {
					if (!SpanSaveKit.HasInPlaceSave (media, sync: false))
						continue;
					result = await SpanSaveKit.SavePath (media, null, sync: false, files, cts.Token);
				} else if (media is TagLibSharp2.Mp4.Mp4File mp4) {
					result = await mp4.SaveToFileAsync ("/out" + ext, bytes, files, cts.Token);
				} else if (SpanSaveKit.HasSpanSave (media)) {
					result = await SpanSaveKit.SaveSpan (media, "/out" + ext, bytes, sync: false, files, cts.Token);
				} else {
					continue;
				}
			} catch (OperationCanceledException) {
				cancelledByException = true;
			}

			if (!cancelledByException && result is not { IsSuccess: false }) {
				problems.Add ($"{save}: expected cancellation failure");
				continue;
			}

			var after = Facts.Of (media, withoutPictures: false);
			if (after != before)
				problems.Add ($"{save} cancelled ({result?.Error ?? "OperationCanceledException"}) and changed the object, {Facts.FirstDifference (before, after)}");
		}

		if (problems.Count > 0)
			Assert.Fail (string.Join ("\n", problems));
	}

	[TestMethod]
	public void MpegPs_SameLengthInvalidOriginalData_LeavesEmptiedCreatedTagAsItWas ()
	{
		var bytes = TaglessFixtures.All["mpg"].Build ();
		var bogus = new byte[bytes.Length];
		var files = new MockFileSystem ();
		files.AddFile ("/in.mpg", bytes);

		var opened = MediaFile.Read ("/in.mpg", files);
		Assert.IsTrue (opened.IsSuccess, opened.Error);
		var mpg = (TagLibSharp2.Mpeg.MpegPsFile)opened.File!;
		Edits["view write, then emptied through the stored tag"] (mpg);
		var before = Facts.Of (mpg, withoutPictures: false);

		Assert.IsTrue (mpg.Render (bogus).IsEmpty);
		Assert.AreEqual (before, Facts.Of (mpg, withoutPictures: false), "failed Render must not mutate emptied created tag");

		var save = mpg.SaveToFile ("/out.mpg", bogus, files);
		Assert.IsFalse (save.IsSuccess);
		Assert.AreEqual (before, Facts.Of (mpg, withoutPictures: false), "failed span SaveToFile must not mutate emptied created tag");
	}

	[TestMethod]
	public void Dff_RenderWithMissingSource_LeavesEmptiedCreatedTagAsItWas ()
	{
		var bytes = TaglessFixtures.All["dff"].Build ();
		var files = new MockFileSystem ();
		files.AddFile ("/in.dff", bytes);

		using var dff = TagLibSharp2.Dff.DffFile.ReadFromFile ("/in.dff", files).File!;
		Edits["view write, then emptied through the stored tag"] (dff);
		files.Delete ("/in.dff");
		var before = Facts.Of (dff, withoutPictures: false);

		try {
			dff.Render ();
			Assert.Fail ("Expected InvalidOperationException when DFF source is missing");
		} catch (InvalidOperationException) {
		}

		Assert.AreEqual (before, Facts.Of (dff, withoutPictures: false));
	}

	[TestMethod]
	public async Task Dff_OversizedId3v2Tag_BeatsCancellationAndLeavesNoTempFile ()
	{
		var bytes = TaglessFixtures.All["dff"].Build ();
		var files = new MockFileSystem ();
		files.AddFile ("/in.dff", bytes);

		using var dff = TagLibSharp2.Dff.DffFile.ReadFromFile ("/in.dff", files).File!;
		var tag = dff.EnsureId3v2Tag ();
		// 257 x 1 MiB frames exceed the 256 MiB ID3v2 syncsafe size limit (Id3v2TagTooLargeException.Limit).
		var oneMb = new byte[1024 * 1024];
		var frame = new TagLibSharp2.Id3.Id3v2.Frames.GeneralObjectFrame ("application/octet-stream", "f", "d", new BinaryData (oneMb));
		for (var i = 0; i < 257; i++)
			tag.AddGeneralObject (frame);

		using var cts = new CancellationTokenSource ();
		cts.Cancel ();
		var cancelledResult = await dff.SaveToFileAsync ("/out.dff", files, cts.Token);
		Assert.IsFalse (cancelledResult.IsSuccess);
		Assert.DoesNotContain ("cancelled", cancelledResult.Error!, StringComparison.OrdinalIgnoreCase);
		Assert.AreEqual (1, files.GetAllFiles ().Count, "failed render must not leave temp files on disk");

		var syncResult = dff.SaveToFile ("/out.dff", files);
		Assert.IsFalse (syncResult.IsSuccess);
		Assert.AreEqual (1, files.GetAllFiles ().Count, "sync failed render must not leave temp files on disk");
	}

	public static IEnumerable<object[]> Replaceable () =>
		TaglessFixtures.All.Keys.Where (fixture => HasCreatedProperty (fixture, settable: true)).Select (fixture => new object[] { fixture });

	// The stored-tag property that holds the tag the view's first write created.
	static System.Reflection.PropertyInfo Created (IMediaFile file) => Created (file, settable: true)!;

	// The stored-tag property that holds a tag after the view's first write; with settable, one the caller can set.
	static System.Reflection.PropertyInfo? Created (IMediaFile file, bool settable) =>
		TaglessFixtures.StoredTagProperties (file)
			.FirstOrDefault (p => (!settable || p.SetMethod is { IsPublic: true }) && p.GetValue (file) is Tag);

	// A new, empty tag of the stored type, through its constructor whose parameters are all optional.
	static Tag New (Type type)
	{
		var constructor = type.GetConstructors ().First (c => c.GetParameters ().All (p => p.IsOptional));
		return (Tag)constructor.Invoke ([.. constructor.GetParameters ().Select (p => p.DefaultValue)]);
	}

	static object Open (string fixture, string read, byte[] bytes, MockFileSystem files)
	{
		var name = "/in" + TaglessFixtures.All[fixture].Extension;
		files.AddFile (name, bytes);
		var skip = new MediaReadOptions { SkipPictures = true };
		var result = read switch {
			"skip-path" => MediaFile.Read (name, skip, files),
			"skip-stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), skip, name),
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), name),
			_ => MediaFile.ReadFromData (bytes, name),
		};
		Assert.IsTrue (result.IsSuccess, $"{fixture} {read}: {result.Error}");
		return result.File!;
	}

	static async Task<FileWriteResult?> Save (IMediaFile file, string save, string name, byte[] bytes, MockFileSystem files)
	{
		// Past every refusal: the file system fails the write itself.
		if (save.EndsWith ("-write-fault", StringComparison.Ordinal)) {
			var faulty = FaultFileSystem.Io (new IOException ("injected write fault"));
			var sync = !save.Contains ("-async", StringComparison.Ordinal);
			if (save.StartsWith ("path", StringComparison.Ordinal))
				return await SpanSaveKit.SavePath (file, "/out" + Path.GetExtension (name), sync, faulty);
			if (!SpanSaveKit.HasSpanSave (file))
				return null;
			return await SpanSaveKit.SaveSpan (file, "/out" + Path.GetExtension (name), bytes, sync, faulty);
		}
		switch (save) {
			case "inplace":
			case "inplace-async":
				if (!SpanSaveKit.HasInPlaceSave (file, save == "inplace"))
					return null;
				return await SpanSaveKit.SavePath (file, null, save == "inplace", files);
			case "path":
			case "path-async":
				return await SpanSaveKit.SavePath (file, name, save == "path", files);
			default:
				if (!SpanSaveKit.HasSpanSave (file))
					return null;
				var span = save == "span-wrong-length" ? bytes[..^1] : bytes;
				return await SpanSaveKit.SaveSpan (file, name, span, save != "span-async", files);
		}
	}
}
