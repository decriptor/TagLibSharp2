// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Ape;
using TagLibSharp2.Tests.Riff;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A tag the caller holds stays the file's tag after it is emptied and saved (review 2 B1): a save of an empty tag
/// writes no tag, but the object keeps the instance, so a later edit through it is written by the next save, as MP3,
/// FLAC and Ogg (the reference rows) already do. {held tag} x {Clear, every field removed} x {save over the source, save
/// elsewhere}, then a title through the held tag and the same save: the title is on disk, and the bytes are a fresh
/// read's (after a save elsewhere: of the source given the same edits; after a save over it: of the saved file, given
/// the title through its view, for a file whose held tag is its only tag).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class HeldTagTests
{
	// fixture, held property, whether a fresh read's view edit goes to that tag (raw AAC's view writes ID3v2 first)
	static readonly (string Fixture, string Property, bool Only)[] Holders = [
		(".ape", "ApeTag", true), (".wv", "ApeTag", true), (".mpc", "ApeTag", true), (".aac", "ApeTag", false),
		(".m4a", "Tag", true), ("wav", "Id3v2Tag", false), ("wav", "InfoTag", false), ("aiff", "Id3v2Tag", false),
		("avi", "Id3v2Tag", false), (".mp3", "Id3v2Tag", true), (".flac", "VorbisComment", true), (".ogg", "VorbisComment", true)];
	static readonly string[] Emptyings = ["clear", "remove-each"];
	static readonly bool[] OverSource = [true, false];

	public static IEnumerable<object[]> Cases =>
		from holder in Holders
		from emptying in Emptyings
		from over in OverSource
		select new object[] { holder.Fixture, holder.Property, holder.Only, emptying, over };

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void EmptiedHeldTag_TakesALaterEdit (string fixture, string property, bool only, string emptying, bool over)
	{
		var (source, extension) = Fixture (fixture);
		var cell = $"{fixture} {property} {emptying} over {over}";
		var files = new MockFileSystem ();
		var path = "/s" + extension;
		var target = over ? path : "/o" + extension;
		files.AddFile (path, source);
		using var file = (IMediaFile)MediaFile.Read (path, files).File!;
		var held = Held (file, property);

		Empty (held, emptying);
		Save (file, target, over, files);
		var firstWritten = files.ReadAllBytes (target);
		held.Title = "LATER";
		Save (file, target, over, files);

		var written = files.ReadAllBytes (target);
		var reread = new MockFileSystem ();
		reread.AddFile (path, written);
		using (var again = (IMediaFile)MediaFile.Read (path, reread).File!)
			Assert.AreEqual ("LATER", Held (again, property)?.Title, $"{cell}: the title set through the held tag is on disk");

		if (!over) {
			CollectionAssert.AreEqual (FreshHeld (source, extension, property, emptying), written, $"{cell}: a fresh read of the source");
		} else if (only) {
			var fresh = new MockFileSystem ();
			fresh.AddFile (path, firstWritten);
			using var other = (IMediaFile)MediaFile.Read (path, fresh).File!;
			other.Tag!.Title = "LATER";
			Save (other, "/o" + extension, over: false, fresh);
			CollectionAssert.AreEqual (fresh.ReadAllBytes ("/o" + extension), written, $"{cell}: a fresh read of the saved file");
		}
	}

	/// <summary>
	/// An MP4 tag the caller assigned stays the file's tag after a save over the source writes it, so a later edit through
	/// it is written (review 2 B1).
	/// </summary>
	[TestMethod]
	public void Mp4_AssignedTag_TakesALaterEdit ()
	{
		var (source, extension) = Fixture (".m4a");
		var files = new MockFileSystem ();
		files.AddFile ("/s" + extension, source);
		using var file = (Mp4File)MediaFile.Read ("/s" + extension, files).File!;
		var assigned = new Mp4Tag { Title = "Assigned" };
		file.Tag = assigned;
		Assert.IsTrue (file.SaveToFile (files).IsSuccess);

		assigned.Album = "LATER";
		Assert.IsTrue (file.SaveToFile (files).IsSuccess);

		using var again = (IMediaFile)MediaFile.Read ("/s" + extension, files).File!;
		Assert.AreEqual ("LATER", again.Tag!.Album);
		Assert.AreEqual ("Assigned", again.Tag!.Title);
	}

	static (byte[] Bytes, string Extension) Fixture (string name)
	{
		if (name is "wav" or "aiff" or "avi")
			return (RiffTagViewTests.Build (name), name == "aiff" ? ".aif" : "." + name);
		if (name is ".ape" or ".wv" or ".mpc" or ".aac")
			return (ApeTagItemOrderTests.Carrier (name, ApeTagItemOrderTests.Tag (true, ["Title=T", "Artist=A"])), name);

		var tagless = TaglessFixtures.All[name[1..]];
		var files = new MockFileSystem ();
		var path = "/t" + tagless.Extension;
		files.AddFile (path, tagless.Build ());
		using (var file = (IMediaFile)MediaFile.Read (path, files).File!) {
			file.Tag!.Title = "T";
			file.Tag!.Artist = "A";
			Save (file, path, over: true, files);
		}

		return (files.ReadAllBytes (path), tagless.Extension);
	}

	static byte[] FreshHeld (byte[] source, string extension, string property, string emptying)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/s" + extension, source);
		using var file = (IMediaFile)MediaFile.Read ("/s" + extension, files).File!;
		var held = Held (file, property);
		Empty (held, emptying);
		held.Title = "LATER";
		Save (file, "/o" + extension, over: false, files);
		return files.ReadAllBytes ("/o" + extension);
	}

	static Tag Held (IMediaFile file, string property) =>
		(Tag)file.GetType ().GetProperty (property, BindingFlags.Public | BindingFlags.Instance)!.GetValue (file)!;

	static void Empty (Tag tag, string emptying)
	{
		if (emptying == "clear") {
			tag.Clear ();
			return;
		}

		foreach (var property in typeof (Tag).GetProperties ().Where (p => p.CanWrite && p.GetSetMethod () is not null)) {
			if (property.PropertyType == typeof (string) && property.GetValue (tag) is not null)
				property.SetValue (tag, null);
			else if (property.PropertyType == typeof (uint?) && property.GetValue (tag) is not null)
				property.SetValue (tag, null);
			else if (property.PropertyType == typeof (string[]) && property.GetValue (tag) is string[] { Length: > 0 })
				property.SetValue (tag, Array.Empty<string> ());
		}

		tag.Pictures = [];
	}

	static void Save (IMediaFile file, string path, bool over, MockFileSystem files)
	{
		dynamic typed = file;
		FileWriteResult result = over ? typed.SaveToFile ((IFileSystem)files) : typed.SaveToFile (path, (IFileSystem)files);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}
}
