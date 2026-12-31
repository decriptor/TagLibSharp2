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
/// RIFF INFO list's MusicBrainz IDs) is held to what it says it holds. Then every member is cleared, saved again from
/// the same object, and read back the same way. A corpus file is saved on the path and span entries only: the other
/// entries reach the same writers, and the built fixtures run them all. The object that is set and saved is read on a
/// read entry after which the save must write, rotating through them; the read-back is always a path read.
/// </summary>
/// <remarks>
/// On a built fixture the cleared step is not left to the object's report, which a setter that ignores null and a
/// reader that agrees with it would satisfy: every cleared member must report nothing, and no text sample may be in
/// the bytes the cleared save wrote (<see cref="SamplesIn"/>). A built fixture holds none of the samples before
/// anything is set, and the row fails if it does. A corpus file may hold any text in any field, so its rows make
/// neither check: they compare the cleared step with the object's report only.
/// </remarks>
[TestClass]
[TestCategory ("Contract")]
public sealed class ReadBackContract
{
	static readonly IReadOnlyList<PropertyInfo> Members = TagMemberSamples.Settable;

	// What the cleared step says of the disc number after a null: ID3v2 invents a 1 when the total is cleared (#370), and
	// MP4 keeps the number that was set (#384). The number set is 2, so a number that is kept is not taken for the 1 that
	// is invented. The value is followed by the rest of the sentence, so the text is in no line that reports 12 or 1.5.
	const string DiscNumberInvented = "cleared DiscNumber: the tag still reports 1 after it was set to <null>";
	const string DiscNumberKept = "cleared DiscNumber: the tag still reports 2 after it was set to <null>";

	// The value a member is set to: its TagMemberSamples value, but a disc number of 2 of 4 (there 1 of 2). No other
	// number sample is 2 or 4 (the track is 3 of 9), so a writer that puts one number where another belongs shows.
	internal static object Sample (PropertyInfo member, string samples) => member.Name switch {
		nameof (Tag.DiscNumber) => 2u,
		nameof (Tag.TotalDiscs) => 4u,
		_ => TagMemberSamples.Sample (member, samples),
	};

	// The built fixtures whose view writes its numbers to an ID3v2 tag, and those that take an ID3v2 tag, which are
	// these and four more. Each is named, so no entry matches a corpus row: the cleared step that shows the failure
	// does not run on a corpus file.
	const string Id3v2Views = "aac|aac.bare|aif|aif.id3|aifc.ima4|dff|dff.bare|dsf|dsf.bare|mp3.bare|mp3.v23|mp3.v23.other|mp3.v24|mp3.v24+v1|mpg|mpg.bare"
		+ "|wav|wav.fact|wav.fact.nobyterate|wav.id3v23";
	const string Id3v2Fixtures = Id3v2Views + "|aac.ape|avi|mp3.v1|wav.info";
	static readonly string[] CustomValue = ["c1"];

	/// <summary>
	/// Every fixture × every variant × every save entry, the object read on a read entry after which that save must
	/// write, rotating with the variant and the save so a fixture's rows start from each of them.
	/// </summary>
	public static IEnumerable<object[]> Rows ()
	{
		foreach (var fixture in FormatRegistry.All.Where (fixture => fixture.FileType is not null)) {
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
	[KnownFailure (306, "mp3.v1|corpus:taglib-samples/sample_v1_only.mp3", "view", "*", "*", "unicode",
		Expect = "has a character Latin-1 cannot hold", Why = "an MP3 with only an ID3v1 tag refuses a save of a value ID3v1 cannot hold")]
	[KnownFailure (370, Id3v2Fixtures, "Id3v2Tag|Id3v2Tag.v3|Id3v2Tag.v4",
		Expect = DiscNumberInvented, Why = "TotalDiscs = null on an ID3v2 tag with no TPOS writes TPOS \"1\"; the members are cleared by name, DiscNumber before TotalDiscs")]
	[KnownFailure (370, Id3v2Views, "view",
		Expect = DiscNumberInvented, Why = "the same, through the view of a file whose view writes an ID3v2 tag")]
	[KnownFailure (384, "m4a|m4a.*", "*",
		Expect = DiscNumberKept, Why = "DiscNumber = null on an MP4 tag whose disk atom holds a total keeps the number")]
	public void EverySetValue_ReadsBackAsTheObjectReportsIt (string fixtureName, string variantName, string saveName, string readName, string samples) =>
		Check (FormatRegistry.Named (fixtureName), variantName, saveName, readName, samples);

	/// <summary>
	/// The row of <see cref="EverySetValue_ReadsBackAsTheObjectReportsIt"/> on <paramref name="fixture"/>.
	/// For the Kit's own tests, <paramref name="clearedFile"/> stands in for the file the cleared save of a built
	/// fixture wrote, and <paramref name="cleared"/> for the value a member is cleared with.
	/// </summary>
	internal static void Check (ContractFixture fixture, string variantName, string saveName, string readName, string samples,
		Func<byte[], byte[]>? clearedFile = null, Func<PropertyInfo, object?>? cleared = null)
	{
		// Any sample in the cleared file is taken for a leftover, so a built fixture must hold none to begin with.
		if (!fixture.FromCorpus && SamplesIn (fixture.Bytes, samples) is [var held, ..])
			Assert.Fail ($"{fixture.Name} holds {held.Text}, the {samples} sample of {held.Member}, before anything is set: change the fixture or the sample");

		var variant = TagVariant.Named (fixture.FileType!, variantName);
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		using (file) {
			var tag = variant.Select (file);
			Assert.IsNotNull (tag, $"{fixture.Name} has no {variantName} tag to write through");

			var problems = new List<string> ();
			SetAndReadBack (file, files, fixture, variant, save, tag, member => Sample (member, samples), "set", problems);
			var saved = SetAndReadBack (file, files, fixture, variant, save, variant.ReadBack (file) ?? tag, cleared ?? TagMemberSamples.Cleared, "cleared", problems);
			// Every file the cleared save of a built fixture wrote is looked through, whatever else the row found, so a
			// known failure in a row does not keep this from its file.
			if (saved && !fixture.FromCorpus) {
				var written = files.ReadAllBytes (save.Destination (fixture.SourcePath));
				problems.AddRange (SamplesIn (clearedFile is null ? written : clearedFile (written), samples)
					.Select (left => $"cleared {left.Member}: the saved file still holds {left.Text}"));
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
	/// The text samples of <paramref name="samples"/> that <paramref name="file"/> holds, found on the bytes and not
	/// through the library: each distinctive sample (IsDistinctive) is looked for in UTF-8, in UTF-16 of either
	/// byte order and in Latin-1, and reported once, with the first of those encodings it is found in (UTF-16 without
	/// its byte order: text in one order holds most of the same text in the other, a byte on). Encodings that
	/// give a sample the same bytes (an ASCII sample in UTF-8 and in Latin-1) are looked for once. A sample Latin-1
	/// cannot hold is looked for there with <c>?</c> for each character it cannot, as a writer that substitutes leaves it.
	/// One sample may be the start of another (<c>v-Album</c> of <c>v-AlbumArtist</c>), so an occurrence that lies
	/// inside an occurrence of a longer sample is the longer one's, and is not counted.
	/// </summary>
	// A sample the scan looks for is text no file holds by chance: one that names its member (v-Title), or a fixed one
	// of at least DistinctiveLength characters (an ISRC, an identifier, a URL). A short fixed one (a year, a language
	// code, a genre name) can be in a file for another reason, and is left to the read-back comparison.
	const int DistinctiveLength = 12;

	static bool IsDistinctive (PropertyInfo member, string text) =>
		text.Contains (member.Name, StringComparison.Ordinal) || text.Length >= DistinctiveLength;

	internal static List<(string Member, string Text)> SamplesIn (byte[] file, string samples)
	{
		var matches = new List<(int Start, int End, string Member, string Sample, string Text)> ();
		foreach (var member in Members) {
			var texts = TagMemberSamples.Sample (member, samples) switch {
				string text => [text],
				string[] list => list,
				_ => Array.Empty<string> (),
			};
			foreach (var text in texts.Where (text => IsDistinctive (member, text))) {
				var patterns = TextEncodings.Select (encoding => (encoding.Name, Bytes: encoding.Encoding.GetBytes (text))).DistinctBy (pattern => Convert.ToHexString (pattern.Bytes));
				foreach (var (encoding, bytes) in patterns) {
					for (var from = 0; file.AsSpan (from).IndexOf (bytes) is >= 0 and var at; from += at + 1)
						matches.Add ((from + at, from + at + bytes.Length, member.Name, text, $"\"{text}\" ({encoding})"));
				}
			}
		}

		return [.. matches
			.Where (match => !matches.Any (longer => longer.Start <= match.Start && match.End <= longer.End && longer.End - longer.Start > match.End - match.Start))
			.DistinctBy (match => (match.Member, match.Sample))
			.Select (match => (match.Member, match.Text))];
	}

	/// <summary>
	/// What <paramref name="tag"/> still holds after every member was cleared, one line a member, judged on the member's
	/// value and not on its description: a list of one empty string is described as an empty list is.
	/// </summary>
	internal static List<string> StillHeld (Tag tag) =>
		[.. from member in Members
			let value = member.GetValue (tag)
			where !TagMemberSamples.IsNothing (value)
			let held = value is string[] list ? $"{list.Length} value(s) " + TagMemberSamples.Describe (value) : TagMemberSamples.Describe (value)
			select $"cleared {member.Name}: the tag still reports {held} after it was set to {TagMemberSamples.Describe (TagMemberSamples.Cleared (member))}"];

	static readonly (string Name, System.Text.Encoding Encoding)[] TextEncodings = [
		("utf-8", System.Text.Encoding.UTF8), ("utf-16", System.Text.Encoding.Unicode), ("utf-16", System.Text.Encoding.BigEndianUnicode),
		("iso-8859-1", System.Text.Encoding.Latin1),
	];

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
		// A cleared member of a built fixture holds nothing. The object's report is not taken for this: a setter that
		// ignores null would report the value it kept, and the file would agree with it.
		if (step == "cleared" && !fixture.FromCorpus)
			problems.AddRange (StillHeld (tag));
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
