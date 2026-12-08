// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Aac;
using TagLibSharp2.Ape;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.WavPack;

namespace TagLibSharp2.Tests.Kit.Golden;

/// <summary>
/// The bytes of an APEv2 tag the library creates, against the APEv2 specification (the Monkey's Audio APE Tag Spec
/// v2.000, wiki.hydrogenaud.io, "APEv2 specification"). A tag is an optional 32-byte header, the items, and a 32-byte
/// footer. Header and footer are "APETAGEX", the version as u32 LE (2000), the tag size (the items and the footer, not
/// the header), the item count, the 32-bit tag flags, and 8 zero bytes. The flags of a header are 0xA0000000 (bit 31,
/// the tag contains a header; bit 29, this is the header) and of a footer 0x80000000. An item is the value size u32
/// LE, its 32-bit flags (0: UTF-8 text), the key, a NUL, and the value. The expected bytes are written out here from
/// that layout. The specification allows a tag at the end of a file without a header, but every tag in the corpus has
/// one, so a header is the layout expected (#239).
/// </summary>
/// <remarks>
/// Whether a new tag carries a header is #239's open decision, Stephen's call for v0.8.0. ApeTagHeaderSaveTests pins
/// the footer-only layout the library writes today; if #239 settles on footer-only, these rows and that test agree and
/// this test's expectation changes with the decision, not the other way round.
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public sealed class ApeNewTagLayoutTests
{
	static readonly (string Key, string Value)[] Items = [("Title", "Hello"), ("Artist", "Tester")];

	static readonly Dictionary<string, (Func<byte[]> Audio, Func<byte[], byte[]> Save)> Carriers = new () {
		["ape"] = (() => TestBuilders.MonkeysAudio.CreateMinimal (), SaveMonkeysAudio),
		["wv"] = (() => TestBuilders.WavPack.CreateMinimal (), SaveWavPack),
		["mpc"] = (() => TestBuilders.Musepack.CreateMinimal (), SaveMusepack),
		["aac"] = (() => AacTestBuilder.Adts (30, length: 90), SaveAac),
	};

	static byte[] SaveMonkeysAudio (byte[] original)
	{
		var file = MonkeysAudioFile.Read (original).File!;
		Fill (file.EnsureApeTag ());
		return file.Render (original);
	}

	static byte[] SaveWavPack (byte[] original)
	{
		var file = WavPackFile.Read (original).File!;
		Fill (file.EnsureApeTag ());
		return file.Render (original);
	}

	static byte[] SaveMusepack (byte[] original)
	{
		var file = MusepackFile.Read (original).File!;
		Fill (file.EnsureApeTag ());
		return file.Render (original);
	}

	static byte[] SaveAac (byte[] original)
	{
		var file = AacFile.Read (original).File!;
		Fill (file.ApeTag ??= new ApeTag ());
		return file.Render (original).ToArray ();
	}

	public static IEnumerable<object[]> Rows => Carriers.Keys.Select (name => new object[] { name });

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (239, "ape|wv|mpc", Expect = "differ from the APEv2 layout", Why = "a new tag in Monkey's Audio, WavPack and Musepack is written footer-only")]
	public void NewTag_IsWrittenAsTheApeV2LayoutDefines (string carrier)
	{
		var (audio, save) = Carriers[carrier];
		var original = audio ();
		var expected = Tag ();

		var saved = save (original);

		Assert.IsGreaterThanOrEqualTo (original.Length, saved.Length, $"{carrier}: saved file is shorter than original audio");
		Assert.IsTrue (saved.AsSpan (0, original.Length).SequenceEqual (original), $"{carrier}: original audio prefix changed");
		var written = saved[original.Length..];
		CollectionAssert.AreEqual (expected, written, $"the {carrier} tag bytes written differ from the APEv2 layout: expected {Convert.ToHexString (expected)} at the end of the file, found {Convert.ToHexString (written)}");
	}

	static void Fill (ApeTag tag)
	{
		foreach (var (key, value) in Items)
			tag.SetValue (key, value);
	}

	/// <summary>The tag: header, the items in the order set, footer.</summary>
	static byte[] Tag ()
	{
		var items = Items.SelectMany (item => Item (item.Key, item.Value)).ToArray ();
		var size = (uint)(items.Length + 32);
		return [.. Frame (size, 0xA0000000), .. items, .. Frame (size, 0x80000000)];
	}

	static byte[] Frame (uint size, uint flags)
	{
		var frame = new byte[32];
		Encoding.ASCII.GetBytes ("APETAGEX").CopyTo (frame, 0);
		BinaryPrimitives.WriteUInt32LittleEndian (frame.AsSpan (8), 2000);
		BinaryPrimitives.WriteUInt32LittleEndian (frame.AsSpan (12), size);
		BinaryPrimitives.WriteUInt32LittleEndian (frame.AsSpan (16), (uint)Items.Length);
		BinaryPrimitives.WriteUInt32LittleEndian (frame.AsSpan (20), flags);
		return frame;
	}

	static byte[] Item (string key, string value)
	{
		var value8 = Encoding.UTF8.GetBytes (value);
		var item = new byte[8 + key.Length + 1 + value8.Length];
		BinaryPrimitives.WriteUInt32LittleEndian (item, (uint)value8.Length);
		Encoding.ASCII.GetBytes (key).CopyTo (item, 8);
		value8.CopyTo (item, 8 + key.Length + 1);
		return item;
	}
}
