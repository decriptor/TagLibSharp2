// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Security.Cryptography;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.WavPack;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// What a save of a Monkey's Audio, WavPack or Musepack file writes for its APE tag (<c>ApeTag.HeaderForSave</c>, #239),
/// as a matrix: each format × every save entry the Kit runs (<see cref="SaveEntry.All"/>) after every read that lets it
/// write × the tag the file held (none; with a header; footer-only; APEv1) × what follows the tag (nothing; ID3v1;
/// Lyrics3 v2 and ID3v1) × the change made.
/// <list type="bullet">
/// <item>A tag the file did not hold is written with a header and a footer.</item>
/// <item>A tag the file held keeps its layout: no edit reproduces the file, and an edit neither adds nor drops a header.
/// An APEv1 tag (version 1000, which has no header) stays footer-only. Every save writes it as version 2000, a save
/// with no edit included, so that one save does not reproduce the file: the library keeps no version, on main as
/// here, and #239 does not decide it.</item>
/// <item>A tag left with no item is not written: no header and no footer remain (#258).</item>
/// </list>
/// The expected bytes are built here from the APEv2 specification (wiki.hydrogenaud.io, "APEv2 specification", "APE Tags
/// Header" and "APE Tag Flags"): header and footer are "APETAGEX", the version, the tag size (the items and the footer,
/// not the header), the item count, the flags and 8 zero bytes; flags bit 31 says the tag contains a header and is set
/// in both blocks, and bit 29 says the block is the header.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public sealed class ApeTagLayoutMatrixTests
{
	const int BlockSize = 32;
	const uint ContainsHeader = 0x80000000;
	const uint IsTheHeader = 0x20000000;

	/// <summary>The APE tag the file holds before the save.</summary>
	public enum Stored { None, Header, FooterOnly, ApeV1 }

	/// <summary>What follows the APE tag.</summary>
	public enum Trailing { None, Id3v1, Lyrics3AndId3v1 }

	/// <summary>
	/// What is done before the save: nothing; a title set on the stored tag (<c>EnsureApeTag</c>); a title set through
	/// <see cref="IMediaFile.Tag"/>; every item cleared; the stored tag removed and a title set on a new one.
	/// </summary>
	public enum Change { None, Edit, ViewEdit, Clear, NewTag }

	sealed record Carrier (
		string Extension,
		Type Type,
		Func<byte[]> Audio,
		Func<byte[], IMediaFile?> ReadSpan,
		Func<IMediaFile, ApeTag?> Tag,
		Func<IMediaFile, ApeTag> Ensure,
		Action<IMediaFile> Remove);

	/// <summary>The tag a save must write: its items, layout and version, or null for no tag.</summary>
	sealed record Layout ((string Key, string Value)[] Items, bool Header, uint Version = 2000)
	{
		public byte[] ItemBytes => [.. Items.SelectMany (item => TestBuilders.Ape.CreateItem (item.Key, item.Value))];

		public uint Size => (uint)(ItemBytes.Length + BlockSize);

		public byte[] Bytes => TestBuilders.Ape.CreateFramedTag (
			[.. Items.Select (item => TestBuilders.Ape.CreateItem (item.Key, item.Value))],
			Header ? ContainsHeader | IsTheHeader : null,
			Header ? ContainsHeader : 0,
			Version);
	}

	static readonly Dictionary<string, Carrier> Carriers = new () {
		["ape"] = new (".ape", typeof (MonkeysAudioFile), () => TestBuilders.MonkeysAudio.CreateMinimal (), data => MonkeysAudioFile.Read (data).File,
			f => ((MonkeysAudioFile)f).ApeTag, f => ((MonkeysAudioFile)f).EnsureApeTag (), f => ((MonkeysAudioFile)f).RemoveApeTag ()),
		["wv"] = new (".wv", typeof (WavPackFile), () => TestBuilders.WavPack.CreateMinimal (), data => WavPackFile.Read (data).File,
			f => ((WavPackFile)f).ApeTag, f => ((WavPackFile)f).EnsureApeTag (), f => ((WavPackFile)f).RemoveApeTag ()),
		["mpc"] = new (".mpc", typeof (MusepackFile), () => TestBuilders.Musepack.CreateMinimal (), data => MusepackFile.Read (data).File,
			f => ((MusepackFile)f).ApeTag, f => ((MusepackFile)f).EnsureApeTag (), f => ((MusepackFile)f).RemoveApeTag ()),
	};

	static readonly (string, string)[] StoredItems = [("Title", "Original"), ("Artist", "Someone")];

	// The same length as "Original", so an edit of a stored tag keeps the file's length.
	const string NewTitle = "Modified";

	static readonly Stored[] Stores = [Stored.None, Stored.Header, Stored.FooterOnly, Stored.ApeV1];
	static readonly Trailing[] Trailings = [Trailing.None, Trailing.Id3v1, Trailing.Lyrics3AndId3v1];
	static readonly Change[] Changes = [Change.None, Change.Edit, Change.ViewEdit, Change.Clear, Change.NewTag];

	public static IEnumerable<object[]> SaveRows =>
		from carrier in Carriers
		from stored in Stores
		from trailing in Trailings
		from change in Changes
		from save in SaveEntry.All
		where save.IsOn (carrier.Value.Type)
		select new object[] { carrier.Key, stored, trailing, change, save.Name };

	/// <summary>The tag the file holds: null for none.</summary>
	static Layout? StoredLayout (Stored stored) => stored switch {
		Stored.Header => new (StoredItems, Header: true),
		Stored.FooterOnly => new (StoredItems, Header: false),
		Stored.ApeV1 => new (StoredItems, Header: false, Version: 1000),
		_ => null,
	};

	/// <summary>The rule under test: the tag a save writes for a file that held <paramref name="stored"/>, after <paramref name="change"/>.</summary>
	static Layout? Expected (Stored stored, Change change) => change switch {
		Change.None => StoredLayout (stored) is { } held ? held with { Version = 2000 } : null,
		Change.Clear => null,
		Change.NewTag => new ([("Title", NewTitle)], Header: true),
		_ => stored == Stored.None
			? new ([("Title", NewTitle)], Header: true)
			: new ([("Title", NewTitle), StoredItems[1]], Header: stored == Stored.Header),
	};

	static void Apply (Carrier carrier, IMediaFile file, Change change)
	{
		switch (change) {
			case Change.Edit:
				carrier.Ensure (file).Title = NewTitle;
				break;
			case Change.ViewEdit:
				file.Tag!.Title = NewTitle;
				break;
			case Change.Clear:
				carrier.Ensure (file).Clear ();
				break;
			case Change.NewTag:
				carrier.Remove (file);
				carrier.Ensure (file).Title = NewTitle;
				break;
		}
	}

	[TestMethod]
	[DynamicData (nameof (SaveRows))]
	public void Save_WritesTheLayoutTheRuleGives_AfterEveryReadThatWrites (string format, Stored stored, Trailing trailing, Change change, string saveName)
	{
		var carrier = Carriers[format];
		var save = SaveEntry.Named (saveName);
		var audio = carrier.Audio ();
		var after = TrailingBytes (trailing);
		var original = Nesting.Concat (audio, StoredLayout (stored)?.Bytes ?? [], after);
		var fixture = new ContractFixture ($"{format}.{stored}.{trailing}", carrier.Extension, () => original);
		var expected = Expected (stored, change);
		var reads = ContractRows.ReadsThatWrite (save, carrier.Type);
		Assert.IsNotEmpty (reads, "no read lets this entry write");

		var problems = new List<string> ();
		foreach (var read in reads) {
			try {
				var (file, files) = fixture.Open (read);
				byte[] saved;
				using (file) {
					Apply (carrier, file, change);
					var result = save.Save (file, fixture.SourcePath, files, checkOutput: KitChecks (trailing))!.Value;
					Assert.IsTrue (result.IsSuccess, result.Error);
					saved = files.ReadAllBytes (save.Destination (fixture.SourcePath));
					if (save.Target == SaveTarget.OtherPath)
						CollectionAssert.AreEqual (original, files.ReadAllBytes (fixture.SourcePath), "the source changed");
				}

				AssertFile (saved, audio, expected, after);
				if (change == Change.None && stored != Stored.ApeV1)
					CollectionAssert.AreEqual (original, saved, "a save with no edit must reproduce the file");
				AssertReadsBack (carrier, saved, expected);
			} catch (UnitTestAssertException ex) {
				problems.Add ($"read on {read}: {ex.Message}");
			}
		}

		ContractRows.AssertNone (problems, $"{format}, {stored} tag, {trailing} after it, {change}, saved on {saveName}");
	}

	public static IEnumerable<object[]> Formats => Carriers.Keys.Select (name => new object[] { name });

	// The matrix cannot shrink unseen: seven save entries, and the 42 read and save pairs that write (a save over the
	// source after the 4 reads that have one; a path save after those and after a data or non-seekable read; a save
	// from the source's bytes after all 8).
	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void Matrix_RunsEverySaveEntryAfterEveryReadThatWrites (string format)
	{
		var type = Carriers[format].Type;
		var saves = SaveEntry.All.Where (save => save.IsOn (type)).ToList ();

		Assert.HasCount (7, saves);
		Assert.AreEqual (42, saves.Sum (save => ContractRows.ReadsThatWrite (save, type).Count));
		Assert.AreEqual (7 * Stores.Length * Trailings.Length * Changes.Length, SaveRows.Count (row => (string)row[0] == format));
	}

	public enum Reader { SameObject, FreshRead }

	public static IEnumerable<object[]> SequenceRows =>
		from carrier in Carriers
		from stored in Stores
		from trailing in Trailings
		from save in SaveEntry.All
		where save.IsOn (carrier.Value.Type) && save.Target != SaveTarget.OtherPath
		from reader in new[] { Reader.SameObject, Reader.FreshRead }
		select new object[] { carrier.Key, stored, trailing, save.Name, reader };

	/// <summary>
	/// The read side takes what the save wrote: three saves over the source, each after a title of the same length, by
	/// one object or by a fresh read of the file the save before wrote. Every save leaves the audio, one tag with the
	/// layout of the first save (one header and one footer, or one footer), and what followed the tag, so the file's
	/// length does not change after the first save.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (SequenceRows))]
	public void SaveEditSave_KeepsOneTagOfTheSameLayoutAndLength (string format, Stored stored, Trailing trailing, string saveName, Reader reader)
	{
		var carrier = Carriers[format];
		var save = SaveEntry.Named (saveName);
		var audio = carrier.Audio ();
		var after = TrailingBytes (trailing);
		var original = Nesting.Concat (audio, StoredLayout (stored)?.Bytes ?? [], after);
		var fixture = new ContractFixture ($"{format}.{stored}.{trailing}", carrier.Extension, () => original);
		var files = fixture.NewFileSystem ();
		var file = fixture.Open (ReadEntry.PathRead, files);
		int? length = null;

		try {
			for (var round = 1; round <= 3; round++) {
				var title = "Round 0" + round;
				carrier.Ensure (file).Title = title;
				var result = save.Save (file, fixture.SourcePath, files, checkOutput: KitChecks (trailing))!.Value;
				Assert.IsTrue (result.IsSuccess, $"round {round}: {result.Error}");

				var saved = files.ReadAllBytes (fixture.SourcePath);
				(string, string)[] items = stored == Stored.None ? [("Title", title)] : [("Title", title), StoredItems[1]];
				var expected = new Layout (items, Header: stored is Stored.None or Stored.Header);
				AssertFile (saved, audio, expected, after, $"round {round}: ");
				AssertReadsBack (carrier, saved, expected);
				length ??= saved.Length;
				Assert.AreEqual (length, saved.Length, $"round {round}: the file's length changed");

				if (reader == Reader.FreshRead) {
					file.Dispose ();
					var read = MediaFile.Read (fixture.SourcePath, files);
					Assert.IsTrue (read.IsSuccess, read.Error);
					file = (IMediaFile)read.File!;
				}
			}
		} finally {
			file.Dispose ();
		}
	}

	// Without the Lyrics3 rows: the harness holds every save to SavedOutput.Check (see KitChecks).
	public static IEnumerable<object[]> RandomSequenceRows =>
		from carrier in Carriers.Keys
		from stored in Stores
		from trailing in Trailings
		where KitChecks (trailing)
		select new object[] { carrier, stored, trailing };

	/// <summary>
	/// The Kit's random sequences (<see cref="SaveSequence"/>) over every stored layout: one object edited and saved
	/// again and again on random entries writes, each time, what a fresh read of the file given the same edits writes.
	/// A header left behind or written twice by a later save would differ from the fresh read's file.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (RandomSequenceRows))]
	public void RandomSaveSequence_WritesWhatAFreshReadWrites (string format, Stored stored, Trailing trailing)
	{
		var carrier = Carriers[format];
		var original = Nesting.Concat (carrier.Audio (), StoredLayout (stored)?.Bytes ?? [], TrailingBytes (trailing));
		var fixture = new ContractFixture ($"{format}.{stored}.{trailing}", carrier.Extension, () => original);

		for (var seed = 1; seed <= 6; seed++) {
			var report = SaveSequence.Run (fixture, seed, steps: 10);

			Assert.IsNull (report.Problem, report.ToString ());
		}
	}

	public static IEnumerable<object[]> HostileRows =>
		from carrier in Carriers.Keys
		from trailing in Trailings
		select new object[] { carrier, trailing };

	/// <summary>
	/// Every truncation and every one-byte change of a file that holds the tag a save now creates, a header and a
	/// footer: no read throws, and <see cref="MediaFile"/>'s stream, path and data reads, with and without the pictures,
	/// and the format's own span and path reads all read the same thing.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (HostileRows))]
	[Timeout (300_000)]
	public void Read_OfCutOrChangedNewTag_DoesNotThrowAndEveryEntryAgrees (string format, Trailing trailing)
	{
		var carrier = Carriers[format];
		var original = Nesting.Concat (carrier.Audio (), TrailingBytes (trailing));
		var fixture = new ContractFixture (format, carrier.Extension, () => original);
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		using (file) {
			var tag = carrier.Ensure (file);
			tag.Title = NewTitle;
			tag.Artist = "Someone";
			Assert.IsTrue (SaveEntry.InPlace.Save (file, fixture.SourcePath, files, checkOutput: KitChecks (trailing))!.Value.IsSuccess);
		}
		var saved = files.ReadAllBytes (fixture.SourcePath);
		Assert.AreEqual (2, Bytes.Count (saved, "APETAGEX"u8), "the fixture is a tag with a header and a footer");

		void Read (byte[] bytes)
		{
			var reads = EntryAgreement.ReadEverywhere (
				bytes,
				"song" + carrier.Extension,
				carrier.ReadSpan,
				(path, fs) => ReadEntry.FormatPath.Read (bytes, path, fs, carrier.Type).File);
			Assert.IsFalse (reads.Any (read => read.Contains ("THREW", StringComparison.Ordinal)), string.Join (" | ", reads));
			EntryAgreement.AssertAgree (reads, format);
		}

		Hostile.EveryTruncation (saved, Read);
		Hostile.ByteFlips (saved, Read);
	}

	// Whether a save is also held to the Kit's own check of a saved file (SavedOutput.Check). That check takes a
	// Lyrics3 block for part of the audio, and an APE tag belongs in front of the block, so it reports a lost payload
	// for every save that writes or changes one. Those rows are held to the whole expected file here instead.
	static bool KitChecks (Trailing trailing) => trailing != Trailing.Lyrics3AndId3v1;

	static byte[] TrailingBytes (Trailing trailing) => trailing switch {
		Trailing.Id3v1 => TestBuilders.Id3v1.CreateTag ("Back"),
		Trailing.Lyrics3AndId3v1 => Nesting.Concat (TestBuilders.Lyrics3.CreateV2WithLyrics ("la la la"), TestBuilders.Id3v1.CreateTag ("Back")),
		_ => [],
	};

	/// <summary>
	/// The saved file is the audio, the tag <paramref name="expected"/> (null for none) and what followed the tag, and
	/// nothing else. The 32-byte blocks are checked field by field first, so a failure names the field.
	/// </summary>
	static void AssertFile (byte[] saved, byte[] audio, Layout? expected, byte[] after, string label = "")
	{
		var tagLength = expected is null ? 0 : (int)expected.Size + (expected.Header ? BlockSize : 0);
		Assert.AreEqual (audio.Length + tagLength + after.Length, saved.Length, label + "the file's length");
		Assert.AreEqual (expected is null ? 0 : expected.Header ? 2 : 1, Bytes.Count (saved, "APETAGEX"u8), label + "header and footer blocks in the file");
		Assert.AreEqual (
			Convert.ToHexString (SHA256.HashData (audio)),
			Convert.ToHexString (SHA256.HashData (saved.AsSpan (0, audio.Length))),
			label + "the audio in front of the tag");
		CollectionAssert.AreEqual (after, saved[^after.Length..], label + "what follows the tag");

		if (expected is not null) {
			var tagEnd = saved.Length - after.Length;
			AssertBlock (saved.AsSpan (tagEnd - BlockSize, BlockSize), expected, expected.Header ? ContainsHeader : 0, label + "footer");
			if (expected.Header)
				AssertBlock (saved.AsSpan (audio.Length, BlockSize), expected, ContainsHeader | IsTheHeader, label + "header");
			CollectionAssert.AreEqual (expected.ItemBytes, saved[(tagEnd - (int)expected.Size)..(tagEnd - BlockSize)], label + "the items");
		}

		CollectionAssert.AreEqual (Nesting.Concat (audio, expected?.Bytes ?? [], after), saved, label + "the whole file");
	}

	static void AssertBlock (ReadOnlySpan<byte> block, Layout expected, uint flags, string what)
	{
		Assert.IsTrue (block[..8].SequenceEqual ("APETAGEX"u8), what + ": preamble");
		Assert.AreEqual (expected.Version, BinaryPrimitives.ReadUInt32LittleEndian (block[8..]), what + ": version");
		Assert.AreEqual (expected.Size, BinaryPrimitives.ReadUInt32LittleEndian (block[12..]), what + ": tag size (the items and the footer, not the header)");
		Assert.AreEqual ((uint)expected.Items.Length, BinaryPrimitives.ReadUInt32LittleEndian (block[16..]), what + ": item count");
		Assert.AreEqual (flags, BinaryPrimitives.ReadUInt32LittleEndian (block[20..]), what + ": flags");
		Assert.IsTrue (block[24..].SequenceEqual (new byte[8]), what + ": reserved bytes");
	}

	/// <summary>Every read entry reads the tag <paramref name="expected"/> from <paramref name="saved"/>: its title and artist, or no APE tag.</summary>
	static void AssertReadsBack (Carrier carrier, byte[] saved, Layout? expected)
	{
		var path = "/saved" + carrier.Extension;
		var items = expected?.Items.ToDictionary (item => item.Key, item => item.Value);
		foreach (var entry in ReadEntry.All) {
			var files = new MockFileSystem ();
			files.AddFile (path, saved);
			var (file, error) = entry.Read (saved, path, files, carrier.Type);
			Assert.IsNotNull (file, $"the saved file does not read on {entry}: {error}");
			using (file) {
				Assert.AreEqual (carrier.Type, file.GetType (), $"read on {entry}");
				var tag = carrier.Tag (file);
				Assert.AreEqual (expected is null, tag is null, $"read on {entry}: an APE tag");
				Assert.AreEqual (items?.GetValueOrDefault ("Title"), tag?.Title, $"read on {entry}: title");
				Assert.AreEqual (items?.GetValueOrDefault ("Artist"), tag?.Artist, $"read on {entry}: artist");
				Assert.AreEqual (expected?.Items.Length ?? 0, tag?.ItemCount ?? 0, $"read on {entry}: item count");
			}
		}
	}
}
