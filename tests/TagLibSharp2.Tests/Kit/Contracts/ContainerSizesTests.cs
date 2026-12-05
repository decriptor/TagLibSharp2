// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Every file the contracts build, and every file a Kit builder builds with its defaults, is well-formed by its own
/// container's fields (<see cref="ContainerSizes"/>), so a builder that writes a size the bytes do not bear out fails
/// here, not as a library failure on a broken input.
/// </summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class ContainerSizesTests
{
	/// <summary>
	/// The builders that build a malformed file by design, each with why, named with or without their parameter list. A
	/// builder with a required parameter is not called with defaults at all, so it is listed only when its name says it
	/// is malformed and a reader might expect it here.
	/// </summary>
	static readonly Dictionary<string, string> MalformedByDesign = new () {
		["TestBuilders.Dff.CreateWithUnpaddedSound(Int32)"] = "an odd sound chunk without its pad byte, for a render of an odd-length file",
		["TestBuilders.Id3v2.CreateEmptyTag"] = "an ID3v2 header with no frame, for a read of an empty tag",
		["TestBuilders.Opus.CreateFileWithoutBosFlag"] = "a first page without its BOS flag, for a read that refuses it",
		["AsfTestBuilder.CreateHeaderObject(Byte[][])"] = "an ASF Header Object alone, a structure and not a file",
		["TestBuilders.Id3v2.CreateTagV22(Byte[][])"] = "a tag of the frames it is given; called with none, as only this sweep does, it has none",
	};

	/// <summary>
	/// Builders and fixtures that build a malformed file today and are not malformed by design, each with what the check
	/// says about it (<c>|</c> separates alternatives; every problem must contain one). Each is a builder bug to fix: the
	/// entry goes with the fix, and <see cref="PendingFixes_EachStillShows"/> fails while an entry outlives it.
	/// </summary>
	static readonly Dictionary<string, string> PendingFixes = new () {
	};

	public static IEnumerable<object[]> Checked () =>
		FormatRegistry.Built.Where (fixture => ContainerSizes.KindOf (fixture.Bytes) is not null).Select (fixture => new object[] { fixture.Name });

	public static IEnumerable<object[]> CheckedBuilders () =>
		BuilderDefaults ().Where (builder => ContainerSizes.KindOf (builder.Bytes) is not null).Select (builder => new object[] { builder.Name });

	[TestMethod]
	[DynamicData (nameof (Checked))]
	public void BuiltFixture_IsWellFormedByItsContainerFields (string fixtureName)
	{
		var bytes = FormatRegistry.Named (fixtureName).Bytes;

		var problems = ContainerSizes.Problems (bytes);

		ContractRows.AssertNone (Unexplained (fixtureName, problems), $"{fixtureName} ({ContainerSizes.KindOf (bytes)})");
	}

	[TestMethod]
	[DynamicData (nameof (CheckedBuilders))]
	public void BuilderDefault_IsWellFormedByItsContainerFields (string builderName)
	{
		var bytes = BuilderDefaults ().Single (builder => builder.Name == builderName).Bytes;

		var problems = ContainerSizes.Problems (bytes);

		ContractRows.AssertNone (Unexplained (builderName, problems), $"{builderName} () ({ContainerSizes.KindOf (bytes)})");
	}

	[TestMethod]
	public void PendingFixes_EachStillShows ()
	{
		var files = FormatRegistry.Built.Select (fixture => (fixture.Name, fixture.Bytes)).Concat (BuilderDefaults ().Select (builder => (builder.Name, builder.Bytes))).ToList ();

		var stale = PendingFixes.Where (entry => !files.Any (file => Pending (file.Name) == entry.Key && ContainerSizes.Problems (file.Bytes).Count > 0))
			.Select (entry => entry.Key).ToList ();

		Assert.IsEmpty (stale, "pending builder fixes that no longer show (remove their entries): " + string.Join (", ", stale));
	}

	// The problems PendingFixes does not explain for the file or builder named.
	static List<string> Unexplained (string name, List<string> problems) =>
		PendingFixes.TryGetValue (Pending (name), out var expected)
			? [.. problems.Where (problem => !expected.Split ('|').Any (text => problem.Contains (text, StringComparison.Ordinal)))]
			: problems;

	// A builder's name without its parameter list, or a fixture's name.
	static string Pending (string name) => name.IndexOf ('(') is var at and > 0 ? name[..at] : name;

	[TestMethod]
	public void EveryBuilder_CalledWithDefaults_Builds ()
	{
		var failed = BuilderDefaults ().Where (builder => builder.Error is not null).Select (builder => $"{builder.Name}: {builder.Error}").ToList ();

		Assert.IsEmpty (failed, "builders that throw with their defaults:\n  " + string.Join ("\n  ", failed));
	}

	// RF64 is not a format the library reads, so no fixture or builder default holds it; the checks below hold the check.
	[TestMethod]
	public void EveryContainerKind_IsCheckedOnABuiltFileOrABuilderDefault ()
	{
		var seen = FormatRegistry.Built.Select (fixture => fixture.Bytes).Concat (BuilderDefaults ().Select (builder => builder.Bytes))
			.SelectMany (ContainerSizes.KindsOf).ToHashSet ();

		CollectionAssert.IsSubsetOf (ContainerSizes.Kinds.Where (kind => kind != "RF64").ToList (), seen.ToList ());
	}

	[TestMethod]
	public void MalformedByDesign_NamesBuildersThatExist ()
	{
		var names = BuilderMethods ().SelectMany (method => new[] { Name (method), Pending (Name (method)) }).ToHashSet ();

		CollectionAssert.IsSubsetOf (MalformedByDesign.Keys.ToList (), names.ToList ());
	}

	// One field of a well-formed file made wrong by one: the check must see it. A frame size one larger can still end in
	// the tag's padding, so a frame size is made one smaller.
	[TestMethod]
	[DataRow ("wav", 4, DisplayName = "RIFF size")]
	[DataRow ("wav", 16, DisplayName = "RIFF fmt chunk size")]
	[DataRow ("rf64", 20, DisplayName = "RF64 ds64 RIFF size")]
	[DataRow ("rf64", 28, DisplayName = "RF64 ds64 data size")]
	[DataRow ("aif", 7, DisplayName = "FORM size")]
	[DataRow ("dff.bare", 11, DisplayName = "FRM8 size")]
	[DataRow ("dsf.bare", 12, DisplayName = "DSF total file size")]
	[DataRow ("ogg", 40, DisplayName = "an Ogg page byte under its CRC")]
	[DataRow ("m4a", 3, DisplayName = "ftyp box size")]
	[DataRow ("mkv.bare", 11, DisplayName = "EBML header size")]
	[DataRow ("flac", 7, DisplayName = "FLAC STREAMINFO length")]
	[DataRow ("flac.picture", 45, DisplayName = "FLAC PICTURE block length")]
	[DataRow ("mp3.v24", 9, DisplayName = "ID3v2 tag size")]
	[DataRow ("mp3.v24", 17, -1, DisplayName = "ID3v2.4 frame size")]
	[DataRow ("mp3.v23", 17, -1, DisplayName = "ID3v2.3 frame size")]
	[DataRow ("wma.sized", 16, DisplayName = "ASF Header Object size")]
	[DataRow ("wma.sized", 24, DisplayName = "ASF header object count")]
	[DataRow ("wma.sized", -1, DisplayName = "ASF File Properties File Size")]
	[DataRow ("ape", -20, DisplayName = "APEv2 footer tag size")]
	[DataRow ("ape", -16, DisplayName = "APEv2 footer item count")]
	[DataRow ("aac.ape", -20, DisplayName = "APEv2 footer tag size after ADTS")]
	public void Check_SeesAFieldOffByOne (string fileName, int at, int by = 1)
	{
		var bytes = File (fileName);
		at = at switch {
			-1 => FilePropertiesFileSize (bytes),
			< 0 => bytes.Length + at,
			_ => at,
		};
		Assert.IsEmpty (ContainerSizes.Problems (bytes), $"{fileName} is not well-formed to start with");
		bytes[at] = (byte)(bytes[at] + by);

		var problems = ContainerSizes.Problems (bytes);

		Assert.IsNotEmpty (problems, $"{fileName} with byte {at} changed passed the check");
	}

	[TestMethod]
	[DataRow (true, false, DisplayName = "an open packet whose next page does not say it continues it")]
	[DataRow (false, true, DisplayName = "a page that says it continues a packet no page left open")]
	public void Check_SeesOggLacingThatDoesNotJoinItsPackets (bool firstEndsIn255, bool secondContinues)
	{
		byte[] file = [
			.. TestBuilders.Ogg.CreatePage (new byte[255], 0, OggPageFlags.BeginOfStream, segmentTable: firstEndsIn255 ? [255] : [254, 1]),
			.. TestBuilders.Ogg.CreatePage (new byte[10], 1, secondContinues ? OggPageFlags.Continuation : OggPageFlags.None)];

		var problems = ContainerSizes.Problems (file);

		Assert.IsNotEmpty (problems);
	}

	[TestMethod]
	public void Check_TakesAPacketContinuedOnTheNextPage () =>
		Assert.IsEmpty (ContainerSizes.Problems ([
			.. TestBuilders.Ogg.CreatePage (new byte[255], 0, OggPageFlags.BeginOfStream, segmentTable: [255]),
			.. TestBuilders.Ogg.CreatePage (new byte[10], 1, OggPageFlags.Continuation | OggPageFlags.EndOfStream)]));

	// An ID3v1 tag has no size or count to get wrong: the check finds it by its "TAG" at the end, as a presence check.
	[TestMethod]
	public void Check_FindsTheTagsAroundTheBody () =>
		CollectionAssert.AreEqual (TagsAroundAnMp3, ContainerSizes.KindsOf (FormatRegistry.Named ("mp3.v24+v1").Bytes).ToArray ());

	static readonly string[] TagsAroundAnMp3 = ["ID3v2", "ID3v1"];

	[TestMethod]
	[DataRow (0u, 2u, false, true, DisplayName = "a gap in the page sequence numbers")]
	[DataRow (0u, 1u, true, true, DisplayName = "a BOS flag on a stream's second page")]
	[DataRow (0u, 1u, false, false, DisplayName = "no EOS page")]
	public void Check_SeesOggStreamFlagsThatDoNotFrameTheStream (uint firstSequence, uint secondSequence, bool secondBos, bool secondEos)
	{
		byte[] file = [
			.. TestBuilders.Ogg.CreatePage (new byte[10], firstSequence, OggPageFlags.BeginOfStream),
			.. TestBuilders.Ogg.CreatePage (new byte[10], secondSequence,
				(secondBos ? OggPageFlags.BeginOfStream : OggPageFlags.None) | (secondEos ? OggPageFlags.EndOfStream : OggPageFlags.None))];

		var problems = ContainerSizes.Problems (file);

		Assert.IsNotEmpty (problems);
	}

	[TestMethod]
	public void Check_TakesAWellFramedOggStream () =>
		Assert.IsEmpty (ContainerSizes.Problems ([
			.. TestBuilders.Ogg.CreatePage (new byte[10], 0, OggPageFlags.BeginOfStream),
			.. TestBuilders.Ogg.CreatePage (new byte[10], 1, OggPageFlags.EndOfStream)]));

	// RFC 9559 §5.1.1: a SeekPosition counts from the Segment's data; the Info here starts 20 bytes in, after the SeekHead.
	[TestMethod]
	[DataRow (20UL, true, DisplayName = "the SeekHead points at the Info")]
	[DataRow (19UL, false, DisplayName = "the SeekHead points one byte short of the Info")]
	public void Check_HoldsTheSeekHeadToTheElementsItNames (ulong position, bool wellFormed)
	{
		var file = TestBuilders.Matroska.DocumentWithSegment (
			TestBuilders.Matroska.Master (0x114D9B74, TestBuilders.Matroska.SeekEntry (0x1549A966, position, 2)),
			TestBuilders.Matroska.Info ());

		var problems = ContainerSizes.Problems (file);

		Assert.AreEqual (wellFormed, problems.Count == 0, string.Join ("; ", problems));
	}

	// ISO/IEC 14496-12 §8.7.5: a chunk offset is a file offset into media data.
	[TestMethod]
	[DataRow (0, true, DisplayName = "a chunk offset at the start of the mdat's data")]
	[DataRow (-1, false, DisplayName = "a chunk offset one byte before the mdat's data")]
	[DataRow (16, false, DisplayName = "a chunk offset past the mdat")]
	public void Check_HoldsEveryChunkOffsetInsideAnMdat (int fromData, bool wellFormed)
	{
		var ftyp = TestBuilders.Mp4.CreateFtyp ("M4A ");
		byte[] Moov (uint offset) => TestBuilders.Mp4.CreateBox ("moov", TestBuilders.Mp4.CreateBox ("trak", TestBuilders.Mp4.CreateBox ("mdia",
			TestBuilders.Mp4.CreateBox ("minf", TestBuilders.Mp4.CreateBox ("stbl", TestBuilders.Mp4.CreateChunkOffsetBox (offset))))));
		var dataAt = ftyp.Length + Moov (0).Length + 8;
		byte[] file = [.. ftyp, .. Moov ((uint)(dataAt + fromData)), .. TestBuilders.Mp4.CreateBox ("mdat", new byte[16])];

		var problems = ContainerSizes.Problems (file);

		Assert.AreEqual (wellFormed, problems.Count == 0, string.Join ("; ", problems));
	}

	static byte[] File (string name) => name switch {
		"rf64" => TestBuilders.Riff.Rf64Form ("WAVE", TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload ()), TestBuilders.Riff.Chunk ("data", new byte[64])),
		// wma.bare with its File Size set to its length, which AsfTestBuilder does not yet write (PendingFixes).
		"wma.sized" => Sized ([.. FormatRegistry.Named ("wma.bare").Bytes]),
		_ => [.. FormatRegistry.Named (name).Bytes],
	};

	static byte[] Sized (byte[] wma)
	{
		System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian (wma.AsSpan (FilePropertiesFileSize (wma)), (ulong)wma.Length);
		return wma;
	}

	// ASF §3.2: the File Properties Object's File Size, 40 bytes into the object.
	static int FilePropertiesFileSize (byte[] wma) =>
		wma.AsSpan ().IndexOf (new Guid ("8CABDCA1-A947-11CF-8EE4-00C00C205365").ToByteArray ()) + 40;

	sealed record Built (string Name, byte[] Bytes, string? Error);

	static readonly Lazy<List<Built>> Defaults = new (() => [.. BuilderMethods ()
		.Where (method => !MalformedByDesign.ContainsKey (Name (method)) && !MalformedByDesign.ContainsKey (Pending (Name (method)))
			&& method.GetParameters ().All (CanDefault))
		.Select (Call)]);

	static List<Built> BuilderDefaults () => Defaults.Value;

	// The public static builders: TestBuilders' nested classes and the static *Builder classes beside them.
	static IEnumerable<MethodInfo> BuilderMethods () =>
		typeof (TestBuilders).GetNestedTypes (BindingFlags.Public)
			.Concat (typeof (TestBuilders).Assembly.GetTypes ().Where (type => type is { IsAbstract: true, IsSealed: true, IsNested: false }
				&& type.Name.EndsWith ("Builder", StringComparison.Ordinal)))
			.SelectMany (type => type.GetMethods (BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
			.Where (method => !method.IsGenericMethodDefinition && (method.ReturnType == typeof (byte[]) || method.ReturnType == typeof (BinaryData)))
			.OrderBy (Name, StringComparer.Ordinal);

	static bool CanDefault (ParameterInfo parameter) =>
		!parameter.ParameterType.IsByRefLike && (parameter.IsOptional || parameter.IsDefined (typeof (ParamArrayAttribute)));

	static string Name (MethodInfo method) =>
		(method.DeclaringType!.IsNested ? method.DeclaringType.DeclaringType!.Name + "." : "") + method.DeclaringType.Name + "." + method.Name
		+ (method.GetParameters ().Length == 0 ? "" : "(" + string.Join (",", method.GetParameters ().Select (p => p.ParameterType.Name)) + ")");

	static Built Call (MethodInfo method)
	{
		var arguments = method.GetParameters ()
			.Select (p => p.IsOptional ? (p.HasDefaultValue ? p.DefaultValue : Type.Missing) : Array.CreateInstance (p.ParameterType.GetElementType ()!, 0))
			.ToArray ();
		try {
			var result = method.Invoke (null, arguments);
			return new (Name (method), result is BinaryData data ? data.ToArray () : (byte[])result!, null);
		} catch (TargetInvocationException ex) {
			return new (Name (method), [], $"{ex.InnerException?.GetType ().Name}: {ex.InnerException?.Message}");
		}
	}
}
