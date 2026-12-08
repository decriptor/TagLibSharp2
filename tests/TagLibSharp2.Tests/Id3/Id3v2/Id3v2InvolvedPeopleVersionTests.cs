// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// ID3v2.3 has one involved-people list, IPLS (https://id3.org/id3v2.3.0 §4.4: "There may only be one 'IPLS' frame in
/// each tag"); ID3v2.4 replaced it with TIPL and TMCL (https://id3.org/id3v2.4.0-frames §4.2.2), which v2.3 does not
/// define. A v2.3 tag, and a v2.2 tag, which is written as v2.3, writes every pair of its involved-people frames into
/// one IPLS (replacing any rejected TIPL, TMCL or IPLS frames); a v2.4 tag keeps TIPL and TMCL (#263, #267).
/// In a v2.2 or v2.3 tag, <see cref="Id3v2Tag.PerformersRole"/> reads the roles of every involved-people frame in order,
/// matching the merged IPLS written on save.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2InvolvedPeopleVersionTests
{
	static readonly string[] Players = ["Ann", "Bob"];
	static readonly string[] Roles = ["guitar", "vocals"];
	static readonly string[] Bass = ["bass"];
	static readonly string[] Drums = ["drums"];
	static readonly string[] TiplTmcl = ["TIPL", "TMCL"];
	static readonly string[] Ipls = ["IPLS"];

	static IEnumerable<string> FrameIds (byte[] tag) =>
		Id3v2WrittenEncodingTests.WrittenFrames (tag).Select (f => f.Id);

	static string Pairs (InvolvedPeopleFrame frame) => string.Join ("|", frame.Pairs.Select (p => p.Role + "=" + p.Person));

	public enum Save
	{
		Render,
		SpanRender,
		Path,
		AsyncPath,
		InPlace,
	}

	public static IEnumerable<object[]> RoundTripRows =>
		from version in new[] { Id3v2Version.V22, Id3v2Version.V23, Id3v2Version.V24 }
		from save in Enum.GetValues<Save> ()
		select new object[] { version, save };

	static async Task<byte[]> SaveAsync (Id3v2Version version, Save save, Action<Id3v2Tag> edit)
	{
		if (save == Save.Render) {
			var tag = new Id3v2Tag (version);
			edit (tag);
			return tag.Render ().ToArray ();
		}

		byte[] original = [.. TestBuilders.Id3v2.CreateHeader ((byte)version, 16), .. new byte[16], .. new byte[256]];
		var files = new MockFileSystem ();
		files.AddFile ("/in.mp3", original);
		var file = Mp3File.ReadFromFile ("/in.mp3", files).File!;
		edit (file.Id3v2Tag!);
		switch (save) {
			case Save.SpanRender:
				return file.Render (original).ToArray ();
			case Save.Path:
				Assert.IsTrue (file.SaveToFile ("/out.mp3", files).IsSuccess);
				return files.ReadAllBytes ("/out.mp3");
			case Save.AsyncPath:
				Assert.IsTrue ((await file.SaveToFileAsync ("/out.mp3", files)).IsSuccess);
				return files.ReadAllBytes ("/out.mp3");
			default:
				Assert.IsTrue (file.SaveToFile (files).IsSuccess);
				return files.ReadAllBytes ("/in.mp3");
		}
	}

	[TestMethod]
	[DynamicData (nameof (RoundTripRows))]
	public async Task Save_PerformersRole_WritesTheVersionsFrameAndReadsBack (Id3v2Version version, Save save)
	{
		var written = await SaveAsync (version, save, tag => {
			tag.Performers = Players;
			tag.PerformersRole = Roles;
		});

		var ids = FrameIds (written).ToList ();
		var reread = Id3v2Tag.Read (written).Tag!;
		if (version == Id3v2Version.V24) {
			CollectionAssert.Contains (ids, "TMCL");
			CollectionAssert.DoesNotContain (ids, "IPLS");
		} else {
			Assert.AreEqual (1, ids.Count (id => id == "IPLS"), string.Join (",", ids));
			CollectionAssert.DoesNotContain (ids, "TMCL");
			CollectionAssert.DoesNotContain (ids, "TIPL");
			// ID3v2.3.0 §4.4: IPLS pairs each involvement with one person. TPE1 joins the names into "Ann/Bob" (§4.2,
			// #286), but each role still pairs with the name in its place as set.
			Assert.AreEqual ("guitar=Ann|vocals=Bob", Pairs (reread.GetInvolvedPeopleFrame ("IPLS")!));
		}
		CollectionAssert.AreEqual (Roles, reread.PerformersRole);
	}

	// Both lists of a v2.3 tag go into its one IPLS, in the tag's order; a v2.4 tag keeps both frames.
	[TestMethod]
	[DataRow (Id3v2Version.V22)]
	[DataRow (Id3v2Version.V23)]
	[DataRow (Id3v2Version.V24)]
	public void Render_InvolvedPeopleAndMusicianCredits_MergeIntoOneIplsBeforeV24 (Id3v2Version version)
	{
		var tag = new Id3v2Tag (version);
		var tipl = new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople);
		tipl.Add ("producer", "Pat");
		var tmcl = new InvolvedPeopleFrame (InvolvedPeopleFrameType.MusicianCredits);
		tmcl.Add ("guitar", "Ann");
		tag.AddInvolvedPeopleFrame (tipl);
		tag.AddInvolvedPeopleFrame (tmcl);

		var written = tag.Render ().ToArray ();

		var ids = FrameIds (written).ToList ();
		var reread = Id3v2Tag.Read (written).Tag!;
		if (version == Id3v2Version.V24) {
			CollectionAssert.AreEqual (TiplTmcl, ids);
			Assert.AreEqual ("producer=Pat", Pairs (reread.GetInvolvedPeopleFrame ("TIPL")!));
			Assert.AreEqual ("guitar=Ann", Pairs (reread.GetInvolvedPeopleFrame ("TMCL")!));
		} else {
			CollectionAssert.AreEqual (Ipls, ids);
			Assert.AreEqual ("producer=Pat|guitar=Ann", Pairs (reread.GetInvolvedPeopleFrame ("IPLS")!));
		}
	}

	// The roles a tag shows are the ones it shows after a save: in v2.3 every list, which the save writes as one IPLS;
	// in v2.4 the TMCL.
	[TestMethod]
	[DataRow (Id3v2Version.V22, "producer|guitar")]
	[DataRow (Id3v2Version.V23, "producer|guitar")]
	[DataRow (Id3v2Version.V24, "guitar")]
	public void PerformersRole_TagWithBothLists_ReadsTheSameBeforeAndAfterASave (Id3v2Version version, string expected)
	{
		var tag = new Id3v2Tag (version);
		var tipl = new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople);
		tipl.Add ("producer", "Pat");
		var tmcl = new InvolvedPeopleFrame (InvolvedPeopleFrameType.MusicianCredits);
		tmcl.Add ("guitar", "Ann");
		tag.AddInvolvedPeopleFrame (tipl);
		tag.AddInvolvedPeopleFrame (tmcl);

		var before = string.Join ("|", tag.PerformersRole!);
		var after = string.Join ("|", Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!.PerformersRole!);

		Assert.AreEqual (expected, before);
		Assert.AreEqual (expected, after);
	}

	// In a v2.4 tag the performer roles are the TMCL alone: setting them leaves a TIPL as it is.
	[TestMethod]
	public void Set_PerformersRoleOnV24Tag_KeepsTheTipl ()
	{
		var tag = Id3v2Tag.Read (Tag (4, "TIPL", ("producer", "Pat"))).Tag!;
		tag.Performers = ["Ann"];

		tag.PerformersRole = ["guitar"];

		var reread = Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!;
		Assert.AreEqual ("producer=Pat", Pairs (reread.GetInvolvedPeopleFrame ("TIPL")!));
		Assert.AreEqual ("guitar=Ann", Pairs (reread.GetInvolvedPeopleFrame ("TMCL")!));
	}

	static byte[] Tag (byte version, string frameId, params (string Role, string Person)[] pairs)
	{
		var body = new List<byte> { 0 };
		foreach (var (role, person) in pairs) {
			body.AddRange (System.Text.Encoding.Latin1.GetBytes (role));
			body.Add (0);
			body.AddRange (System.Text.Encoding.Latin1.GetBytes (person));
			body.Add (0);
		}
		var frame = TestBuilders.Id3v2.CreateFrame (frameId, [.. body], version);
		return [.. TestBuilders.Id3v2.CreateHeader (version, (uint)frame.Length), .. frame];
	}

	// What a file holds is read as before: TMCL and TIPL in a v2.3 tag, IPLS in a v2.4 tag.
	[TestMethod]
	public void Read_FrameTheVersionDoesNotDefine_IsReadAsBefore ()
	{
		var v23 = Id3v2Tag.Read (Tag (3, "TMCL", ("bass", "Cy"))).Tag!;
		var v24 = Id3v2Tag.Read (Tag (4, "IPLS", ("bass", "Cy"))).Tag!;

		Assert.AreEqual ("bass=Cy", Pairs (v23.GetInvolvedPeopleFrame ("TMCL")!));
		CollectionAssert.AreEqual (Bass, v23.PerformersRole);
		Assert.AreEqual ("bass=Cy", Pairs (v24.GetInvolvedPeopleFrame ("IPLS")!));
		Assert.IsNull (v24.PerformersRole, "a v2.4 tag's performer roles are its TMCL");
	}

	// The roles a v2.3 tag shows are its IPLS's, so setting them replaces that list: no old role stays to show again.
	[TestMethod]
	public void Set_PerformersRoleOnV23TagWithIpls_ReplacesTheList ()
	{
		var tag = Id3v2Tag.Read (Tag (3, "IPLS", ("bass", "Cy"))).Tag!;
		CollectionAssert.AreEqual (Bass, tag.PerformersRole);
		tag.Performers = ["Dee"];

		tag.PerformersRole = ["drums"];

		var reread = Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!;
		Assert.AreEqual ("drums=Dee", Pairs (reread.GetInvolvedPeopleFrame ("IPLS")!));
		CollectionAssert.AreEqual (Drums, reread.PerformersRole);
	}

	[TestMethod]
	public void Set_PerformersRoleNullOnV23TagWithIpls_RemovesTheList ()
	{
		var tag = Id3v2Tag.Read (Tag (3, "IPLS", ("bass", "Cy"))).Tag!;

		tag.PerformersRole = null;

		var written = tag.Render ().ToArray ();
		CollectionAssert.DoesNotContain (FrameIds (written).ToList (), "IPLS");
		Assert.IsNull (Id3v2Tag.Read (written).Tag!.PerformersRole);
	}

	// An IPLS read from a v2.3 tag and not changed keeps its bytes.
	[TestMethod]
	public void Render_UnchangedV23Ipls_KeepsItsBytes ()
	{
		var original = Tag (3, "IPLS", ("bass", "Cy"), ("mix", "Eve"));
		var body = Id3v2WrittenEncodingTests.WrittenFrames (original).Single ().Body;

		var written = Id3v2Tag.Read (original).Tag!.Render ().ToArray ();

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (written);
		Assert.HasCount (1, frames);
		Assert.AreEqual ("IPLS", frames[0].Id);
		CollectionAssert.AreEqual (body, frames[0].Body);
	}

	// A v2.3 tag an earlier version wrote with TMCL is written with IPLS on its next save, with the same roles.
	[TestMethod]
	public void Render_V23TagWithTmcl_WritesIpls ()
	{
		var tag = Id3v2Tag.Read (Tag (3, "TMCL", ("bass", "Cy"))).Tag!;

		var written = tag.Render ().ToArray ();

		CollectionAssert.AreEqual (Ipls, FrameIds (written).ToList ());
		CollectionAssert.AreEqual (Bass, Id3v2Tag.Read (written).Tag!.PerformersRole);
	}

	// #267: a rejected TMCL, TIPL or IPLS (invalid encoding byte or empty body) is replaced when the v2.3 tag
	// writes its merged IPLS, so the tag holds at most one involved-people list.
	[TestMethod]
	[DataRow ("TMCL", new byte[] { 0xFF, (byte)'x', 0 })]
	[DataRow ("TIPL", new byte[] { 0xFF, (byte)'x', 0 })]
	[DataRow ("IPLS", new byte[] { 0xFF, (byte)'x', 0 })]
	[DataRow ("TMCL", new byte[] { })]
	[DataRow ("TIPL", new byte[] { })]
	[DataRow ("IPLS", new byte[] { })]
	public void Render_V23TagWithRejectedInvolvedPeopleBesideMergedIpls_WritesOnlyMergedIpls (string rejectedId, byte[] rejectedBody)
	{
		var validBody = new byte[] { 0, (byte)'b', (byte)'a', (byte)'s', (byte)'s', 0, (byte)'C', (byte)'y', 0 };
		var validFrame = TestBuilders.Id3v2.CreateFrame ("IPLS", validBody, 3);
		var rejectedFrame = TestBuilders.Id3v2.CreateFrame (rejectedId, rejectedBody, 3);
		byte[] raw = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)(validFrame.Length + rejectedFrame.Length)), .. validFrame, .. rejectedFrame];

		var tag = Id3v2Tag.Read (raw).Tag!;
		var written = tag.Render ().ToArray ();

		CollectionAssert.AreEqual (Ipls, FrameIds (written).ToList ());
		Assert.AreEqual ("bass=Cy", Pairs (Id3v2Tag.Read (written).Tag!.GetInvolvedPeopleFrame ("IPLS")!));
	}

	[TestMethod]
	[DataRow ("TMCL")]
	[DataRow ("TIPL")]
	[DataRow ("IPLS")]
	public void AddInvolvedPeopleFrame_V23TagWithRejectedFrame_WritesOnlyMergedIpls (string rejectedId)
	{
		var rejectedFrame = TestBuilders.Id3v2.CreateFrame (rejectedId, [0x09, (byte)'x', 0], 3);
		byte[] raw = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)rejectedFrame.Length), .. rejectedFrame];

		var tag = Id3v2Tag.Read (raw).Tag!;
		var added = new InvolvedPeopleFrame (InvolvedPeopleFrameType.MusicianCredits);
		added.Add ("guitar", "Ann");
		tag.AddInvolvedPeopleFrame (added);

		var written = tag.Render ().ToArray ();

		CollectionAssert.AreEqual (Ipls, FrameIds (written).ToList ());
		Assert.AreEqual ("guitar=Ann", Pairs (Id3v2Tag.Read (written).Tag!.GetInvolvedPeopleFrame ("IPLS")!));
	}
}
