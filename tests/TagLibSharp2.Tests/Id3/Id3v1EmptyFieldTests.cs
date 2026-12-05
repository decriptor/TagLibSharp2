// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Mpeg;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// An ID3v1 field with no text (all NUL, all spaces, or set to null and saved) reads as null on every carrier and entry
/// point, as an empty field does in the other tag types (#268). The unified Tag view hid it.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class Id3v1EmptyFieldTests
{
	static readonly (string Name, int Offset, int Size)[] Fields = [
		("Title", 3, 30), ("Artist", 33, 30), ("Album", 63, 30), ("Year", 93, 4), ("Comment", 97, 30),
	];

	static readonly string[] Carriers = ["mp3", "aac", "mpeg-ps"];

	static byte[] Audio (string carrier) => carrier switch {
		"mp3" => Enumerable.Range (0, 4).SelectMany (_ => Mp3Frame ()).ToArray (),
		"aac" => AacTestBuilder.Adts (10),
		_ => MpegPsTestBuilder.ProgramStream ()
	};

	static byte[] Mp3Frame ()
	{
		var frame = new byte[417];
		frame[0] = 0xFF;
		frame[1] = 0xFB;
		frame[2] = 0x90;
		return frame;
	}

	static string Name (string carrier) => "file" + carrier switch { "mp3" => ".mp3", "aac" => ".aac", _ => ".mpg" };

	/// <summary>A raw ID3v1 tag: every field "x", except <paramref name="field"/>, which holds <paramref name="fill"/>.</summary>
	static byte[] Raw (string field, byte fill)
	{
		var tag = new byte[Id3v1Tag.TagSize];
		"TAG"u8.CopyTo (tag);
		tag.AsSpan (3, 124).Fill ((byte)'x');
		tag[125] = 0xFF;
		tag[127] = 255;
		var (_, offset, size) = Fields.Single (f => f.Name == field);
		tag.AsSpan (offset, size).Fill (fill);
		return tag;
	}

	static Id3v1Tag Read (byte[] bytes, string carrier, string entry)
	{
		var result = SkipPicturesFixtures_Read (bytes, carrier, entry);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return (Id3v1Tag)result.File!.GetType ().GetProperty ("Id3v1Tag")!.GetValue (result.File)!;
	}

	static MediaFileResult SkipPicturesFixtures_Read (byte[] bytes, string carrier, string entry) =>
		Core.SkipPicturesFixtures.Read (bytes, Name (carrier), entry, skip: false);

	static IEnumerable<object[]> Matrix (params string[] shapes) =>
		from carrier in Carriers
		from entry in Core.SkipPicturesFixtures.Entries
		from field in Fields
		from shape in shapes
		select new object[] { carrier, entry, field.Name, shape };

	public static IEnumerable<object[]> ReadMatrix => Matrix ("nul", "space");

	public static IEnumerable<object[]> SaveMatrix => Matrix ("saved-null");

	static string? Get (Tag tag, string field) => (string?)typeof (Tag).GetProperty (field)!.GetValue (tag);

	[TestMethod]
	[DynamicData (nameof (ReadMatrix))]
	public void Read_AFieldWithNoText_IsNull (string carrier, string entry, string field, string shape)
	{
		var bytes = Audio (carrier).Concat (Raw (field, shape == "nul" ? (byte)0 : (byte)' ')).ToArray ();

		var tag = Read (bytes, carrier, entry);

		Assert.IsNull (Get (tag, field), $"{carrier} {entry} {field} {shape}");
		Assert.IsNotNull (Get (tag, field == "Title" ? "Artist" : "Title"), "the other fields are untouched");
	}

	[TestMethod]
	[DynamicData (nameof (SaveMatrix))]
	public void SetToNullAndSaved_ReadsNull (string carrier, string entry, string field, string shape)
	{
		var bytes = Audio (carrier).Concat (Raw (field, (byte)'x')).ToArray ();
		var file = Core.SkipPicturesFixtures.Read (bytes, Name (carrier), entry, skip: false).File!;
		typeof (Tag).GetProperty (field)!.SetValue (file.GetType ().GetProperty ("Id3v1Tag")!.GetValue (file), null);

		var saved = Core.SkipPicturesFixtures.Render (file, bytes)!;

		Assert.IsNull (Get (Read (saved, carrier, entry), field), $"{carrier} {entry} {field} {shape}");
	}

	[TestMethod]
	[DataRow ("Title")]
	[DataRow ("Artist")]
	[DataRow ("Album")]
	[DataRow ("Year")]
	[DataRow ("Comment")]
	public void EveryConstructionPath_ReadsNull (string field)
	{
		var info = typeof (Tag).GetProperty (field)!;
		var cleared = new Id3v1Tag { Title = "t", Artist = "a", Album = "b", Year = "1999", Comment = "c" };
		cleared.Clear ();
		var emptied = new Id3v1Tag ();
		info.SetValue (emptied, "x");
		info.SetValue (emptied, "");
		var parsed = Id3v1Tag.Read (Raw (field, 0)).Tag!;
		var rendered = Id3v1Tag.Read (new Id3v1Tag ().Render ().ToArray ()).Tag!;

		Assert.IsNull (info.GetValue (new Id3v1Tag ()), "fresh");
		Assert.IsNull (info.GetValue (cleared), "Clear");
		Assert.IsNull (info.GetValue (emptied), "set to an empty string");
		Assert.IsNull (info.GetValue (parsed), "parsed");
		Assert.IsNull (info.GetValue (rendered), "render then parse");
	}

	[TestMethod]
	public void Performers_OfAnEmptyArtist_AreAnEmptyArray ()
	{
		var tag = Id3v1Tag.Read (Raw ("Artist", 0)).Tag!;

		Assert.IsEmpty (tag.Performers);
		Assert.IsEmpty (tag.Genres);
	}

	[TestMethod]
	public void WritingBackWhatWasRead_ChangesNothing ()
	{
		var original = Audio ("mp3").Concat (Raw ("Album", 0)).ToArray ();
		var file = (Mp3File)Core.SkipPicturesFixtures.Read (original, "a.mp3", "data", skip: false).File!;
		var before = Core.SkipPicturesFixtures.Render (file, original)!;

		file.Id3v1Tag!.Album = file.Id3v1Tag.Album;

		CollectionAssert.AreEqual (before, Core.SkipPicturesFixtures.Render (file, original));
		CollectionAssert.AreEqual (original, before);
	}
}
