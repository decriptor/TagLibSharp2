// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The contracts' inputs cover the library: every format <see cref="MediaFile"/> reads has a fixture, each fixture reads
/// as the format its name says, and each has the save entries a contract needs.
/// </summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class FormatRegistryTests
{
	[TestMethod]
	public void EveryMediaFormat_HasABuiltFixture ()
	{
		var covered = FormatRegistry.Built.Select (Format).ToHashSet ();

		var missing = Enum.GetValues<MediaFormat> ().Where (format => format != MediaFormat.Unknown && !covered.Contains (format)).ToList ();

		Assert.IsEmpty (missing, "add a fixture to FormatRegistry.Built for: " + string.Join (", ", missing));
	}

	/// <summary>
	/// Every built fixture has been through the external cross-check: tools/crosscheck/fixtures.txt names it, so its
	/// findings are declared in the cross-check's allowlist. A new fixture fails here in PR CI, not in the nightly job;
	/// the cross-check itself needs the readers, so it runs locally (tools/README.md, crosscheck).
	/// </summary>
	[TestMethod]
	public void EveryBuiltFixture_IsDeclaredForTheCrossCheck ()
	{
		var declared = File.ReadAllLines (Path.Combine (Docs.DocSamples.Root, "tools", "crosscheck", "fixtures.txt"))
			.Select (line => line.Trim ()).Where (line => line.Length > 0 && !line.StartsWith ('#')).ToHashSet (StringComparer.Ordinal);

		var missing = FormatRegistry.Built.Select (fixture => fixture.Name).Where (name => !declared.Contains (name)).ToList ();
		var stale = declared.Where (name => !FormatRegistry.Built.Any (fixture => fixture.Name == name)).ToList ();

		Assert.IsEmpty (missing, "built fixtures not run through tools/crosscheck (add each to fixtures.txt after a local run): " + string.Join (", ", missing));
		Assert.IsEmpty (stale, "fixtures.txt names fixtures FormatRegistry no longer builds: " + string.Join (", ", stale));
	}

	/// <summary>
	/// A built fixture that holds media names that media as a payload, so a save that drops it fails
	/// <see cref="SavedOutput.Check"/>. Header-only streams and a Matroska file with no cluster have none.
	/// </summary>
	[TestMethod]
	public void BuiltFixtures_CarryAPayloadTheSaveMustKeep ()
	{
		var noMedia = new HashSet<string> (StringComparer.Ordinal) { "ogg.headers", "oga.headers", "mkv.bare" };
		var missing = new List<string> ();
		foreach (var fixture in FormatRegistry.Built) {
			var payload = SavedOutput.Payload (fixture.Bytes);
			if (noMedia.Contains (fixture.Name)) {
				Assert.IsNull (payload, fixture.Name);
				continue;
			}

			if (payload is null) {
				missing.Add (fixture.Name);
				continue;
			}

			var written = (byte[])fixture.Bytes.Clone ();
			var at = written.AsSpan ().IndexOf (payload);
			written.AsSpan (at, payload.Length).Clear ();
			var thrown = Assert.ThrowsExactly<SavedOutputException> (() => SavedOutput.Check (fixture.Bytes, written));
			Assert.Contains ("does not keep its payload", thrown.Message, fixture.Name);

			var (file, files) = fixture.Open (ReadEntry.PathRead);
			using (file) {
				var save = SaveEntry.All.First (entry => entry.IsOn (file.GetType ()) && entry.Target == SaveTarget.SourcePath);
				var result = save.Save (file, fixture.SourcePath, files, outputProblems: []);
				Assert.IsTrue (result is { IsSuccess: true }, fixture.Name + ": " + result?.Error);
				var saved = SavedOutput.Peek (files, save.Destination (fixture.SourcePath));
				Assert.IsNotNull (saved, fixture.Name);
				Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf (payload), fixture.Name + " dropped its payload");
			}
		}

		Assert.IsEmpty (missing, "these fixtures have media SavedOutput.Check does not look at: " + string.Join (", ", missing));
	}

	/// <summary>
	/// A corpus that is set but yields no file would leave every corpus row out and the run green on nothing (an LFS
	/// checkout of pointer files, a wrong path). The files left out are listed, so a shrinking corpus shows.
	/// </summary>
	[TestMethod]
	public void Corpus_WhenSet_YieldsFiles ()
	{
		if (string.IsNullOrWhiteSpace (Environment.GetEnvironmentVariable (Corpus.Variable)))
			Assert.Inconclusive ($"{Corpus.Variable} is not set.");

		var read = FormatRegistry.FromCorpus.Count;

		TestContext.WriteLine ($"corpus: {read} files read, {FormatRegistry.CorpusSkipped.Count} left out:\n  " + string.Join ("\n  ", FormatRegistry.CorpusSkipped));
		Assert.IsGreaterThan (0, read, $"{Corpus.Variable} is set, but no file under it reads");
	}

	public TestContext TestContext { get; set; } = null!;

	[TestMethod]
	[DataRow ("aif", ".aifc")]
	[DataRow ("m4a", ".aax")]
	[DataRow ("mpg", ".vob")]
	[DataRow ("pgm", ".pbm")]
	public void FilesUnder_ASupportedAlias_IsRead (string fixture, string extension)
	{
		var parent = Directory.CreateTempSubdirectory ("tls-corpus-").FullName;
		var path = Path.Combine (parent, "track" + extension);
		try {
			File.WriteAllBytes (path, FormatRegistry.Named (fixture).Bytes);

			var found = FormatRegistry.FilesUnder ([parent]);

			Assert.HasCount (1, found, extension + " is a name the library reads and was left out");
		} finally {
			if (Directory.Exists (parent))
				Directory.Delete (parent, recursive: true);
		}
	}

	[TestMethod]
	public void MediaExtensions_AreRecognisedByMediaFile ()
	{
		// .mov is detected by QuickTime ftyp magic rather than MediaFile's extension fallback.
		var unknown = MediaExtensions.All
			.Where (ext => !ext.Equals (".mov", StringComparison.OrdinalIgnoreCase))
			.Where (ext => MediaFile.DetectFormat ([], "track" + ext) == MediaFormat.Unknown)
			.ToList ();

		Assert.IsEmpty (unknown, "MediaExtensions lists extensions MediaFile.DetectFormat does not recognise: " + string.Join (", ", unknown));
	}

	[TestMethod]
	public void NoTagAllowlist_NamesOnlyTheFixturesThatHaveNoTag ()
	{
		var allowlist = Path.Combine (Docs.DocSamples.Root, "tools", "crosscheck", "allowlist.tsv");
		var patterns = File.ReadAllLines (allowlist)
			.Select (line => line.Split ('\t')[0])
			.Where (pattern => pattern.Length > 0 && !pattern.StartsWith ('#'))
			.ToList ();
		var named = patterns
			.Where (pattern => pattern.StartsWith ("fixture:", StringComparison.Ordinal) && pattern.EndsWith ("|*|save|notag|-", StringComparison.Ordinal) && !pattern["fixture:".Length..^"|*|save|notag|-".Length].Contains ('*', StringComparison.Ordinal))
			.Select (pattern => pattern["fixture:".Length..^"|*|save|notag|-".Length])
			.ToHashSet (StringComparer.Ordinal);

		var tagless = new List<string> ();
		var tagged = new List<string> ();
		foreach (var fixture in FormatRegistry.Built) {
			var read = MediaFile.ReadFromData (fixture.Bytes, fixture.SourcePath);
			using (read.File as IDisposable) {
				var tag = read.File is IMediaFile file ? file.Tag : null;
				(tag is null ? tagless : tagged).Add (fixture.Name);
			}
		}

		// The edits are the ones edits.cs makes, read from its table, so an edit added there is checked here.
		var edits = EditNames (File.ReadAllText (Path.Combine (Docs.DocSamples.Root, "tools", "crosscheck", "edits.cs")));
		Assert.AreEqual ("title, artist, album, track, unicode, clear, second", string.Join (", ", edits), "the edits of tools/crosscheck/edits.cs");

		var missing = tagless.Where (name => !named.Contains (name)).ToList ();
		var extra = named.Where (name => !tagless.Contains (name)).ToList ();
		foreach (var pattern in patterns)
			foreach (var name in tagged)
				foreach (var edit in edits)
					if (CrossCheck.MatchesGlob ("fixture:" + name + "|" + edit + "|save|notag|-", pattern))
						extra.Add (pattern + " matches " + name + " " + edit);
		Assert.IsEmpty (missing, "fixtures with no tag are not allowlisted: " + string.Join (", ", missing));
		Assert.IsEmpty (extra, "allowlist names a fixture that has a tag, or a wildcard: " + string.Join (", ", extra));
	}

	// The name of every element of the edits table in edits.cs: each element is a parenthesised tuple at the top level
	// of the table's braces, and its name is the string it opens with. An element that does not open with a string
	// fails, so no edit is passed over, whatever its name or the rest of it looks like.
	static List<string> EditNames (string source)
	{
		var table = source.IndexOf ("var edits = new (", StringComparison.Ordinal);
		Assert.IsGreaterThanOrEqualTo (0, table, "edits.cs has no edits table");
		var at = source.IndexOf ("[] {", table, StringComparison.Ordinal);
		Assert.IsGreaterThanOrEqualTo (0, at, "the edits table has no initializer");
		var names = new List<string> ();
		var depth = 0;
		for (at += 4; at < source.Length && depth >= 0; at++) {
			var c = source[at];
			if (c == '"') {
				// A string literal: to its closing quote, past any escaped character.
				for (at++; at < source.Length && source[at] != '"'; at++)
					if (source[at] == '\\')
						at++;
			} else if (c is '(' or '[' or '{') {
				if (c == '(' && depth == 0) {
					var name = System.Text.RegularExpressions.Regex.Match (source[at..], "^\\(\\s*\"([^\"]*)\"");
					Assert.IsTrue (name.Success, "an element of the edits table does not open with its name: " + source[at..Math.Min (source.Length, at + 40)]);
					names.Add (name.Groups[1].Value);
				}
				depth++;
			} else if (c is ')' or ']' or '}')
				depth--;
		}

		Assert.AreEqual (-1, depth, "the edits table is not closed");
		return names;
	}

	[TestMethod]
	public void Paths_RepeatedFile_KeepsANameForEveryInput ()
	{
		var parent = Directory.CreateTempSubdirectory ("tls-corpus-").FullName;
		var nested = Path.Combine (parent, "music");
		var file = Path.Combine (nested, "album", "t.mp3");
		try {
			Directory.CreateDirectory (Path.GetDirectoryName (file)!);
			File.WriteAllBytes (file, []);

			var names = CorpusNames.Paths ([(parent, file), (nested, file)]);

			Assert.HasCount (2, names);
			Assert.AreEqual (names[0], names[1]);
		} finally {
			if (Directory.Exists (parent))
				Directory.Delete (parent, recursive: true);
		}
	}

	[TestMethod]
	public void Paths_APrefixThatLandsOnTheSameRoot_KeepsEachFile ()
	{
		var parent = Directory.CreateTempSubdirectory ("tls-corpus-").FullName;
		var left = Path.Combine (parent, "a", "music");
		var right = Path.Combine (parent, "b", "music");
		var shallow = Path.Combine (left, "t.mp3");
		var deep = Path.Combine (left, "a", "music", "t.mp3");
		var other = Path.Combine (right, "t.mp3");
		try {
			Directory.CreateDirectory (Path.GetDirectoryName (deep)!);
			Directory.CreateDirectory (right);
			File.WriteAllBytes (shallow, []);
			File.WriteAllBytes (deep, []);
			File.WriteAllBytes (other, []);

			var names = CorpusNames.Paths ([(left, shallow), (left, deep), (right, other)]);

			Assert.HasCount (3, names);
			Assert.AreEqual (3, names.Distinct (StringComparer.Ordinal).Count (), string.Join (", ", names));
		} finally {
			if (Directory.Exists (parent))
				Directory.Delete (parent, recursive: true);
		}
	}

	[TestMethod]
	public void FilesUnder_APrefixThatLandsOnTheSameRoot_KeepsEachFile ()
	{
		var bytes = FormatRegistry.Named ("mp3.v1").Bytes;
		var parent = Directory.CreateTempSubdirectory ("tls-corpus-").FullName;
		var left = Path.Combine (parent, "a", "music");
		var right = Path.Combine (parent, "b", "music");
		try {
			Directory.CreateDirectory (Path.Combine (left, "a", "music"));
			Directory.CreateDirectory (right);
			File.WriteAllBytes (Path.Combine (left, "t.mp3"), bytes);
			File.WriteAllBytes (Path.Combine (left, "a", "music", "t.mp3"), bytes);
			File.WriteAllBytes (Path.Combine (right, "t.mp3"), bytes);

			var found = FormatRegistry.FilesUnder ([left, right]);

			Assert.HasCount (3, found, string.Join (", ", found.Select (fixture => fixture.Name)));
		} finally {
			if (Directory.Exists (parent))
				Directory.Delete (parent, recursive: true);
		}
	}

	[TestMethod]
	public void Paths_RootPrefix_DoesNotCollideWithAnotherRelativePath ()
	{
		var parent = Directory.CreateTempSubdirectory ("tls-corpus-").FullName;
		var left = Path.Combine (parent, "r1", "music");
		var right = Path.Combine (parent, "r2", "music");
		var other = Path.Combine (parent, "other");
		var shared = "album/t.mp3";
		var leftFile = Path.Combine (left, shared);
		var rightFile = Path.Combine (right, shared);
		var third = Path.Combine (other, "r1", "music", shared);
		try {
			Directory.CreateDirectory (Path.GetDirectoryName (leftFile)!);
			Directory.CreateDirectory (Path.GetDirectoryName (rightFile)!);
			Directory.CreateDirectory (Path.GetDirectoryName (third)!);
			File.WriteAllBytes (leftFile, []);
			File.WriteAllBytes (rightFile, []);
			File.WriteAllBytes (third, []);

			var names = CorpusNames.Paths ([(left, leftFile), (right, rightFile), (other, third)]);

			Assert.HasCount (3, names);
			Assert.AreEqual (3, names.Distinct (StringComparer.Ordinal).Count ());
		} finally {
			if (Directory.Exists (parent))
				Directory.Delete (parent, recursive: true);
		}
	}

	[TestMethod]
	public void FilesUnder_FileReachedThroughAParentAndAChild_IsOneFixture ()
	{
		var bytes = FormatRegistry.Named ("mp3.v1").Bytes;
		var parent = Directory.CreateTempSubdirectory ("tls-corpus-").FullName;
		var nested = Path.Combine (parent, "music");
		var file = Path.Combine (nested, "album", "t.mp3");
		try {
			Directory.CreateDirectory (Path.GetDirectoryName (file)!);
			File.WriteAllBytes (file, bytes);

			var found = FormatRegistry.FilesUnder ([parent, nested]);

			Assert.HasCount (1, found);
			Assert.AreEqual ("corpus:music/album/t.mp3", found[0].Name);
		} finally {
			if (Directory.Exists (parent))
				Directory.Delete (parent, recursive: true);
		}
	}

	[TestMethod]
	public void FilesUnder_SameRelativePathInTwoRoots_KeepsEachFile ()
	{
		var bytes = FormatRegistry.Named ("mp3.v1").Bytes;
		var parent = Directory.CreateTempSubdirectory ("tls-corpus-").FullName;
		var left = Path.Combine (parent, "a", "music");
		var right = Path.Combine (parent, "b", "music");
		try {
			Directory.CreateDirectory (Path.Combine (left, "album"));
			Directory.CreateDirectory (Path.Combine (right, "album"));
			File.WriteAllBytes (Path.Combine (left, "album", "t.mp3"), bytes);
			File.WriteAllBytes (Path.Combine (right, "album", "t.mp3"), bytes);

			var one = FormatRegistry.FilesUnder ([left]);
			Assert.HasCount (1, one);
			Assert.AreEqual ("corpus:album/t.mp3", one[0].Name);

			var both = FormatRegistry.FilesUnder ([left, right]);
			Assert.HasCount (2, both);
			Assert.AreNotEqual (both[0].Name, both[1].Name);
			Assert.StartsWith ("corpus:", both[0].Name);
			Assert.StartsWith ("corpus:", both[1].Name);
			Assert.EndsWith ("album/t.mp3", both[0].Name);
			Assert.EndsWith ("album/t.mp3", both[1].Name);
		} finally {
			if (Directory.Exists (parent))
				Directory.Delete (parent, recursive: true);
		}
	}

	[TestMethod]
	public void FixtureNames_AreUnique ()
	{
		var duplicates = FormatRegistry.All.GroupBy (fixture => fixture.Name).Where (group => group.Count () > 1).Select (group => group.Key).ToList ();

		Assert.IsEmpty (duplicates, string.Join (", ", duplicates));
	}

	/// <summary>
	/// Every read entry reads the fixture, and reads the same file: the tag and the audio properties a path read reports
	/// are what every other entry that loads the pictures reports, and what a path read that leaves them out reports is
	/// what every other such entry reports. What a read without pictures leaves out of a whole read is
	/// <see cref="TagLibSharp2.Tests.Core.SkipPicturesPropertyTests"/>.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (ContractRows.Fixtures), typeof (ContractRows))]
	public void Fixture_ReadsTheSameOnEveryEntry (string fixtureName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		Assert.IsNotNull (fixture.FileType, $"{fixtureName} does not read");

		// Each reference is read and described once: a description holds every picture's bytes as text.
		var whole = Describe (fixture, ReadEntry.PathRead);
		var withoutPictures = Describe (fixture, ReadEntry.SkipPath);
		var problems = new List<string> ();
		foreach (var entry in ReadEntry.All) {
			var reference = entry.SkipsPictures ? ReadEntry.SkipPath : ReadEntry.PathRead;
			var expected = entry.SkipsPictures ? withoutPictures : whole;
			var actual = entry == reference ? expected : Describe (fixture, entry);
			if (actual is null)
				problems.Add ($"{entry}: does not read");
			else if (expected is not null && actual != expected)
				problems.Add ($"{entry}: differs from the {reference} read {Facts.FirstDifference (expected, actual).Replace ("\n", " /", StringComparison.Ordinal)}");
		}

		ContractRows.AssertNone (problems, fixtureName);
	}

	// The tag and the audio properties a read on entry reports, or null when it fails.
	internal static string? Describe (ContractFixture fixture, ReadEntry entry)
	{
		var (file, _) = entry.Read (fixture.Bytes, fixture.SourcePath, fixture.NewFileSystem (), fixture.FileType!);
		if (file is null)
			return null;
		using (file)
			return "tag " + Facts.Of (file.Tag, withoutPictures: false) + "\naudio " + Facts.Of (file.AudioProperties, withoutPictures: false);
	}

	// The save entries a format lacks, and why. A format that loses an entry fails here rather than leaving the contracts
	// with fewer rows; one that gains an entry fails until its line here goes, so the contracts start running it.
	static readonly Dictionary<Type, (string[] Missing, string Why)> AbsentByDesign = new () {
		[typeof (TagLibSharp2.Riff.WavFile)] = (["span", "span-async"], "a WAV save streams the sound from the source and takes no span"),
		[typeof (TagLibSharp2.Aiff.AiffFile)] = (["span", "span-async"], "an AIFF save streams the sound from the source and takes no span"),
		[typeof (TagLibSharp2.Image.StillImageFile)] = (["span", "span-async"], "an image object holds its whole file, so a save needs no source bytes"),
	};

	[TestMethod]
	public void EveryFormat_HasEverySaveEntry_OrSaysWhyNot ()
	{
		var problems = new List<string> ();
		foreach (var type in FormatRegistry.Built.Select (fixture => fixture.FileType!).Distinct ()) {
			var missing = SaveEntry.All.Where (entry => !entry.IsOn (type)).Select (entry => entry.Name).ToArray ();
			var declared = AbsentByDesign.TryGetValue (type, out var absent) ? absent.Missing : [];
			if (!missing.SequenceEqual (declared))
				problems.Add ($"{type.Name}: missing [{string.Join (", ", missing)}], declared absent [{string.Join (", ", declared)}]");
		}

		ContractRows.AssertNone (problems, "save entries");
	}

	/// <summary>
	/// The built fixtures whose no-edit save (a path read saved to another path) is not their own bytes, each with why.
	/// Every other built fixture's no-edit save is byte for byte its input (rule 5 of the implementation guide).
	/// </summary>
	static readonly Dictionary<string, string> NotIdentity = new () {
		["flac"] = "a FLAC save rewrites the metadata with a 4,096-byte PADDING block last, for later edits in place",
		["flac.bare"] = "a FLAC save rewrites the metadata with a 4,096-byte PADDING block last, for later edits in place",
		["flac.picture"] = "a FLAC save rewrites the metadata with a 4,096-byte PADDING block last, for later edits in place",
		["dsf"] = "a DSF save renders its ID3v2 tag with the library's default 1,024 bytes of padding",
		["ogg"] = "an Ogg Vorbis save lays the comment and setup headers out on one page",
		["ogg.empty"] = "an Ogg Vorbis save lays the comment and setup headers out on one page",
		["ogg.headers"] = "an Ogg Vorbis save lays the comment and setup headers out on one page",
	};

	public static IEnumerable<object[]> BuiltWithAType () =>
		FormatRegistry.Built.Where (fixture => fixture.FileType is not null).Select (fixture => new object[] { fixture.Name });

	[ContractTestMethod]
	[DynamicData (nameof (BuiltWithAType))]
	public void NoEditSave_WritesTheFixturesBytes_OrSaysWhyNot (string fixtureName)
	{
		var fixture = FormatRegistry.Named (fixtureName);

		var (result, written) = fixture.SaveElsewhere (_ => { });

		Assert.IsTrue (result.IsSuccess, $"{fixtureName} does not save: {result.Error}");
		var identity = written.AsSpan ().SequenceEqual (fixture.Bytes);
		if (NotIdentity.TryGetValue (fixtureName, out var why))
			Assert.IsFalse (identity, $"{fixtureName}'s no-edit save now writes its bytes; remove its line ({why})");
		else
			Assert.IsTrue (identity, $"{fixtureName}'s no-edit save wrote {ContractRows.Label (written)}, not its own {ContractRows.Label (fixture.Bytes)}");
	}

	[TestMethod]
	public void NotIdentity_NamesBuiltFixtures () =>
		CollectionAssert.IsSubsetOf (NotIdentity.Keys.ToList (), FormatRegistry.Built.Select (fixture => fixture.Name).ToList ());

	// m4a.faststart is what its comment says: the moov before the mdat, the mdat last, and an stco (ISO/IEC 14496-12
	// §8.7.5: version and flags, an entry count, then 32-bit file offsets) of two entries that name the two halves of
	// the sound.
	[TestMethod]
	public void FastStartFixture_HasItsMoovFirst_AndChunkOffsetsThatNameItsSound ()
	{
		var file = FormatRegistry.Named ("m4a.faststart").Bytes;
		var sound = Core.SpanSaveKit.Sound (256);
		var moov = file.AsSpan ().IndexOf ("moov"u8);
		var mdat = file.AsSpan ().IndexOf ("mdat"u8);
		var stco = file.AsSpan ().IndexOf ("stco"u8);

		Assert.IsGreaterThanOrEqualTo (0, moov, "the fixture has a moov box");
		Assert.IsGreaterThanOrEqualTo (0, mdat, "the fixture has an mdat box");
		Assert.IsLessThan (mdat, moov, "the moov comes before the mdat");
		Assert.AreEqual (file.Length, mdat + 4 + sound.Length, "the mdat's sound ends the file");
		Assert.AreEqual (1, Bytes.Count (file, "stco"u8), "one stco box");
		Assert.AreEqual (2u, BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (stco + 8)), "the stco's entry count");
		var first = (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (stco + 12));
		var second = (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (stco + 16));
		Assert.AreEqual (mdat + 4, first, "the first chunk is the mdat's first byte");
		Assert.AreEqual (first + 128, second, "the second chunk is 128 bytes on");
		CollectionAssert.AreEqual (sound, file.AsSpan (first, 256).ToArray (), "the two chunks are the sound");
	}

	static MediaFormat Format (ContractFixture fixture)
	{
		var read = MediaFile.ReadFromData (fixture.Bytes, fixture.SourcePath);
		using (read.File as IDisposable)
			return read.IsSuccess ? read.Format : MediaFormat.Unknown;
	}
}
