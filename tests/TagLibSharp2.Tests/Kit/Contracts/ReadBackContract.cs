// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Contract 3: every value set reads back through this library's own reader, through every tag a format writes and
/// every save entry. Each settable <see cref="Tag"/> member is given its <see cref="TagMemberSamples"/> value on the
/// variant's tag, the file is saved, and a path read of the saved file reports each member as the object did after the
/// set. The object's own report is the oracle, so a tag that cannot hold a member (an ID3v1 title past 30 characters, a
/// RIFF INFO list's MusicBrainz IDs) is held to what it says it holds, and a writer and a reader that agree on a wrong
/// key pass. Then every member is
/// cleared, saved again from the same object, and read back: every member then holds nothing, and the text that was set
/// is gone from the saved bytes: no sample occurs in them more often than in the file as it was. A corpus file is saved on the path and span entries only: the other
/// entries reach the same writers, and the built fixtures run them all. The object that is set and saved is read on a
/// read entry after which the save must write, rotating through them; the read-back is always a path read.
/// </summary>
[TestClass]
[TestCategory ("Contract")]
public sealed class ReadBackContract
{
	static readonly IReadOnlyList<PropertyInfo> Members = TagMemberSamples.Settable;

	// What the cleared step says where the disc number outlives a null (#370 in ID3v2, #384 in MP4).
	// The value is followed by the rest of the sentence, so the text is in no line that reports 12 or 1.5.
	const string DiscNumberKept = "cleared DiscNumber: the tag still reports 1 after it was set to <null>";

	// The built fixtures whose view writes its numbers to an ID3v2 tag, and every corpus file: a corpus file is taken by
	// the type it reads as (Id3v2ViewTypes), whatever its name.
	const string Id3v2Views = "aac|aac.bare|aif|aif.id3|aifc.ima4|dff|dff.bare|dsf|dsf.bare|mp3.bare|mp3.v23|mp3.v23.other|mp3.v24|mp3.v24+v1|mpg|mpg.bare"
		+ "|wav|wav.fact|wav.fact.nobyterate|wav.id3v23|corpus:*";

	// The file types of those built fixtures, and AVI, whose view writes to an ID3v2 tag when the file has an "id3 "
	// chunk (no built fixture has one).
	const string Id3v2ViewTypes = "AacFile|AiffFile|AviFile|DffFile|DsfFile|Mp3File|MpegPsFile|WavFile";
	static readonly string[] CustomValue = ["c1"];

	/// <summary>
	/// Every fixture × every variant × every save entry, the object read on a read entry after which that save must
	/// write, rotating with the variant and the save so a fixture's rows start from each of them.
	/// </summary>
	public static IEnumerable<object[]> Rows () => RowsOf (FormatRegistry.All);

	/// <summary>The rows of <paramref name="fixtures"/>, as <see cref="Rows"/> gives them for every fixture.</summary>
	internal static IEnumerable<object[]> RowsOf (IEnumerable<ContractFixture> fixtures)
	{
		foreach (var fixture in fixtures.Where (fixture => fixture.FileType is not null)) {
			var variants = TagVariant.Of (fixture.FileType!).Where (variant => fixture.Peek (variant.AppliesTo)).ToList ();
			var saves = SaveEntry.All.Where (save => save.IsOn (fixture.FileType!) && (!fixture.FromCorpus || save == SaveEntry.Path || save == SaveEntry.Span)).ToList ();
			for (var variantIndex = 0; variantIndex < variants.Count; variantIndex++) {
				for (var saveIndex = 0; saveIndex < saves.Count; saveIndex++) {
					var reads = ContractRows.ReadsThatWrite (saves[saveIndex], fixture.FileType!);
					var set = TagMemberSamples.SampleSets[(variantIndex + saveIndex) % TagMemberSamples.SampleSets.Length];
					// A Latin-1 tag refuses a save of text it cannot hold, so its non-ASCII samples keep to Latin-1.
					if (set == "unicode" && fixture.Peek (file => variants[variantIndex].Select (file) is TagLibSharp2.Id3.Id3v1Tag))
						set = "latin1";
					yield return [fixture.Name, variants[variantIndex].Name, saves[saveIndex].Name, reads[(variantIndex + saveIndex) % reads.Count].Name, set];
				}
			}
		}
	}

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (306, "mp3.v1|corpus:*", "view", "*", "*", "unicode", CorpusReadsAs = "Mp3File",
		Expect = "has a character Latin-1 cannot hold", Why = "an MP3 with only an ID3v1 tag refuses a save of a value ID3v1 cannot hold")]
	[KnownFailure (370, "*", "Id3v2Tag|Id3v2Tag.v3|Id3v2Tag.v4",
		Expect = DiscNumberKept, Why = "TotalDiscs = null on an ID3v2 tag with no TPOS writes TPOS \"1\"; the members are cleared by name, DiscNumber before TotalDiscs")]
	[KnownFailure (370, Id3v2Views, "view", CorpusReadsAs = Id3v2ViewTypes,
		Expect = DiscNumberKept, Why = "the same, through the view of a file whose view writes an ID3v2 tag")]
	[KnownFailure (384, "m4a|m4a.*|corpus:*", "*", CorpusReadsAs = "Mp4File",
		Expect = DiscNumberKept, Why = "DiscNumber = null on an MP4 tag whose disk atom holds a total keeps the number")]
	public void EverySetValue_ReadsBackAsTheObjectReportsIt (string fixtureName, string variantName, string saveName, string readName, string samples) =>
		Check (FormatRegistry.Named (fixtureName), variantName, saveName, readName, samples);

	/// <summary>
	/// The row of <see cref="EverySetValue_ReadsBackAsTheObjectReportsIt"/> on <paramref name="fixture"/>.
	/// <paramref name="clearedFile"/>, for the Kit's own tests, stands in for the file the cleared save wrote.
	/// </summary>
	internal static void Check (ContractFixture fixture, string variantName, string saveName, string readName, string samples, Func<byte[], byte[]>? clearedFile = null)
	{
		var variant = TagVariant.Named (fixture.FileType!, variantName);
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		using (file) {
			var tag = variant.Select (file);
			Assert.IsNotNull (tag, $"{fixture.Name} has no {variantName} tag to write through");

			var problems = new List<string> ();
			SetAndReadBack (file, files, fixture, variant, save, tag, member => TagMemberSamples.Sample (member, samples), "set", problems);
			var saved = SetAndReadBack (file, files, fixture, variant, save, variant.ReadBack (file) ?? tag, TagMemberSamples.Cleared, "cleared", problems);
			// The cleared step is not left to the object's report: the text that was set is in the saved file no more
			// often than it was in the file before the set. Every file the cleared save wrote is looked through, whatever
			// else the row found, so a known failure in a row does not keep this from its file.
			if (saved) {
				var written = files.ReadAllBytes (save.Destination (fixture.SourcePath));
				problems.AddRange (SamplesLeft (fixture.Bytes, clearedFile is null ? written : clearedFile (written), samples));
			}

			ContractRows.AssertNone (problems, $"{fixture.Name} through {variantName}, saved on {saveName}");
		}
	}

	/// <summary>
	/// Every fixture with a view × every save entry: the rows of <see cref="Clear_LeavesNothingToReadBack"/>, each read on
	/// a read entry after which the save must write, rotating with the fixture and the save.
	/// </summary>
	public static IEnumerable<object[]> ClearRows ()
	{
		var place = 0;
		foreach (var fixture in FormatRegistry.Built.Where (fixture => fixture.FileType is not null && fixture.Peek (file => file.Tag is not null))) {
			foreach (var save in SaveEntry.All.Where (save => save.IsOn (fixture.FileType!))) {
				var reads = ContractRows.ReadsThatWrite (save, fixture.FileType!);
				yield return [fixture.Name, save.Name, reads[place++ % reads.Count].Name];
			}
		}
	}

	/// <summary>
	/// Rule 7 of the implementation guide, held absolutely rather than to the object's own report: after every member,
	/// a custom field and a picture are set and saved (a custom field the tag takes reads back), <see cref="Tag.Clear"/>
	/// and a save leave a file whose view reads empty, with no picture, no custom field and every member cleared.
	/// </summary>
	[ContractTestMethod]
	[DynamicData (nameof (ClearRows))]
	public void Clear_LeavesNothingToReadBack (string fixtureName, string saveName, string readName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		using (file) {
			foreach (var member in Members)
				member.SetValue (file.Tag!, TagMemberSamples.Sample (member));
			// The view is a CombinedTag, so the stored ID3v1 tag is reached through the file. Clear then has a genre to remove.
			RestoreId3v1Genre (file);
			var problems = new List<string> ();
			var customName = Edit.CustomField (file.Tag!);
			var custom = file.Tag!.SetCustomField (customName, "c1");
			var first = save.Save (file, fixture.SourcePath, files, outputProblems: problems);
			if (first is not { IsSuccess: true })
				problems.Add ("the save of every value failed: " + first?.Error);
			else if (MediaFile.Read (save.Destination (fixture.SourcePath), files) is { IsSuccess: true, File: IMediaFile saved }) {
				using (saved) {
					var back = saved.Tag?.GetCustomField (customName) ?? [];
					if (!back.SequenceEqual (custom ? CustomValue : []))
						problems.Add ($"a custom field the tag {(custom ? "took" : "refused")} reads back as [{string.Join (", ", back)}]");
				}
			} else
				problems.Add ("the save of every value does not read back");

			file.Tag!.Clear ();
			var result = save.Save (file, fixture.SourcePath, files, outputProblems: problems);
			if (result is not { IsSuccess: true })
				problems.Add ("the save after Clear failed: " + result?.Error);
			else if (MediaFile.Read (save.Destination (fixture.SourcePath), files) is { IsSuccess: true, File: IMediaFile reread }) {
				using (reread) {
					var tag = reread.Tag;
					var left = tag is null ? [] : Members.Where (member => !TagMemberSamples.IsNothing (TagMemberSamples.Describe (member, tag))).Select (member => member.Name).ToList ();
					if (tag?.GetCustomField (customName).Count > 0)
						left.Add (customName);
					if (left.Count > 0)
						problems.Add ("a Clear and a save left " + string.Join (", ", left));
					if (tag is not null && !tag.IsEmpty)
						problems.Add ("the view reads as not empty after a Clear and a save");
				}

				var written = files.ReadAllBytes (save.Destination (fixture.SourcePath));
				problems.AddRange (ClearLeftovers (fixture.Name, fixture.Bytes, written, save.Target));
			} else
				problems.Add ("the save after Clear does not read back");

			ContractRows.AssertNone (problems, $"{fixtureName} saved on {saveName}");
		}
	}

	/// <summary>
	/// What a Clear and a save of <paramref name="fixtureName"/> (whose bytes were <paramref name="fixtureBytes"/>) left in
	/// <paramref name="written"/>, on bytes and without the library: a tag structure the fixture did not have, and, for a
	/// file that had no tag, any byte that differs, where the format's save allows (<see cref="ClearChangesABareFile"/>).
	/// </summary>
	internal static List<string> ClearLeftovers (string fixtureName, byte[] fixtureBytes, byte[] written, SaveTarget target)
	{
		var problems = new List<string> ();
		var leftStructures = TagSignatures.Of (written).Except (TagSignatures.Of (fixtureBytes)).ToList ();
		if (leftStructures.Count > 0)
			problems.Add ("a Clear and a save left tag structures the fixture did not have: " + string.Join (", ", leftStructures));
		var changes = ClearChangesABareFile.GetValueOrDefault (fixtureName);
		if (fixtureName.EndsWith (".bare", StringComparison.Ordinal) && (changes.Why is null || changes.OverTheSourceOnly && target == SaveTarget.OtherPath)
			&& !written.AsSpan ().SequenceEqual (fixtureBytes))
			problems.Add ($"{ClearLeftBytes} {ContractRows.Label (written)}, not its bytes {ContractRows.Label (fixtureBytes)}");
		return problems;
	}

	// What the Clear contract says when a file with no tag does not come back byte for byte (#308).
	const string ClearLeftBytes = "a Clear and a save of a file with no tag wrote";

	/// <summary>
	/// The files with no tag that a Clear and a save do not return byte for byte, each with why. Every other ".bare"
	/// fixture must come back as it was.
	/// </summary>
	/// <remarks>
	/// OverTheSourceOnly: the file comes back as it was from a save to another path (the object still describes the
	/// source), but not after a save over the source, which leaves the object describing the file it wrote.
	/// </remarks>
	internal static readonly Dictionary<string, (bool OverTheSourceOnly, string Why)> ClearChangesABareFile = new (StringComparer.Ordinal) {
		["flac.bare"] = (false, "a FLAC save ends the metadata with a 4,096-byte PADDING block (FLAC format, PADDING), so a later edit need not move the audio"),
		["mkv.bare"] = (true, "after a save over the source, a Clear leaves Void elements where the Tags were (RFC 8794 Void), so the clusters do not move"),
	};

	[TestMethod]
	public void ClearChangesABareFile_NamesBareFixtures () =>
		CollectionAssert.IsSubsetOf (ClearChangesABareFile.Keys.ToList (), FormatRegistry.Built.Select (fixture => fixture.Name).Where (name => name.EndsWith (".bare", StringComparison.Ordinal)).ToList ());

	// ID3v1 stores one genre from its list. The file's view is a CombinedTag, so the stored tag is set through the file.
	static void RestoreId3v1Genre (IMediaFile file)
	{
		foreach (var store in TagVariant.StoredTags (file.GetType ()))
			if (store.GetValue (file) is Id3v1Tag id3)
				id3.Genre = "Rock";
	}

	/// <summary>
	/// The text samples of <paramref name="samples"/> that setting put into the file and clearing did not take out,
	/// found on the bytes and not through the library: each free-text sample (one that names its member) is counted in
	/// UTF-8, in UTF-16 of either byte order and in Latin-1, in <paramref name="original"/> (the file before anything was
	/// set) and in <paramref name="written"/> (the file the cleared save wrote). A sample that occurs in the cleared file
	/// no more often than in the original was there already (in a field no member maps to, or in the audio) and is
	/// not a leftover.
	/// </summary>
	internal static List<string> SamplesLeft (byte[] original, byte[] written, string samples)
	{
		var problems = new List<string> ();
		foreach (var member in Members) {
			var texts = TagMemberSamples.Sample (member, samples) switch {
				string text => [text],
				string[] list => list,
				_ => Array.Empty<string> (),
			};
			foreach (var text in texts.Where (text => text.Contains (member.Name, StringComparison.Ordinal))) {
				foreach (var encoding in TextEncodings) {
					var bytes = encoding.GetBytes (text);
					if (Count (written, bytes) <= Count (original, bytes))
						continue;
					problems.Add ($"cleared {member.Name}: the saved file still holds \"{text}\" ({encoding.WebName})");
					break;
				}
			}
		}

		return problems;
	}

	// How many times text occurs in file, counting occurrences that do not overlap.
	static int Count (ReadOnlySpan<byte> file, ReadOnlySpan<byte> text)
	{
		var count = 0;
		for (var at = file.IndexOf (text); at >= 0; at = file.IndexOf (text)) {
			count++;
			file = file[(at + text.Length)..];
		}

		return count;
	}

	static readonly System.Text.Encoding[] TextEncodings = [System.Text.Encoding.UTF8, System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode, System.Text.Encoding.Latin1];

	// Whether the step's save wrote a file.
	static bool SetAndReadBack (IMediaFile file, MockFileSystem files, ContractFixture fixture, TagVariant variant, SaveEntry save,
		Tag tag, Func<PropertyInfo, object?> value, string step, List<string> problems)
	{
		foreach (var member in Members) {
			try {
				member.SetValue (tag, value (member));
			} catch (TargetInvocationException ex) {
				problems.Add ($"{step} {member.Name}: the setter threw {ex.InnerException?.GetType ().Name}: {ex.InnerException?.Message}");
			}
		}
		// Genres is set after Genre, and its sample is not an ID3v1 genre name, so it would clear the genre the sample set.
		// The cleared step must keep the cleared genre: writing "Rock" back would never test the clear.
		if (step == "set")
			RestoreId3v1Genre (file);

		// An MP4 cover (covr) holds an image and no description (iTunes metadata, covr), so its pictures are compared
		// without one.
		Func<PropertyInfo, Tag?, string> describe = file is TagLibSharp2.Mp4.Mp4File ? TagMemberSamples.DescribeWithoutPictureDescriptions : TagMemberSamples.Describe;
		var reported = Members.ToDictionary (member => member.Name, member => describe (member, tag));
		// A cleared member holds nothing. The object's report is not taken for this: a setter that ignores null would
		// report the value it kept, and the file would agree with it.
		if (step == "cleared")
			problems.AddRange (Members.Where (member => !TagMemberSamples.IsNothing (reported[member.Name]))
				.Select (member => $"cleared {member.Name}: the tag still reports {reported[member.Name]} after it was set to {TagMemberSamples.Describe (TagMemberSamples.Cleared (member))}"));
		var result = save.Save (file, fixture.SourcePath, files, outputProblems: problems);
		if (result is not { IsSuccess: true }) {
			if (step == "set" && !fixture.MustSave && SaveAgreementContract.Reference (fixture) is { Result.IsSuccess: false } refused)
				Assert.Inconclusive ($"the library does not save {fixture.Name}: {refused.Result.Error}");
			problems.Add ($"{step}: the save {ContractRows.Describe (result)}");
			return false;
		}

		var after = Members.Where (member => describe (member, tag) != reported[member.Name]).Select (member => member.Name).ToList ();
		if (after.Count > 0)
			problems.Add ($"{step}: the save changed what the object reports for {string.Join (", ", after)}");

		var destination = save.Destination (fixture.SourcePath);
		var back = MediaFile.Read (destination, files);
		if (!back.IsSuccess) {
			problems.Add ($"{step}: the saved file does not read: {back.Error}");
			return true;
		}

		using var reread = (IMediaFile)back.File!;
		var readTag = variant.ReadBack (reread);
		foreach (var member in Members) {
			// A save writes no tag that holds nothing, so a tag that is gone holds each member as a cleared member reads.
			var got = readTag is null ? "<no tag>" : describe (member, readTag);
			if (got != reported[member.Name] && !(readTag is null && TagMemberSamples.IsNothing (reported[member.Name]))) {
				var cleared = step == "cleared" ? ", on the cleared step" : "";
				problems.Add ($"{step} {member.Name}: the object reported {reported[member.Name]}, the saved file reads {got}{cleared}");
			}
		}

		return true;
	}
}
