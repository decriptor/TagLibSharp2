// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Image;
using TagLibSharp2.Riff;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Contract 5: a read or a save is not quadratic in a count the file controls. Each fixture is given n, 2n and 4n items
/// of one kind through the library's own writer (custom fields, or pictures), and each operation is measured on the
/// three files by the bytes it allocates and the reads it makes from a stream
/// (<see cref="Bounds.AssertGrowsLinearly"/> and <see cref="Bounds.AssertCallsGrowLinearly"/>), never by time.
/// </summary>
/// <remarks>
/// Allocations see a quadratic copy, and stream reads a quadratic seek-and-read, but neither sees a search that only
/// compares (a list scanned per item, a hash set flooded with one bucket). Those are pinned where a format counts its
/// own steps, such as <c>MatroskaAttachments.Steps</c>. A format whose tag holds fewer items than were written, or none
/// of the kind is a failure: <see cref="Capacities"/> declares what each tag holds, a cell it declares empty is left out
/// of the rows (and checked to hold none), and a cell it declares holds that many at least, so a format that starts
/// dropping items fails instead of going inconclusive.
/// </remarks>
[TestClass]
[TestCategory ("Contract")]
[DoNotParallelize]
public sealed class ScalingContract
{
	const int N = 128;

	/// <summary>A tag that holds as many of a kind as it is given.</summary>
	const int Unlimited = int.MaxValue;

	/// <summary>
	/// What each stored tag holds of each kind of item, at least: <c>Unlimited</c>, a count, or none. A tag is keyed by its
	/// type (with the ID3v2 version, or an image's extension), as in <see cref="MemberCapabilityContract"/>. The count of an
	/// APEv2 tag's pictures is 21 because it keeps one picture per type (the 21 types of the ID3v2 APIC list); a count is
	/// scaled in quarters of the capacity (5, 10, 20 for 21).
	/// </summary>
	static readonly Dictionary<string, (int CustomFields, int Pictures)> Capacities = new () {
		["AiffTag"] = (Unlimited, Unlimited),
		["ApeTag"] = (Unlimited, 21),
		["AsfTag"] = (Unlimited, Unlimited),
		["AudibleTag"] = (0, 0),
		["FlacTag"] = (Unlimited, Unlimited),
		["Id3v1Tag"] = (0, 0),
		["Id3v2Tag.v3"] = (Unlimited, Unlimited),
		["Id3v2Tag.v4"] = (Unlimited, Unlimited),
		["ImageTag.gif"] = (0, 0),
		["ImageTag.jpg"] = (0, 0),
		["ImageTag.png"] = (0, 0),
		["MatroskaTag"] = (Unlimited, Unlimited),
		["Mp4Tag"] = (Unlimited, Unlimited),
		["RiffInfoTag"] = (Unlimited, 0),
		["VorbisComment"] = (Unlimited, Unlimited),
	};

	static readonly Edit Retitle = Edit.Common.Single (edit => edit.Name == "title-long");

	/// <summary>The kinds of item a file's count grows in.</summary>
	public static readonly string[] Kinds = ["custom-fields", "pictures"];

	/// <summary>The operations measured.</summary>
	public static readonly string[] Operations = ["data-read", "stream-read", "save", "edit-save"];

	public static IEnumerable<object[]> Rows () =>
		from fixture in FormatRegistry.Built
		where fixture.FileType is not null && fixture.Peek (file => file.Tag is not null)
		from kind in Kinds
		where CapacityOf (fixture, kind) is not 0
		from operation in Operations
		select new object[] { fixture.Name, kind, operation };

	public static IEnumerable<object[]> EmptyCells () =>
		from fixture in FormatRegistry.Built
		where fixture.FileType is not null && fixture.Peek (file => file.Tag is not null)
		from kind in Kinds
		where CapacityOf (fixture, kind) is 0
		select new object[] { fixture.Name, kind };

	[TestMethod]
	public void EveryBuiltTag_HasALineInCapacities ()
	{
		var missing = FormatRegistry.Built
			.Where (fixture => fixture.FileType is not null && fixture.Peek (file => file.Tag is not null))
			.Select (fixture => TagKey (fixture))
			.Where (key => !Capacities.ContainsKey (key))
			.Distinct (StringComparer.Ordinal)
			.ToList ();

		ContractRows.AssertNone ([.. missing.Select (key => $"{key} has no line in Capacities: add one")], "the built fixtures");
	}

	[TestMethod]
	[DynamicData (nameof (EmptyCells))]
	public void Kind_HoldsNone_WhereItsTagDeclaresNone (string fixtureName, string kind)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var bytes = FormatRegistry.Edited (fixture.Extension, () => fixture.Bytes, file => Add (file.Tag!, kind, 1));

		Assert.AreEqual (0, Count (new ContractFixture ("scaled", fixture.Extension, () => bytes), kind), $"{fixtureName} holds {kind}, where {TagKey (fixture)} is declared to hold none: declare its capacity");
	}

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (298, "opus.chained", Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void Operation_GrowsLinearly_InTheItemCount (string fixtureName, string kind, string operation)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var n = CountFor (fixture, kind);
		var problems = new List<string> ();
		var one = WithItems (fixture, kind, n, problems);
		var two = WithItems (fixture, kind, n * 2, problems);
		var four = WithItems (fixture, kind, n * 4, problems);

		Bounds.AssertGrowsLinearly (Allocated (fixture, operation, one), Allocated (fixture, operation, two), Allocated (fixture, operation, four));
		if (operation == "stream-read")
			Bounds.AssertCallsGrowLinearly (StreamReads (fixture, one), StreamReads (fixture, two), StreamReads (fixture, four));
		if (operation is "save" or "edit-save") {
			Save (one, fixture.SourcePath, operation == "edit-save", problems);
			Save (two, fixture.SourcePath, operation == "edit-save", problems);
			Save (four, fixture.SourcePath, operation == "edit-save", problems);
		}
		ContractRows.AssertNone (problems, $"{fixtureName} {kind} {operation}");
	}

	/// <summary>The fixture with <paramref name="count"/> items of <paramref name="kind"/>, written by the library.</summary>
	static byte[] WithItems (ContractFixture fixture, string kind, int count, List<string>? problems = null)
	{
		var bytes = FormatRegistry.Edited (fixture.Extension, () => fixture.Bytes, file => Add (file.Tag!, kind, count), problems);
		var held = Count (new ContractFixture ("scaled", fixture.Extension, () => bytes), kind);
		Assert.IsGreaterThanOrEqualTo (count, held, $"{fixture.Name} holds {held} of {count} {kind} written, where {TagKey (fixture)} is declared to hold {CapacityOf (fixture, kind)}");
		return bytes;
	}

	/// <summary>The items of <paramref name="kind"/> the fixture's tag is declared to hold (<see cref="Unlimited"/> for no limit).</summary>
	static int CapacityOf (ContractFixture fixture, string kind) =>
		Capacities.TryGetValue (TagKey (fixture), out var capacity) ? (kind == "pictures" ? capacity.Pictures : capacity.CustomFields) : Unlimited;

	/// <summary>The count the three files scale from: <see cref="N"/>, or a quarter of a smaller capacity so that 4n fits.</summary>
	static int CountFor (ContractFixture fixture, string kind) => Math.Min (N, CapacityOf (fixture, kind) / 4);

	static readonly Dictionary<string, string> TagKeys = [];

	/// <summary>
	/// The key in <see cref="Capacities"/> of the tag a write through the file's view lands in: a custom field is set on a
	/// fresh read, and the first stored tag of the view (or the view itself) is named.
	/// </summary>
	static string TagKey (ContractFixture fixture)
	{
		lock (TagKeys) {
			if (!TagKeys.TryGetValue (fixture.Name, out var key)) {
				var (file, _) = fixture.Open (ReadEntry.PathRead);
				using (file) {
					file.Tag!.SetCustomField ("PROBE", "1");
					var tag = file.Tag is CombinedTag combined ? combined.Members.FirstOrDefault (member => member is not null) ?? file.Tag : file.Tag;
					key = tag switch {
						Id3v2Tag id3 => $"Id3v2Tag.v{id3.Version}",
						ImageTag => "ImageTag" + fixture.Extension,
						_ => tag.GetType ().Name,
					};
				}
				TagKeys[fixture.Name] = key;
			}
			return key;
		}
	}

	static void Add (Tag tag, string kind, int count)
	{
		if (kind == "pictures") {
			tag.Pictures = [.. Enumerable.Range (0, count).Select (i => new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame (
				"image/png", (PictureType)(i % 21), "p" + i.ToString (CultureInfo.InvariantCulture), new BinaryData ([.. Edit.Png, (byte)i, (byte)(i >> 8)])))];
			return;
		}
		for (var i = 0; i < count; i++)
			tag.SetCustomField (FieldName (tag, i), "v" + i.ToString (CultureInfo.InvariantCulture));
	}

	static int Count (ContractFixture fixture, string kind)
	{
		var (file, _) = fixture.Open (ReadEntry.PathRead);
		using (file) {
			var tag = file.Tag!;
			return kind == "pictures"
				? tag.Pictures.Length
				: Enumerable.Range (0, N * 4).Count (i => tag.GetCustomField (FieldName (tag, i)).Count > 0);
		}
	}

	static long Allocated (ContractFixture fixture, string operation, byte[] bytes)
	{
		var path = fixture.SourcePath;
		Action run = operation switch {
			"data-read" => () => Dispose (MediaFile.ReadFromData (bytes, path)),
			"stream-read" => () => Dispose (MediaFile.Read (new MemoryStream (bytes, writable: false), path)),
			_ => () => Save (bytes, path, operation == "edit-save"),
		};
		return Bounds.LeastAllocated (run);
	}

	static void Dispose (MediaFileResult read)
	{
		Assert.IsTrue (read.IsSuccess, "the read failed: " + read.Error);
		(read.File as IDisposable)?.Dispose ();
	}

	// When problems is null, measures only the save (no container check) and fails immediately on error;
	// when problems is provided, runs the container check and collects any save or output problems into it.
	static void Save (byte[] bytes, string path, bool edit, List<string>? problems = null)
	{
		var files = new Core.MockFileSystem ();
		files.AddFile (path, bytes);
		using var file = (IMediaFile)MediaFile.Read (path, files).File!;
		if (edit)
			Retitle.Apply (file);
		var saved = SaveEntry.PathOther.Save (file, path, files, outputProblems: problems, checkOutput: problems is not null);
		if (saved is not { IsSuccess: true }) {
			if (problems is not null)
				problems.Add ("the save failed: " + saved?.Error);
			else
				Assert.Fail ("the save failed: " + saved?.Error);
		}
	}

	// RIFF INFO custom fields are a 4-character FOURCC (Microsoft RIFF, INFO list). Every other tag takes a longer name.
	static string FieldName (Tag tag, int index) =>
		tag is RiffInfoTag
			? "F" + index.ToString ("D3", CultureInfo.InvariantCulture)
			: "FIELD" + index.ToString ("D5", CultureInfo.InvariantCulture);

	static long StreamReads (ContractFixture fixture, byte[] bytes)
	{
		using var stream = new CountingStream (new MemoryStream (bytes, writable: false));
		Dispose (MediaFile.Read (stream, fixture.SourcePath));
		return stream.ReadCalls + stream.Seeks;
	}
}
