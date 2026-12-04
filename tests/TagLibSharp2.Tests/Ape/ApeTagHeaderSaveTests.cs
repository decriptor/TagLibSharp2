// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Aac;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.WavPack;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// A save writes the APEv2 tag read from the file back with the header it was read with (#217). At the end of a
/// file the header is optional ("An APE tag at the end of a file ... must have at least a footer", APEv2
/// specification; flags bit 31, "Tag contains a header"). A tag read with one keeps it, a tag read without one
/// stays footer-only, and a save with no edit reproduces the file. Any other tag, one this library creates or
/// one parsed from other bytes and assigned, gets the carrier's default: footer-only in Monkey's Audio, WavPack
/// and Musepack, a header in raw AAC. The rows cover every carrier that renders an <see cref="ApeTag"/>, the
/// span, path and async path entry points, and no trailing data, ID3v1, or Lyrics3 v2 and ID3v1 after the tag.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public sealed class ApeTagHeaderSaveTests
{
	public enum Entry { Span, Path, PathAsync }

	public enum Trailing { None, Id3v1, Lyrics3AndId3v1 }

	/// <summary>
	/// What happens to the tag before the save. The replacements are tags other than the one read: in AAC a tag
	/// parsed from other bytes (with or without a header) is assigned; the other carriers have no setter, so the
	/// read tag is removed and a new one created.
	/// </summary>
	public enum Change { None, Edit, ReplaceWithHeaderParse, ReplaceWithFooterOnlyParse }

	public sealed record Carrier (
		string Name,
		string Extension,
		Func<byte[]> Audio,
		Func<byte[], object> ReadSpan,
		Func<object, byte[], byte[]> Render,
		Func<object, ApeTag?> Tag,
		Func<object, ApeTag> EnsureTag,
		Action<object, ApeTag> Replace,
		Func<object, string, IFileSystem, FileWriteResult> Save,
		Func<object, string, IFileSystem, Task<FileWriteResult>> SaveAsync,
		bool NewTagHeader)
	{
		public override string ToString () => Name;
	}

	static readonly Carrier MonkeysAudio = new (
		"Monkey's Audio", ".ape",
		() => TestBuilders.MonkeysAudio.CreateMinimal (),
		data => Read (MonkeysAudioFile.Read (data).File, data),
		(f, original) => ((MonkeysAudioFile)f).Render (original),
		f => ((MonkeysAudioFile)f).ApeTag,
		f => ((MonkeysAudioFile)f).EnsureApeTag (),
		(f, source) => {
			((MonkeysAudioFile)f).RemoveApeTag ();
			((MonkeysAudioFile)f).EnsureApeTag ().Title = source.Title;
		},
		(f, path, fs) => ((MonkeysAudioFile)f).SaveToFile (path, fs),
		(f, path, fs) => ((MonkeysAudioFile)f).SaveToFileAsync (path, fs),
		NewTagHeader: false);

	static readonly Carrier WavPack = new (
		"WavPack", ".wv",
		() => TestBuilders.WavPack.CreateMinimal (),
		data => Read (WavPackFile.Read (data).File, data),
		(f, original) => ((WavPackFile)f).Render (original),
		f => ((WavPackFile)f).ApeTag,
		f => ((WavPackFile)f).EnsureApeTag (),
		(f, source) => {
			((WavPackFile)f).RemoveApeTag ();
			((WavPackFile)f).EnsureApeTag ().Title = source.Title;
		},
		(f, path, fs) => ((WavPackFile)f).SaveToFile (path, fs),
		(f, path, fs) => ((WavPackFile)f).SaveToFileAsync (path, fs),
		NewTagHeader: false);

	static readonly Carrier Musepack = new (
		"Musepack", ".mpc",
		() => TestBuilders.Musepack.CreateMinimal (),
		data => Read (MusepackFile.Read (data).File, data),
		(f, original) => ((MusepackFile)f).Render (original),
		f => ((MusepackFile)f).ApeTag,
		f => ((MusepackFile)f).EnsureApeTag (),
		(f, source) => {
			((MusepackFile)f).RemoveApeTag ();
			((MusepackFile)f).EnsureApeTag ().Title = source.Title;
		},
		(f, path, fs) => ((MusepackFile)f).SaveToFile (path, fs),
		(f, path, fs) => ((MusepackFile)f).SaveToFileAsync (path, fs),
		NewTagHeader: false);

	static readonly Carrier Aac = new (
		"AAC", ".aac",
		() => AacTestBuilder.Adts (30, length: 90),
		data => Read (AacFile.Read (data).File, data),
		(f, original) => ((AacFile)f).Render (original).ToArray (),
		f => ((AacFile)f).ApeTag,
		f => ((AacFile)f).ApeTag ??= new ApeTag (),
		(f, source) => ((AacFile)f).ApeTag = source,
		(f, path, fs) => ((AacFile)f).SaveToFile (path, fs),
		(f, path, fs) => ((AacFile)f).SaveToFileAsync (path, fs),
		NewTagHeader: true);

	static readonly Carrier[] Carriers = [MonkeysAudio, WavPack, Musepack, Aac];
	static readonly bool[] Booleans = [true, false];
	static readonly Entry[] Entries = [Entry.Span, Entry.Path, Entry.PathAsync];
	static readonly Trailing[] Trailings = [Trailing.None, Trailing.Id3v1, Trailing.Lyrics3AndId3v1];
	static readonly Change[] Changes = [Change.None, Change.Edit, Change.ReplaceWithHeaderParse, Change.ReplaceWithFooterOnlyParse];

	static object Read (object? file, byte[] data) =>
		file ?? throw new AssertFailedException ($"the {data.Length}-byte fixture did not read");

	public static IEnumerable<object[]> SaveCases =>
		from carrier in Carriers
		from header in Booleans
		from trailing in Trailings
		from change in Changes
		from entry in Entries
		select new object[] { carrier, header, trailing, change, entry };

	public static IEnumerable<object[]> NewTagCases =>
		from carrier in Carriers
		from trailing in Trailings
		from entry in Entries
		select new object[] { carrier, trailing, entry };

	[TestMethod]
	[DynamicData (nameof (SaveCases))]
	public async Task Save_TagReadWithOrWithoutHeader_KeepsWhatTheFileHad (Carrier carrier, bool header, Trailing trailing, Change change, Entry entry)
	{
		var audio = carrier.Audio ();
		var after = TrailingBytes (trailing);
		var original = Concat (audio, new ApeTag { Title = "Original", Artist = "Someone" }.RenderWithOptions (header).ToArray (), after);
		Assert.AreEqual (header, HeaderOf (original, after.Length), "fixture");

		var saved = await SaveAsync (carrier, original, entry, file => {
			switch (change) {
				case Change.Edit:
					carrier.Tag (file)!.Title = "Edited title";
					break;
				case Change.ReplaceWithHeaderParse or Change.ReplaceWithFooterOnlyParse:
					carrier.Replace (file, Parsed ("Replaced", change == Change.ReplaceWithHeaderParse));
					break;
			}
		});

		CollectionAssert.AreEqual (after, saved[^after.Length..], "the data after the tag");
		CollectionAssert.AreEqual (audio, saved[..TagStart (saved, after.Length)], "the bytes in front of the one tag");
		switch (change) {
			case Change.None:
				CollectionAssert.AreEqual (original, saved, "a save with no edit must reproduce the file");
				break;
			case Change.Edit:
				Assert.AreEqual (header, HeaderOf (saved, after.Length), header ? "the APEv2 header was dropped" : "a header was added");
				Assert.AreEqual ("Edited title", carrier.Tag (carrier.ReadSpan (saved))!.Title);
				break;
			default:
				Assert.AreEqual (carrier.NewTagHeader, HeaderOf (saved, after.Length), "a tag other than the one read gets the carrier default");
				Assert.AreEqual ("Replaced", carrier.Tag (carrier.ReadSpan (saved))!.Title);
				break;
		}
	}

	[TestMethod]
	[DynamicData (nameof (NewTagCases))]
	public async Task Save_NewTag_GetsTheCarrierDefault (Carrier carrier, Trailing trailing, Entry entry)
	{
		var after = TrailingBytes (trailing);
		var original = Concat (carrier.Audio (), after);

		var saved = await SaveAsync (carrier, original, entry, file => carrier.EnsureTag (file).Title = "New");

		Assert.AreEqual (carrier.NewTagHeader, HeaderOf (saved, after.Length));
		CollectionAssert.AreEqual (after, saved[^after.Length..], "the data after the tag");
		CollectionAssert.AreEqual (original[..^after.Length], saved[..TagStart (saved, after.Length)], "the bytes in front of the tag");
		Assert.AreEqual ("New", carrier.Tag (carrier.ReadSpan (saved))!.Title);
	}

	[TestMethod]
	[DataRow (true)]
	[DataRow (false)]
	public void Render_ParsedTag_ReproducesTheTagAsRead (bool header)
	{
		var bytes = new ApeTag { Title = "Title", Album = "Album" }.RenderWithOptions (header).ToArray ();

		var parsed = ApeTag.Parse (bytes);

		Assert.IsTrue (parsed.IsSuccess, parsed.Error);
		CollectionAssert.AreEqual (bytes, parsed.Tag!.Render ().ToArray ());
	}

	[TestMethod]
	public void Render_HeaderFlagWithoutHeaderBytes_IsFooterOnly ()
	{
		// The footer claims a header, but the 32 bytes before the items are not "APETAGEX". The tag was read
		// without a header, so it is written without one.
		var bytes = new ApeTag { Title = "Title" }.RenderWithOptions (includeHeader: false).ToArray ();
		var flags = bytes.AsSpan (bytes.Length - ApeTagFooter.Size + 20);
		BinaryPrimitives.WriteUInt32LittleEndian (flags, BinaryPrimitives.ReadUInt32LittleEndian (flags) | 0x80000000);
		var data = Concat (new byte[ApeTagFooter.Size], bytes);

		var parsed = ApeTag.Parse (data);

		Assert.IsTrue (parsed.IsSuccess, parsed.Error);
		Assert.IsFalse (HeaderOf (parsed.Tag!.Render ().ToArray (), 0));
	}

	static ApeTag Parsed (string title, bool header)
	{
		var parsed = ApeTag.Parse (new ApeTag { Title = title }.RenderWithOptions (header).Span);
		Assert.IsTrue (parsed.IsSuccess, parsed.Error);
		return parsed.Tag!;
	}

	static byte[] TrailingBytes (Trailing trailing) => trailing switch {
		Trailing.Id3v1 => AacTestBuilder.Id3v1Bytes ("Back"),
		Trailing.Lyrics3AndId3v1 => Concat (AacTestBuilder.Lyrics3V2 (), AacTestBuilder.Id3v1Bytes ("Back")),
		_ => [],
	};

	static async Task<byte[]> SaveAsync (Carrier carrier, byte[] original, Entry entry, Action<object> change)
	{
		if (entry == Entry.Span) {
			var file = carrier.ReadSpan (original);
			change (file);
			return carrier.Render (file, original);
		}

		var input = "/in" + carrier.Extension;
		var output = "/out" + carrier.Extension;
		var fs = new MockFileSystem ();
		fs.AddFile (input, original);
		var read = entry == Entry.Path ? MediaFile.Read (input, fs) : await MediaFile.ReadAsync (input, fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var opened = read.File!;
		using var dispose = (IDisposable)opened;
		change (opened);
		var result = entry == Entry.Path ? carrier.Save (opened, output, fs) : await carrier.SaveAsync (opened, output, fs);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return fs.ReadAllBytes (output);
	}

	/// <summary>
	/// Whether the APEv2 tag that ends <paramref name="trailing"/> bytes before the end of the file has a header:
	/// the footer's bit 31 is set, and the 32 bytes before the items are a header (bit 29 set) that carries the
	/// footer's size and item count. A footer that sets bit 31 without those bytes fails, so the oracle also catches
	/// a flag that disagrees with the bytes.
	/// </summary>
	static bool HeaderOf (byte[] file, int trailing) => HeaderOf (file, trailing, out _);

	/// <summary>The first byte of the APEv2 tag that ends <paramref name="trailing"/> bytes before the end, its header included.</summary>
	static int TagStart (byte[] file, int trailing)
	{
		HeaderOf (file, trailing, out var start);
		return start;
	}

	static bool HeaderOf (byte[] file, int trailing, out int start)
	{
		var end = file.Length - trailing;
		var footer = ApeTagFooter.Parse (file.AsSpan (end - ApeTagFooter.Size, ApeTagFooter.Size));
		Assert.IsTrue (footer.IsSuccess, footer.Error);
		var flagged = footer.Footer!.HasHeader;
		var at = end - (int)footer.Footer.TagSize - ApeTagFooter.Size;
		var present = at >= 0 && ApeTagFooter.Parse (file.AsSpan (at, ApeTagFooter.Size)) is { IsSuccess: true } header
			&& header.Footer!.IsHeader
			&& header.Footer.TagSize == footer.Footer.TagSize
			&& header.Footer.ItemCount == footer.Footer.ItemCount;
		Assert.AreEqual (flagged, present, "the footer's has-header flag disagrees with the bytes");
		start = present ? at : at + ApeTagFooter.Size;
		return present;
	}

	static byte[] Concat (params byte[][] parts)
	{
		var result = new byte[parts.Sum (p => p.Length)];
		var offset = 0;
		foreach (var part in parts) {
			part.CopyTo (result, offset);
			offset += part.Length;
		}
		return result;
	}
}
