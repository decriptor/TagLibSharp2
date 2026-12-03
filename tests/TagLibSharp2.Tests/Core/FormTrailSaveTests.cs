// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The bytes of a WAV or AIFF file after its RIFF or FORM form ends (#192, #197). They are not the form's chunks, but a
/// save wrote the form alone and dropped them: a form size short of the sound dropped the sound past it, and bytes that
/// are no chunk were lost. A save now writes them after the form as they were. An ID3v2 tag chunk a tagger appended
/// right after the form (exiftool reads it, and ffprobe in a WAV file), named as the format names it in either case, is
/// read as the file's tag chunk when the form holds none, on every entry point, so an edit writes the tag in the form
/// and leaves no stale copy after it for another reader to show. More such chunks right after it, or right after a form
/// with its own tag, are superseded: a save that rewrites the tag drops them, and one that leaves it as read carries
/// them. Every other byte after the form is carried as it was, a chunk whose tag reads no field among them. An ID3v2.2
/// tag there, such as taglib-samples' sample.aif holds, is read and written in the form as ID3v2.3 (#187).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class FormTrailSaveTests
{
	const int Sound = 1024;

	const string AfterTheForm = "After the form";

	static readonly string[] Formats = [".wav", ".aif"];

	// tag-after-form: an ID3 chunk right after the form, as in sample.aif; tag-then-junk: that chunk, then 37 bytes that
	// are no chunk; junk-after-form: those bytes alone; junk-then-tag: the bytes, then the chunk, which is then not right
	// after the form; form-short-of-sound: the form's size 16 bytes short, so the last 16 bytes of the sound are after
	// it; silent-tag-after-form: the chunk after a form with no sound (an empty data chunk; no SSND chunk), which a stream
	// read leaves nothing in the file for; tag-in-form-and-after: a form with an ID3 chunk of its own, then the chunk;
	// bad-tag-after-form: a chunk with the tag's identifier whose body is no ID3v2 tag, carried as it is;
	// v23-tag-after-form: the chunk with an ID3v2.3 tag, read like the v2.4 one; v22-tag-after-form: the chunk with an
	// ID3v2.2 tag, read like them too, and written in the form as ID3v2.3, as #187 writes a tag read as v2.2. Review 7
	// (N2 and nit 1):
	// other-case-tag-after-form: the chunk named in the other case ("ID3 " after a WAV form, "id3 " after an AIFF one),
	// read as the format's own; two-tags-after-form: the chunk, then a second one, which the first supersedes;
	// empty-tag-after-form: a chunk whose ID3v2.3 header is followed by bytes that are no frame, so the read finds no
	// field in it and carries it; tag-in-form-and-empty-after: that chunk after a form with a tag; cut-tag-after-form:
	// the chunk with its last 10 bytes cut off, so it runs past the end of the file. A tag chunk right after the form
	// whose tag the form already has (its own, or the one read from the chunk before it) is superseded: a save that
	// rewrites the form's tag drops it, so no other reader shows the old title, and a save that leaves the tag as read
	// carries it as it was.
	static readonly string[] Shapes = ["tag-after-form", "tag-then-junk", "junk-after-form", "junk-then-tag", "form-short-of-sound", "silent-tag-after-form", "tag-in-form-and-after", "bad-tag-after-form", "v23-tag-after-form", "v22-tag-after-form",
		"other-case-tag-after-form", "two-tags-after-form", "empty-tag-after-form", "tag-in-form-and-empty-after", "cut-tag-after-form"];

	static readonly string[] Reads = ["path", "async-path", "data"];

	static readonly string[] Saves = ["sync-path", "async-path", "sync-source", "async-source"];

	static readonly bool[] Edits = [false, true];

	public static IEnumerable<object[]> Rows () =>
		from format in Formats
		from shape in Shapes
		from read in Reads
		from save in Saves
		from edit in Edits
		select new object[] { format, shape, read, save, edit };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task BytesAfterTheForm_AreWrittenAfterItAsTheyWere (string format, string shape, string read, string save, bool edit)
	{
		var (bytes, carried, carriedOnEdit, title) = Build (format, shape);
		if (edit)
			carried = carriedOnEdit;
		var files = new MockFileSystem ();
		var file = SpanSaveKit.Open (format, read, bytes, files);
		var duration = file.AudioProperties?.Duration;
		Assert.AreEqual (title, file.Tag?.Title, "the title read");
		if (edit)
			Retitle (file, "A new title");

		var target = save.EndsWith ("source", StringComparison.Ordinal) ? "/in" + format : "/out" + format;
		var result = await SpanSaveKit.SavePath (file, target, save.StartsWith ("sync", StringComparison.Ordinal), files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.ReadAllBytes (target);
		var trail = bytes.AsSpan (carried);
		Assert.IsTrue (written.AsSpan ().EndsWith (trail), $"the {trail.Length} bytes carried, at the end as they were");
		Assert.AreEqual (written.Length - trail.Length, FormEnd (written, format), "the form, then those bytes and nothing else");
		var back = (IMediaFile)MediaFile.ReadFromData (written, "/back" + format).File!;
		Assert.AreEqual (duration, back.AudioProperties?.Duration);
		Assert.AreEqual (edit ? "A new title" : title, back.Tag?.Title);
		// With no edit the form is written as it was read, so the sound in it and the sound after it are one run again.
		// An edit adds a tag to the form, after the sound in it.
		if (shape == "form-short-of-sound" && !edit)
			Assert.IsGreaterThanOrEqualTo (0, written.AsSpan ().IndexOf (SoundBytes (bytes, format)), "the whole sound, in one run");
	}

	static readonly string[] EntryPoints = ["path", "async-path", "data", "stream", "async-stream", "skip-path", "skip-data", "skip-stream"];

	public static IEnumerable<object[]> ParityRows () =>
		from format in Formats
		from shape in Shapes
		select new object[] { format, shape };

	// Every entry point reads the same title and duration, the SkipPictures reads among them.
	[TestMethod]
	[DynamicData (nameof (ParityRows))]
	public void EveryEntryPoint_ReadsTheSameTag (string format, string shape)
	{
		var (bytes, _, _, title) = Build (format, shape);
		foreach (var entry in EntryPoints) {
			var file = ReadBy (entry, format, bytes);
			Assert.AreEqual (title, file.Tag?.Title, entry);
			Assert.AreEqual (ReadBy ("data", format, bytes).AudioProperties?.Duration, file.AudioProperties?.Duration, entry);
		}
	}

	// sample.aif, whose ID3 chunk follows the FORM's end, holds an ID3v2.2 tag (TT2, TP1, TAL and five more frames).
	// Every entry point reads it, and a save, with no edit or a new title, sync and async, writes the tag in the FORM
	// with nothing after it, keeping the other fields: exiftool and ffprobe then read the one tag.
	[TestMethod]
	[DataRow (true, false)]
	[DataRow (false, false)]
	[DataRow (true, true)]
	[DataRow (false, true)]
	public async Task SampleAif_V22TagAfterTheForm_IsReadAndWrittenInTheForm (bool sync, bool edit)
	{
		var bytes = File.ReadAllBytes (Corpus.Sample ("taglib-samples/sample.aif"));
		Assert.IsLessThan (bytes.Length, FormEnd (bytes, ".aif"), "sample.aif has bytes after its FORM");
		foreach (var entry in EntryPoints)
			Assert.AreEqual ("Aiff Title", ReadBy (entry, ".aif", bytes).Tag?.Title, entry);
		var files = new MockFileSystem ();
		files.AddFile ("/sample.aif", bytes);
		var file = (IMediaFile)MediaFile.Read ("/sample.aif", files).File!;
		if (edit)
			Retitle (file, "A new title");

		var result = await SpanSaveKit.SavePath (file, "/out.aif", sync, files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.ReadAllBytes ("/out.aif");
		Assert.AreEqual (written.Length, FormEnd (written, ".aif"), "the FORM, with nothing after it");
		var back = ((IMediaFile)MediaFile.ReadFromData (written, "/back.aif").File!).Tag!;
		Assert.AreEqual (edit ? "A new title" : "Aiff Title", back.Title);
		Assert.AreEqual ("Aiff Album", back.Album);
		Assert.AreEqual ("Aiff Artist", back.Performers?.Single ());
	}

	static IMediaFile ReadBy (string entry, string format, byte[] bytes)
	{
		var name = "/in" + format;
		var skip = new MediaReadOptions { SkipPictures = true };
		if (!entry.StartsWith ("skip-", StringComparison.Ordinal))
			return SpanSaveKit.Open (format, entry, bytes, new MockFileSystem ());
		var files = new MockFileSystem ();
		files.AddFile (name, bytes);
		var result = entry switch {
			"skip-path" => MediaFile.Read (name, skip, files),
			"skip-data" => MediaFile.ReadFromData (bytes, skip, name),
			_ => MediaFile.Read (new MemoryStream (bytes, writable: false), skip, name),
		};
		Assert.IsTrue (result.IsSuccess, entry + ": " + result.Error);
		return (IMediaFile)result.File!;
	}

	static void Retitle (IMediaFile file, string title)
	{
		if (file is AiffFile aiff)
			aiff.Title = title;
		else
			(((WavFile)file).Id3v2Tag ??= new Id3v2Tag ()).Title = title;
	}

	// The shapes with a superseded tag chunk after the form.
	static readonly string[] Superseded = ["tag-in-form-and-after", "two-tags-after-form"];

	public static IEnumerable<object[]> SupersededRows () =>
		from format in Formats
		from shape in Superseded
		from read in Reads
		from save in Saves
		select new object[] { format, shape, read, save };

	// Removing the tag rewrites it too: the superseded chunk goes with it, so no read finds the old tag in its place.
	[TestMethod]
	[DynamicData (nameof (SupersededRows))]
	public async Task RemovingTheTag_DropsTheSupersededChunk (string format, string shape, string read, string save)
	{
		var (bytes, _, carriedOnEdit, _) = Build (format, shape);
		var files = new MockFileSystem ();
		var file = SpanSaveKit.Open (format, read, bytes, files);
		RemoveTag (file);

		var target = save.EndsWith ("source", StringComparison.Ordinal) ? "/in" + format : "/out" + format;
		var result = await SpanSaveKit.SavePath (file, target, save.StartsWith ("sync", StringComparison.Ordinal), files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.ReadAllBytes (target);
		Assert.AreEqual (written.Length - (bytes.Length - carriedOnEdit), FormEnd (written, format), "the form, then nothing");
		Assert.IsNull (((IMediaFile)MediaFile.ReadFromData (written, "/back" + format).File!).Tag?.Title);
	}

	// A second save over the source after one that dropped the superseded chunk copies the right bytes, with or without
	// a second edit, whatever the second save decides (#212).
	[TestMethod]
	[DynamicData (nameof (SupersededTwiceRows))]
	public async Task SavingAgainOverTheSource_AfterTheChunkWasDropped (string format, string shape, string second)
	{
		var (bytes, _, carriedOnEdit, _) = Build (format, shape);
		var files = new MockFileSystem ();
		var file = SpanSaveKit.Open (format, "path", bytes, files);
		Retitle (file, "A new title");
		Assert.IsTrue ((await SpanSaveKit.SavePath (file, "/in" + format, sync: true, files)).IsSuccess);
		if (second == "edit")
			Retitle (file, "Again");
		else if (second == "back")
			Retitle (file, ((IMediaFile)SpanSaveKit.Open (format, "data", bytes, new MockFileSystem ())).Tag!.Title!);

		var result = await SpanSaveKit.SavePath (file, "/in" + format, sync: true, files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.ReadAllBytes ("/in" + format);
		Assert.AreEqual (written.Length - (bytes.Length - carriedOnEdit), FormEnd (written, format), "the form, then the bytes after the dropped chunk");
		Assert.IsTrue (written.AsSpan ().EndsWith (bytes.AsSpan (carriedOnEdit)));
		var back = ((IMediaFile)MediaFile.ReadFromData (written, "/back" + format).File!).Tag?.Title;
		Assert.AreEqual (second switch { "edit" => "Again", "back" => file.Tag?.Title, _ => "A new title" }, back);
	}

	static readonly string[] SecondSaves = ["none", "edit", "back"];

	public static IEnumerable<object[]> SupersededTwiceRows () =>
		from format in Formats
		from shape in Superseded
		from second in SecondSaves
		select new object[] { format, shape, second };

	// A SkipPictures read renders what a full read with its pictures cleared renders: clearing a picture from the form's
	// tag rewrites it, so the superseded chunk is dropped from both.
	[TestMethod]
	[DynamicData (nameof (PictureRows))]
	public void SkipPicturesRender_IsAFullReadWithItsPicturesCleared (string format, string shape)
	{
		var bytes = BuildWithPicture (format, shape);
		var full = (IMediaFile)MediaFile.ReadFromData (bytes, "/in" + format).File!;
		full.Tag!.Pictures = [];
		// From a path: a SkipPictures read of bytes or a stream keeps no copy of the sound to render.
		var skip = ReadBy ("skip-path", format, bytes);

		var expected = RenderOf (full);
		CollectionAssert.AreEqual (expected, RenderOf (skip));
		Assert.AreEqual (FormEnd (expected, format), expected.Length, "the superseded chunk dropped");
	}

	public static IEnumerable<object[]> PictureRows () =>
		from format in Formats
		from shape in Superseded.Append ("picture-only-tag-after-form")
		select new object[] { format, shape };

	// The superseded shapes with a picture in the form's tag: in the form's own, or in the chunk read as it; and a chunk
	// after the form whose tag holds a picture alone, which a SkipPictures read takes as a full read does, though the
	// copy it reads holds no field.
	static byte[] BuildWithPicture (string format, string shape)
	{
		var form = format == ".wav" ? TestBuilders.Wav.CreateMinimal (soundBytes: Sound) : TestBuilders.Aiff.CreateMinimal (soundBytes: Sound);
		var tag = new Id3v2Tag (Id3v2Version.V24) { Title = "With a picture" };
		tag.Pictures = [new PictureFrame ("image/png", PictureType.FrontCover, "", new BinaryData ([1, 2, 3, 4]))];
		var pictured = Chunk (format, tag.Render ().ToArray ());
		var after = TagChunk (format, AfterTheForm);
		if (shape == "picture-only-tag-after-form") {
			tag.Title = null;
			return [.. form, .. Chunk (format, tag.Render ().ToArray ())];
		}

		if (shape == "two-tags-after-form")
			return [.. form, .. pictured, .. after];
		byte[] grown = [.. form, .. pictured];
		WriteSize (grown, format, (uint)(grown.Length - 8));
		return [.. grown, .. after];
	}

	static byte[] RenderOf (IMediaFile file) => file is AiffFile aiff ? aiff.Render ().ToArray () : ((WavFile)file).Render ().ToArray ();

	static void RemoveTag (IMediaFile file)
	{
		if (file is AiffFile aiff)
			aiff.Id3v2Tag = null;
		else
			((WavFile)file).Id3v2Tag = null;
	}

	// A built file with Sound bytes of sound (none when silent), where the bytes a save carries after the form start
	// when it leaves the tag as read and when it rewrites it, and the title a read finds.
	static (byte[] Bytes, int Carried, int CarriedOnEdit, string? Title) Build (string format, string shape)
	{
		var (bytes, carried, title) = BuildShape (format, shape);
		var carriedOnEdit = shape switch {
			"tag-in-form-and-after" or "two-tags-after-form" => bytes.Length,
			_ => carried,
		};
		return (bytes, carried, carriedOnEdit, title);
	}

	static (byte[] Bytes, int Carried, string? Title) BuildShape (string format, string shape)
	{
		var silent = shape == "silent-tag-after-form";
		var form = format == ".wav" ? TestBuilders.Wav.CreateMinimal (soundBytes: silent ? 0 : Sound) : TestBuilders.Aiff.CreateMinimal (soundBytes: Sound);
		if (silent && format == ".aif") {
			form = form[..form.AsSpan ().IndexOf ("SSND"u8)];
			BinaryPrimitives.WriteUInt32BigEndian (form.AsSpan (4), (uint)(form.Length - 8));
		}

		byte[] junk = [.. Enumerable.Repeat ((byte)0xA5, 37)];
		var chunk = TagChunk (format, AfterTheForm);
		switch (shape) {
			case "tag-after-form":
			case "silent-tag-after-form":
				return ([.. form, .. chunk], form.Length + chunk.Length, AfterTheForm);
			case "v23-tag-after-form": {
					var v23 = TagChunk (format, AfterTheForm, Id3v2Version.V23);
					return ([.. form, .. v23], form.Length + v23.Length, AfterTheForm);
				}
			case "v22-tag-after-form": {
					var v22 = Chunk (format, TestBuilders.Id3v2.CreateTagWithTextFrameV22 ("TT2", AfterTheForm));
					return ([.. form, .. v22], form.Length + v22.Length, AfterTheForm);
				}
			case "tag-then-junk":
				return ([.. form, .. chunk, .. junk], form.Length + chunk.Length, AfterTheForm);
			case "junk-after-form":
				return ([.. form, .. junk], form.Length, null);
			case "junk-then-tag":
				return ([.. form, .. junk, .. chunk], form.Length, null);
			case "bad-tag-after-form": {
					byte[] bad = [.. chunk];
					bad[8] = (byte)'X';
					return ([.. form, .. bad], form.Length, null);
				}
			case "tag-in-form-and-after": {
					byte[] grown = [.. form, .. TagChunk (format, "In the form")];
					WriteSize (grown, format, (uint)(grown.Length - 8));
					return ([.. grown, .. chunk], grown.Length, "In the form");
				}
			case "other-case-tag-after-form": {
					byte[] other = [.. chunk];
					(format == ".wav" ? "ID3 "u8 : "id3 "u8).CopyTo (other);
					return ([.. form, .. other], form.Length + other.Length, AfterTheForm);
				}
			case "two-tags-after-form":
				return ([.. form, .. chunk, .. TagChunk (format, "Second")], form.Length + chunk.Length, AfterTheForm);
			case "empty-tag-after-form":
				return ([.. form, .. EmptyTagChunk (format)], form.Length, null);
			case "tag-in-form-and-empty-after": {
					byte[] grown = [.. form, .. TagChunk (format, "In the form")];
					WriteSize (grown, format, (uint)(grown.Length - 8));
					return ([.. grown, .. EmptyTagChunk (format)], grown.Length, "In the form");
				}
			case "cut-tag-after-form":
				return ([.. form, .. chunk[..^10]], form.Length, null);
			default: {
					var size = format == ".wav" ? BinaryPrimitives.ReadUInt32LittleEndian (form.AsSpan (4)) : BinaryPrimitives.ReadUInt32BigEndian (form.AsSpan (4));
					WriteSize (form, format, size - 16);
					return (form, form.Length - 16, null);
				}
		}
	}

	// An ID3 chunk with an ID3v2.4 tag of the title: "id3 " in a WAV, "ID3 " in an AIFF. Its body is even.
	static byte[] TagChunk (string format, string title, Id3v2Version version = Id3v2Version.V24) =>
		Chunk (format, new Id3v2Tag (version) { Title = title }.Render ().ToArray ());

	// An ID3 chunk whose ID3v2.3 header declares 40 bytes of body that are no frame (review 7's d-trail-garbage-body).
	static byte[] EmptyTagChunk (string format) =>
		Chunk (format, [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, 0, 40, .. Enumerable.Repeat ((byte)0xFF, 40)]);

	static byte[] Chunk (string format, byte[] tag)
	{
		var header = new byte[8];
		(format == ".wav" ? "id3 "u8 : "ID3 "u8).CopyTo (header);
		if (format == ".wav")
			BinaryPrimitives.WriteUInt32LittleEndian (header.AsSpan (4), (uint)tag.Length);
		else
			BinaryPrimitives.WriteUInt32BigEndian (header.AsSpan (4), (uint)tag.Length);
		return [.. header, .. tag, .. (tag.Length % 2 == 1 ? new byte[1] : [])];
	}

	static void WriteSize (byte[] form, string format, uint size)
	{
		if (format == ".wav")
			BinaryPrimitives.WriteUInt32LittleEndian (form.AsSpan (4), size);
		else
			BinaryPrimitives.WriteUInt32BigEndian (form.AsSpan (4), size);
	}

	// Where the form of a RIFF or FORM file ends by its declared size.
	static int FormEnd (byte[] bytes, string format) =>
		8 + (int)(format == ".wav" ? BinaryPrimitives.ReadUInt32LittleEndian (bytes.AsSpan (4)) : BinaryPrimitives.ReadUInt32BigEndian (bytes.AsSpan (4)));

	// The sound bytes: the data chunk's or the SSND chunk's, after SSND's offset and block size.
	static byte[] SoundBytes (byte[] bytes, string format)
	{
		var at = bytes.AsSpan ().IndexOf (format == ".wav" ? "data"u8 : "SSND"u8) + 8 + (format == ".wav" ? 0 : 8);
		return bytes.AsSpan (at, bytes.Length - at).ToArray ();
	}
}
