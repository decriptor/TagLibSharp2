// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A format's own <c>ReadFromFile</c> and <c>ReadFromFileAsync</c> give an object that saves as one from
/// <see cref="MediaFile.Read(string, IFileSystem?)"/> does (#282): every format with its own path read × every path read
/// × a first edit, a save over the source, a second edit and a save again. Each save writes what the same steps after
/// <c>MediaFile.Read</c> write.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class OwnReadSaveTests
{
	static readonly string[] Reads = ["path", "async-path", "format-path", "format-async-path"];

	// Pairs of edits: the first fills the tag, the second empties it or changes it again.
	static readonly Dictionary<string, (Action<IMediaFile> First, Action<IMediaFile> Second)> Edits = new () {
		["performers, then clear"] = (file => Tag (file).Performers = ["P1", "P2"], file => file.Tag!.Clear ()),
		["long title, then no stored tag"] = (file => Tag (file).Title = new string ('t', 3000), RemoveStoredTags),
		["title, then another"] = (file => Tag (file).Title = "One", file => file.Tag!.Title = "Two"),
		["long title, then a short one"] = (file => Tag (file).Title = new string ('t', 3000), file => file.Tag!.Title = "Short"),
		["clear, then a title"] = (file => file.Tag?.Clear (), file => Tag (file).Title = "Back"),
		["no stored tag, then a title"] = (RemoveStoredTags, file => Tag (file).Title = "Back"),
	};

	public static IEnumerable<object[]> Rows () =>
		from fixture in Fixtures.Keys
		from edit in Edits.Keys
		from read in Reads
		select new object[] { fixture, edit, read };

	// Every format with its own path read: the span-save fixtures, which hold a tag, and every tagless one.
	static readonly Dictionary<string, (string Extension, Func<byte[]> Build)> Fixtures =
		SpanSaveKit.Fixtures.Select (entry => KeyValuePair.Create ("tagged" + entry.Key, (SpanSaveKit.Extension (entry.Key), entry.Value.Build)))
			.Concat (TaglessFixtures.All.Select (entry => KeyValuePair.Create ("untagged." + entry.Key, (entry.Value.Extension, entry.Value.Build))))
			.ToDictionary (entry => entry.Key, entry => entry.Value);

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task SaveAfterSave_WritesWhatMediaFileReadWrites (string fixture, string edit, string read)
	{
		var expected = await Run (fixture, edit, "path");
		var actual = await Run (fixture, edit, read);
		for (var step = 0; step < expected.Count; step++) {
			Assert.AreEqual (expected[step].Error, actual[step].Error, $"save {step + 1}");
			if (expected[step].Bytes is not { } bytes)
				continue;
			Assert.IsTrue (actual[step].Bytes.AsSpan ().SequenceEqual (bytes),
				$"save {step + 1} wrote {actual[step].Bytes!.Length} bytes; after MediaFile.Read, {bytes.Length}, first differing at {First (actual[step].Bytes!, bytes)}");
		}
	}

	// Reads the fixture on read, then makes each edit and saves over the source: what each save wrote, or its error.
	static async Task<List<(string? Error, byte[]? Bytes)>> Run (string fixture, string edit, string read)
	{
		var (extension, build) = Fixtures[fixture];
		var files = new MockFileSystem ();
		var outcomes = new List<(string? Error, byte[]? Bytes)> ();
		using var file = Open (read, "/in" + extension, build (), files) as IDisposable;
		var media = (IMediaFile)file!;
		foreach (var step in new[] { Edits[edit].First, Edits[edit].Second }) {
			step (media);
			var result = await SpanSaveKit.SavePath (media, null, sync: true, files);
			outcomes.Add ((result.Error, result.IsSuccess ? files.ReadAllBytes ("/in" + extension) : null));
		}

		return outcomes;
	}

	// MediaFile.Read or ReadAsync, or the file type's own ReadFromFile or ReadFromFileAsync, of bytes at name.
	static object Open (string read, string name, byte[] bytes, MockFileSystem files)
	{
		files.AddFile (name, bytes);
		if (read is "path" or "async-path") {
			var result = read == "path" ? MediaFile.Read (name, files) : MediaFile.ReadAsync (name, files).GetAwaiter ().GetResult ();
			Assert.IsTrue (result.IsSuccess, result.Error);
			return result.File!;
		}

		var type = MediaFile.ReadFromData (bytes, name).File!.GetType ();
		var method = read == "format-path" ? "ReadFromFile" : "ReadFromFileAsync";
		var own = type.GetMethods ().Single (m => m.Name == method && m.IsStatic && m.GetParameters ().Length >= 2
			&& m.GetParameters ()[0].ParameterType == typeof (string) && m.GetParameters ()[1].ParameterType == typeof (IFileSystem));
		var arguments = own.GetParameters ().Select ((p, i) => i == 0 ? name : i == 1 ? files : p.DefaultValue).ToArray ();
		dynamic ownResult = own.Invoke (null, arguments)!;
		if (read == "format-async-path")
			ownResult = ((dynamic)ownResult).GetAwaiter ().GetResult ();
		Assert.IsTrue ((bool)ownResult.IsSuccess, (string?)ownResult.Error);
		return (object)ownResult.File;
	}

	static Tag Tag (IMediaFile file)
	{
		if (file is DsfFile dsf)
			dsf.EnsureId3v2Tag ();
		if (file is DffFile dff)
			dff.EnsureId3v2Tag ();
		return file.Tag!;
	}

	// Sets every stored-tag property the caller can set to null.
	static void RemoveStoredTags (IMediaFile file)
	{
		foreach (var property in TaglessFixtures.StoredTagProperties (file).Where (p => p.SetMethod is { IsPublic: true }))
			property.SetValue (file, null);
	}

	static int First (byte[] a, byte[] b)
	{
		var at = 0;
		while (at < a.Length && at < b.Length && a[at] == b[at])
			at++;
		return at;
	}
}
