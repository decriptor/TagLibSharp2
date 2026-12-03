// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The tag a tagless file's views create belongs to the views only while the file still stores it: a tag the caller
/// removed is created again by the next write, and one the caller assigned is never dropped.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class TagCreationTests
{
	static Mp3File Tagless () => Mp3File.Read (TaglessFixtures.All["mp3"].Build ()).File!;

	[TestMethod]
	public void TagTheCallerRemoved_IsCreatedAgainByTheNextWrite ()
	{
		var file = Tagless ();
		file.Tag!.Title = "First";
		file.Id3v2Tag = null;

		file.Tag!.Title = "Second";

		Assert.AreEqual ("Second", file.Id3v2Tag!.Title);
	}

	[TestMethod]
	public void TagTheCallerAssigned_IsKeptWhenAViewEmptiesIt ()
	{
		var file = Tagless ();
		file.Tag!.Title = "Created";
		var assigned = new Id3v2Tag { Title = "Assigned" };
		file.Id3v2Tag = assigned;

		file.Tag!.Title = null;

		Assert.AreSame (assigned, file.Id3v2Tag);
	}

	// The tag the view created, emptied after the caller replaced it, is no longer the file's: a write that does not
	// create (a removal) must not drop the caller's tag in its place.
	[TestMethod]
	public void TagTheCallerAssigned_IsKeptWhenTheReplacedCreatedTagIsEmptied ()
	{
		var file = Tagless ();
		file.Tag!.Title = "Created";
		var created = file.Id3v2Tag!;
		var assigned = new Id3v2Tag { Title = "Assigned" };
		file.Id3v2Tag = assigned;
		created.Title = null;

		file.Tag!.RemoveCustomField ("MOOD");

		Assert.AreSame (assigned, file.Id3v2Tag);
	}

	[TestMethod]
	public void CreatedTag_IsKeptWhileItStoresAValue_AndDroppedWhenAnotherViewEmptiesIt ()
	{
		var file = Tagless ();
		file.Tag!.Title = "Kept";
		file.Tag!.Album = "Album";
		Assert.AreEqual ("Kept", file.Id3v2Tag!.Title);

		file.Tag!.Title = null;
		Assert.IsNotNull (file.Id3v2Tag, "the album is still stored");
		file.Tag!.Album = null;

		Assert.IsNull (file.Id3v2Tag);
	}

	// A view whose created tag the caller swapped for a tag with no custom fields answers for the stored tag: a write
	// now creates nothing.
	[TestMethod]
	public void ViewOverAStoredTagWithoutCustomFields_DoesNotClaimThem ()
	{
		var file = Tagless ();
		file.Tag!.Title = "Created";
		file.Id3v2Tag = null;
		file.Id3v1Tag = new TagLibSharp2.Id3.Id3v1Tag { Title = "Old" };

		Assert.IsFalse (file.Tag!.SupportsCustomFields);
	}
}
