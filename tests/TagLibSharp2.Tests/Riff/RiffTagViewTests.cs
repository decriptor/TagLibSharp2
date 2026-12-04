// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// The public tag views of WAV, AVI and AIFF (#235) reach every store a reader shows (review 1 N6, N7): a set through
/// <c>Tag</c> writes the ID3v2 tag and the INFO list (or the AIFF text chunks) alike, <c>Clear</c> clears them all, and
/// after a save the object goes on as a fresh read of the saved file does.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class RiffTagViewTests
{
	static readonly string[] InfoFields = ["Title", "Artist", "Album", "Comment", "Genre", "Year", "Copyright"];

	public static IEnumerable<object[]> Fields => InfoFields.Select (name => new object[] { name });

	/// <summary>A WAV with an INFO list and an ID3v2 tag holding the same fields, as sample.wav holds them.</summary>
	static byte[] WavWithBoth ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal (soundBytes: 64)).File!;
		wav.InfoTag = new RiffInfoTag ();
		wav.Id3v2Tag = new Id3v2Tag (Id3v2Version.V23);
		Tag[] tags = [wav.InfoTag, wav.Id3v2Tag];
		foreach (var tag in tags) {
			foreach (var field in InfoFields)
				typeof (Tag).GetProperty (field)!.SetValue (tag, field == "Year" ? "2009" : "Old " + field);
		}

		var files = new MockFileSystem ();
		Assert.IsTrue (wav.SaveToFile ("/w.wav", files).IsSuccess);
		return files.ReadAllBytes ("/w.wav");
	}

	[TestMethod]
	[DynamicData (nameof (Fields))]
	public void Wav_SetThroughTag_WritesBothTags (string field)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/w.wav", WavWithBoth ());
		var wav = WavFile.ReadFromFile ("/w.wav", files).File!;
		var value = field == "Year" ? "2024" : "New " + field;

		typeof (Tag).GetProperty (field)!.SetValue (wav.Tag, value);
		Assert.IsTrue (wav.SaveToFile ().IsSuccess);

		var again = WavFile.Read (files.ReadAllBytes ("/w.wav")).File!;
		Assert.AreEqual (value, typeof (Tag).GetProperty (field)!.GetValue (again.Id3v2Tag), $"{field}: ID3v2");
		Assert.AreEqual (value, typeof (Tag).GetProperty (field)!.GetValue (again.InfoTag), $"{field}: INFO");
	}

	[TestMethod]
	public void Wav_ClearThroughTag_RemovesBothTags ()
	{
		var files = new MockFileSystem ();
		files.AddFile ("/w.wav", WavWithBoth ());
		var wav = WavFile.ReadFromFile ("/w.wav", files).File!;

		wav.Tag!.Clear ();
		Assert.IsTrue (wav.SaveToFile ().IsSuccess);

		var again = WavFile.Read (files.ReadAllBytes ("/w.wav")).File!;
		Assert.IsNull (again.InfoTag, "INFO");
		Assert.IsNull (again.Id3v2Tag, "ID3v2");
	}

	static readonly string[] Steps = ["clear", "title", "musicbrainz"];

	static readonly string[] Formats = ["wav", "avi", "aiff"];

	public static IEnumerable<object[]> Sequences =>
		from format in Formats
		from first in Steps
		from second in Steps
		select new object[] { format, first, second };

	/// <summary>
	/// {WAV, AVI, AIFF} x {first edit, save} x {second edit, save}: the object's second save is the fresh read's, so a
	/// value set after a Clear is stored, or not, as a fresh read of the cleared file stores it (review 1 N7).
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Sequences))]
	public void SaveAfterSave_IsTheFreshReadsSave (string format, string first, string second)
	{
		var path = "/f." + format;
		var files = new MockFileSystem ();
		files.AddFile (path, Build (format));
		var file = (IMediaFile)MediaFile.Read (path, files).File!;
		Apply (file, first);
		Save (file, files);
		var fresh = new MockFileSystem ();
		fresh.AddFile (path, files.ReadAllBytes (path));

		Apply (file, second);
		Save (file, files);
		var reread = (IMediaFile)MediaFile.Read (path, fresh).File!;
		Apply (reread, second);
		Save (reread, fresh);

		CollectionAssert.AreEqual (fresh.ReadAllBytes (path), files.ReadAllBytes (path), $"{format}: {first}, then {second}");
	}

	static readonly string[] ElsewhereFormats = ["wav", "wav-info", "avi", "aiff"];
	static readonly string[] Emptying = ["clear", "title-null"];
	static readonly string[] ElsewhereSeconds = ["title", "custom", "musicbrainz"];

	public static IEnumerable<object[]> ElsewhereSequences =>
		from format in ElsewhereFormats
		from first in Emptying
		from second in ElsewhereSeconds
		select new object[] { format, first, second };

	/// <summary>
	/// {WAV with both tags, WAV with INFO only, AVI, AIFF} x {Clear, Title = null} x {second edit}, each saved to another
	/// path: the object still describes its source, so the second save is a fresh read's of the source given both edits.
	/// A save elsewhere does not drop the tag the edit emptied (contract suite round 3, R2).
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (ElsewhereSequences))]
	public void SaveElsewhereTwice_IsTheFreshReadsSave (string format, string first, string second)
	{
		var extension = format == "aiff" ? ".aif" : "." + format[..3];
		SaveElsewhere.AssertSecondSaveIsFresh (Build (format), extension, file => Apply (file, first), file => Apply (file, second),
			$"{format}: {first}, then {second}");
	}

	static readonly bool[] HeldFirst = [true, false];

	public static IEnumerable<object[]> HeldAndViewCases =>
		from format in Formats
		from heldFirst in HeldFirst
		select new object[] { format, heldFirst };

	/// <summary>
	/// {WAV, AVI, AIFF} x {held edit first, view edit first}: Clear through the view and a save over the source write no
	/// ID3v2 tag; then a title through the view and an artist through the ID3v2 tag the caller held are both written,
	/// the held tag is still the file's, and the bytes are a fresh read's of the saved file given the same edits (its
	/// ID3v2 tag, or a new one assigned when it has none, standing for the held one) (review 3 B1).
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (HeldAndViewCases))]
	public void ClearSave_ThenViewAndHeldEdits_AreBothWritten (string format, bool heldFirst)
	{
		var extension = format == "aiff" ? ".aif" : "." + format;
		var path = "/f" + extension;
		var files = new MockFileSystem ();
		files.AddFile (path, Build (format));
		using var file = (IMediaFile)MediaFile.Read (path, files).File!;
		var held = HeldId3 (file);
		Assert.IsNotNull (held);
		file.Tag!.Clear ();
		Save (file, files);
		var cleared = files.ReadAllBytes (path);

		Edit (file, held, heldFirst);
		Save (file, files);

		Assert.AreSame (held, HeldId3 (file), $"{format}: the held tag is the file's");
		var written = files.ReadAllBytes (path);
		var reread = new MockFileSystem ();
		reread.AddFile (path, written);
		using (var again = (IMediaFile)MediaFile.Read (path, reread).File!) {
			Assert.AreEqual ("LATER", again.Tag!.Title, $"{format}: the view's title");
			Assert.AreEqual ("HELD", HeldId3 (again)?.Artist, $"{format}: the held tag's artist");
		}

		var fresh = new MockFileSystem ();
		fresh.AddFile (path, cleared);
		using var other = (IMediaFile)MediaFile.Read (path, fresh).File!;
		Edit (other, null, heldFirst);
		dynamic typed = other;
		FileWriteResult result = typed.SaveToFile ("/o" + extension, (IFileSystem)fresh);
		Assert.IsTrue (result.IsSuccess, result.Error);
		CollectionAssert.AreEqual (fresh.ReadAllBytes ("/o" + extension), written, $"{format}, held first {heldFirst}: a fresh read");

		// The fresh read has no held tag: its ID3v2 tag stands for it, or a new one assigned when it has none.
		static void Edit (IMediaFile file, Id3v2Tag? held, bool heldFirst)
		{
			if (heldFirst)
				Held (file, held).Artist = "HELD";
			file.Tag!.Title = "LATER";
			if (!heldFirst)
				Held (file, held).Artist = "HELD";
		}

		static Id3v2Tag Held (IMediaFile file, Id3v2Tag? held)
		{
			if (held is not null)
				return held;
			if (HeldId3 (file) is { } stored)
				return stored;
			dynamic typed = file;
			typed.Id3v2Tag = new Id3v2Tag ();
			return HeldId3 (file)!;
		}
	}

	/// <summary>
	/// After a clear and a save over the source, a view write that sets and then removes a value leaves the kept ID3v2
	/// tag empty: it is hidden again, not dropped, so a later edit through the held reference is still written (review
	/// 3 B1).
	/// </summary>
	[TestMethod]
	[DataRow ("wav")]
	[DataRow ("aiff")]
	public void ViewWriteThatEmptiesTheKeptTag_LeavesTheHeldReferenceLive (string format)
	{
		var extension = format == "aiff" ? ".aif" : "." + format;
		var path = "/f" + extension;
		var files = new MockFileSystem ();
		files.AddFile (path, Build (format));
		using var file = (IMediaFile)MediaFile.Read (path, files).File!;
		var held = HeldId3 (file)!;
		file.Tag!.Clear ();
		Save (file, files);

		file.Tag!.Title = "X";
		file.Tag!.Title = null;
		held.Artist = "HELD";
		Save (file, files);

		Assert.AreSame (held, HeldId3 (file), format);
		var reread = new MockFileSystem ();
		reread.AddFile (path, files.ReadAllBytes (path));
		using var again = (IMediaFile)MediaFile.Read (path, reread).File!;
		Assert.AreEqual ("HELD", HeldId3 (again)?.Artist, format);
	}

	static Id3v2Tag? HeldId3 (IMediaFile file) => (Id3v2Tag?)file.GetType ().GetProperty ("Id3v2Tag")!.GetValue (file);

	/// <summary>
	/// An id3 chunk the reader could not parse, replaced by an empty ID3v2 tag and saved: the file holds no id3 chunk, and
	/// a later save from the same object does not bring the unparsed chunk back, as a fresh read's save does not.
	/// </summary>
	[TestMethod]
	public void Wav_UnparsedId3ReplacedByAnEmptyTag_StaysGoneAfterTheNextSave ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal (soundBytes: 64)).File!;
		var files = new MockFileSystem ();
		Assert.IsTrue (wav.SaveToFile ("/w.wav", files).IsSuccess);
		byte[] junk = [.. "id3 "u8, 6, 0, 0, 0, .. "nope!!"u8];
		var bytes = files.ReadAllBytes ("/w.wav");
		byte[] withJunk = [.. bytes, .. junk];
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (withJunk.AsSpan (4), (uint)(withJunk.Length - 8));
		files.AddFile ("/w.wav", withJunk);
		var file = WavFile.ReadFromFile ("/w.wav", files).File!;
		Assert.IsNull (file.Id3v2Tag, "the chunk does not parse");

		file.Id3v2Tag = new Id3v2Tag ();
		Assert.IsTrue (file.SaveToFile ().IsSuccess);
		var afterFirst = files.ReadAllBytes ("/w.wav");
		Assert.IsTrue (file.SaveToFile ().IsSuccess, "a save with no edit");

		var fresh = new MockFileSystem ();
		fresh.AddFile ("/w.wav", afterFirst);
		var reread = WavFile.ReadFromFile ("/w.wav", fresh).File!;
		Assert.IsTrue (reread.SaveToFile ().IsSuccess);
		CollectionAssert.AreEqual (fresh.ReadAllBytes ("/w.wav"), files.ReadAllBytes ("/w.wav"));
		Assert.AreEqual (-1, files.ReadAllBytes ("/w.wav").AsSpan ().IndexOf ("nope!!"u8), "the unparsed chunk came back");
	}

	/// <summary>
	/// On an AVI with an INFO list and no ID3v2 tag, a field INFO cannot hold is not stored, as AviFile.Tag documents;
	/// an assigned ID3v2 tag keeps it.
	/// </summary>
	[TestMethod]
	public void Avi_FieldInfoCannotHold_IsStoredOnlyWithAnId3v2Tag ()
	{
		var original = new AviTestBuilder { Info = { ("INAM", "Old") } }.Build ();
		var avi = AviFile.Read (original).File!;
		avi.Tag.MusicBrainzAlbumArtistId = "v318";
		Assert.IsNull (AviFile.Read (avi.Render (original).ToArray ()).File!.Tag.MusicBrainzAlbumArtistId);

		avi.Id3v2Tag = new Id3v2Tag ();
		avi.Tag.MusicBrainzAlbumArtistId = "v318";
		Assert.AreEqual ("v318", AviFile.Read (avi.Render (original).ToArray ()).File!.Tag.MusicBrainzAlbumArtistId);
	}

	internal static byte[] Build (string format)
	{
		if (format == "wav")
			return WavWithBoth ();
		if (format == "wav-info") {
			var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal (soundBytes: 64)).File!;
			wav.InfoTag = new RiffInfoTag { Title = "Old" };
			var infoFiles = new MockFileSystem ();
			Assert.IsTrue (wav.SaveToFile ("/w.wav", infoFiles).IsSuccess);
			return infoFiles.ReadAllBytes ("/w.wav");
		}
		if (format == "avi") {
			var files = new MockFileSystem ();
			files.AddFile ("/a.avi", new AviTestBuilder { Info = { ("INAM", "Old"), ("IART", "Artist") } }.Build ());
			var avi = AviFile.ReadFromFile ("/a.avi", files).File!;
			avi.Id3v2Tag = new Id3v2Tag (Id3v2Version.V23) { Title = "Old", Artist = "Artist", Album = "Album" };
			Assert.IsTrue (avi.SaveToFile (files).IsSuccess);
			return files.ReadAllBytes ("/a.avi");
		}

		var aiffFiles = new MockFileSystem ();
		aiffFiles.AddFile ("/a.aif", TaglessFixtures.All["aiff"].Build ());
		var aiff = (AiffFile)MediaFile.Read ("/a.aif", aiffFiles).File!;
		// An ID3v2.3 tag: a tag the view creates is v2.4, so a kept emptied tag shows in the bytes.
		aiff.Id3v2Tag = new Id3v2Tag (Id3v2Version.V23) { Title = "Old", Artist = "Artist" };
		aiff.Title = "Old";
		Assert.IsTrue (aiff.SaveToFile (aiffFiles).IsSuccess);
		return aiffFiles.ReadAllBytes ("/a.aif");
	}

	static void Apply (IMediaFile file, string step)
	{
		var tag = file.Tag!;
		switch (step) {
			case "clear": tag.Clear (); break;
			case "title": tag.Title = "New title"; break;
			case "title-null": tag.Title = null; break;
			case "custom": tag.SetCustomField ("MYFIELD", "c1"); break;
			default: tag.MusicBrainzAlbumArtistId = "v318"; break;
		}
	}

	static void Save (IMediaFile file, MockFileSystem files)
	{
		dynamic typed = file;
		FileWriteResult result = typed.SaveToFile ((IFileSystem)files);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}
}
