// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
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
[TestClass]
[TestCategory ("Contract")]
public sealed class ReadBackContract
{
	static readonly IReadOnlyList<PropertyInfo> Members = TagMemberSamples.Settable;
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
			for (var v = 0; v < variants.Count; v++) {
				for (var k = 0; k < saves.Count; k++) {
					var reads = ContractRows.ReadsThatWrite (saves[k], fixture.FileType!);
					var set = TagMemberSamples.SampleSets[(v + k) % TagMemberSamples.SampleSets.Length];
					// A Latin-1 tag refuses a save of text it cannot hold, so its non-ASCII samples keep to Latin-1.
					if (set == "unicode" && fixture.Peek (file => variants[v].Select (file) is TagLibSharp2.Id3.Id3v1Tag))
						set = "latin1";
					yield return [fixture.Name, variants[v].Name, saves[k].Name, reads[(v + k) % reads.Count].Name, set];
				}
			}
		}
	}

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (268, "*", "Id3v1Tag", Expect = "the saved file reads \"\"", Why = "an ID3v1 field cleared to null reads back as \"\"")]
	[KnownFailure (268, "*", "Id3v1Tag.new", Expect = "the saved file reads \"\"", Why = "an ID3v1 field cleared to null reads back as \"\"")]
	[KnownFailure (280, "aa|aa.bare|aac|aac.ape|aac.bare|flac|flac.bare|flac.picture|mp3.bare|mp3.v1|mp3.v23|mp3.v24|mp3.v24+v1|mpg|mpg.bare|corpus:*.aac|corpus:*.flac|corpus:*.mp3|corpus:*.mpg", "*", "span|span-async", "async-stream|data|noseek|stream",
		Listed = "ReadBack.280", Expect = "the save failed: " + ContractRows.Refused, Why = ContractRows.RefusedWhy)]
	[KnownFailure (263, KnownIssues.Id3v2Carriers + "|corpus:*.aac|corpus:*.aif|corpus:*.mp3|corpus:*.mpg|corpus:*.wav", "Id3v2Tag|Id3v2Tag.v3|view",
		Listed = "ReadBack.263.271", Expect = KnownIssues.PerformerRoleFrames, Why = KnownIssues.PerformerRoleFramesWhy)]
	[KnownFailure (271, KnownIssues.Id3v2Carriers + "|corpus:*.aac|corpus:*.aif|corpus:*.mp3|corpus:*.mpg|corpus:*.wav", "Id3v2Tag|Id3v2Tag.v3|view",
		Listed = "ReadBack.263.271", Expect = KnownIssues.V24Frames, Why = KnownIssues.V24FramesWhy)]
	[KnownFailure (298, KnownIssues.Chained, Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (306, "mp3.v1|corpus:taglib-samples/sample_v1_only.mp3", "view", "*", "*", "unicode",
		Expect = "has a character Latin-1 cannot hold", Why = "an MP3 with only an ID3v1 tag refuses a save of a value ID3v1 cannot hold")]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void EverySetValue_ReadsBackAsTheObjectReportsIt (string fixtureName, string variantName, string saveName, string readName, string samples)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var variant = TagVariant.Named (fixture.FileType!, variantName);
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		using (file) {
			var tag = variant.Select (file);
			Assert.IsNotNull (tag, $"{fixtureName} has no {variantName} tag to write through");

			var problems = new List<string> ();
			SetAndReadBack (file, files, fixture, variant, save, tag, member => TagMemberSamples.Sample (member, samples), "set", problems);
			SetAndReadBack (file, files, fixture, variant, save, variant.ReadBack (file) ?? tag, TagMemberSamples.Cleared, "cleared", problems);
			ContractRows.AssertNone (problems, $"{fixtureName} through {variantName}, saved on {saveName}");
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
	[KnownFailure (280, "aa.bare|aac.ape|flac|flac.bare|flac.picture|mp3.v24|mp3.v24+v1|mpg|mpg.bare", "span|span-async", "async-stream|data|noseek|stream",
		Expect = "the save after Clear failed: " + ContractRows.Refused, Why = ContractRows.RefusedWhy)]
	[KnownFailure (269, "aac|dff|dsf|mp3.v24|mp3.v24+v1|mpg", "*", "async-path|async-stream|data|format-async-path|format-path|path|stream",
		Listed = "Clear.269", Expect = KnownIssues.Frameless, Why = KnownIssues.FramelessWhy)]
	[KnownFailure (263, "mp3.v23|wav.id3v23", Expect = KnownIssues.PerformerRoleFrames, Why = KnownIssues.PerformerRoleFramesWhy)]
	[KnownFailure (271, "mp3.v23|wav.id3v23", Expect = KnownIssues.V24Frames, Why = KnownIssues.V24FramesWhy)]
	[KnownFailure (298, "opus.chained", Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (308, "m4a.bare", "inplace|inplace-async|path|path-async|span|span-async", Expect = ClearLeftBytes,
		Why = "after a save over the source, a Clear leaves an empty udta, meta and hdlr in moov (53 bytes)")]
	[KnownFailure (308, "wma.bare", "path|path-async|span|span-async", "path|async-path|format-async-path", Expect = ClearLeftBytes,
		Why = "after a save over the source that wrote a picture, a Clear leaves a Header Extension holding an empty Metadata Library Object")]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void Clear_LeavesNothingToReadBack (string fixtureName, string saveName, string readName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		using (file) {
			foreach (var member in Members)
				member.SetValue (file.Tag!, TagMemberSamples.Sample (member));
			var custom = file.Tag!.SetCustomField ("MYFIELD", "c1");
			Assert.IsTrue (save.Save (file, fixture.SourcePath, files) is { IsSuccess: true }, "the save of every value failed");
			using (var saved = (IMediaFile)MediaFile.Read (save.Destination (fixture.SourcePath), files).File!) {
				var back = saved.Tag?.GetCustomField ("MYFIELD") ?? [];
				CollectionAssert.AreEqual (custom ? CustomValue : [], back.ToArray (), $"a custom field the tag {(custom ? "took" : "refused")} reads back as [{string.Join (", ", back)}]");
			}

			file.Tag!.Clear ();
			var result = save.Save (file, fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, "the save after Clear failed: " + result?.Error);
			using var reread = (IMediaFile)MediaFile.Read (save.Destination (fixture.SourcePath), files).File!;
			var tag = reread.Tag;
			var left = tag is null ? [] : Members.Where (member => !TagMemberSamples.IsNothing (TagMemberSamples.Describe (member, tag))).Select (member => member.Name).ToList ();
			if (tag?.GetCustomField ("MYFIELD").Count > 0)
				left.Add ("MYFIELD");
			Assert.IsEmpty (left, "a Clear and a save left " + string.Join (", ", left));
			Assert.IsTrue (tag is null || tag.IsEmpty, "the view reads as not empty after a Clear and a save");

			var written = files.ReadAllBytes (save.Destination (fixture.SourcePath));
			foreach (var problem in ClearLeftovers (fixture.Name, fixture.Bytes, written, save.Target))
				Assert.Fail (problem);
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

	static void SetAndReadBack (IMediaFile file, MockFileSystem files, ContractFixture fixture, TagVariant variant, SaveEntry save,
		Tag tag, Func<PropertyInfo, object?> value, string step, List<string> problems)
	{
		foreach (var member in Members) {
			try {
				member.SetValue (tag, value (member));
			} catch (TargetInvocationException ex) {
				problems.Add ($"{step} {member.Name}: the setter threw {ex.InnerException?.GetType ().Name}: {ex.InnerException?.Message}");
			}
		}

		// An MP4 cover (covr) holds an image and no description (iTunes metadata, covr), so its pictures are compared
		// without one.
		Func<PropertyInfo, Tag?, string> describe = file is TagLibSharp2.Mp4.Mp4File ? TagMemberSamples.DescribeWithoutPictureDescriptions : TagMemberSamples.Describe;
		var reported = Members.ToDictionary (member => member.Name, member => describe (member, tag));
		var result = save.Save (file, fixture.SourcePath, files);
		if (result is not { IsSuccess: true }) {
			if (step == "set" && !fixture.MustSave && SaveAgreementContract.Reference (fixture) is { Result.IsSuccess: false } refused)
				Assert.Inconclusive ($"the library does not save {fixture.Name}: {refused.Result.Error}");
			problems.Add ($"{step}: the save {ContractRows.Describe (result)}");
			return;
		}

		var after = Members.Where (member => describe (member, tag) != reported[member.Name]).Select (member => member.Name).ToList ();
		if (after.Count > 0)
			problems.Add ($"{step}: the save changed what the object reports for {string.Join (", ", after)}");

		var destination = save.Destination (fixture.SourcePath);
		var back = MediaFile.Read (destination, files);
		if (!back.IsSuccess) {
			problems.Add ($"{step}: the saved file does not read: {back.Error}");
			return;
		}

		using var reread = (IMediaFile)back.File!;
		var readTag = variant.ReadBack (reread);
		foreach (var member in Members) {
			// A save writes no tag that holds nothing, so a tag that is gone holds each member as a cleared member reads.
			var got = readTag is null ? "<no tag>" : describe (member, readTag);
			if (got != reported[member.Name] && !(readTag is null && TagMemberSamples.IsNothing (reported[member.Name])))
				problems.Add ($"{step} {member.Name}: the object reported {reported[member.Name]}, the saved file reads {got}");
		}
	}
}
