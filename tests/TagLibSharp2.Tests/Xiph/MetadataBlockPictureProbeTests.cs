// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

/// <summary>
/// <see cref="MetadataBlockPictureProbe"/> against the rule it stands for: <see cref="Convert.FromBase64String"/> then
/// <see cref="FlacPicture.Read(ReadOnlySpan{byte})"/>, run here as the oracle on generated values. The probe sees the
/// value in pieces of every size, as a skip read does.
/// </summary>
[TestClass]
public sealed class MetadataBlockPictureProbeTests
{
	[TestMethod]
	public void Probe_AgreesWithDecodeAndRead_OnGeneratedValues ()
	{
		var random = new Random (157);
		var disagreements = new List<string> ();
		var pictures = 0;
		for (var round = 0; round < 20_000 && disagreements.Count < 8; round++) {
			var value = Generate (random);
			var expected = Oracle (value);
			pictures += expected ? 1 : 0;
			var whole = MetadataBlockPictureProbe.IsPicture (value);
			var pieces = Pieces (value, 1 + random.Next (7));
			if (whole != expected || pieces != expected)
				disagreements.Add ($"[{value.Replace ("\n", "\\n", StringComparison.Ordinal)}] oracle {expected} whole {whole} pieces {pieces}");
		}

		Assert.AreEqual (0, disagreements.Count, string.Join ("\n", disagreements));
		Assert.IsTrue (pictures is > 2_000 and < 18_000, $"{pictures} of 20000 generated values are pictures; both answers must be well covered");
	}

	[TestMethod]
	[DataRow ("", false)]
	[DataRow ("bad!", false)]
	[DataRow ("QQ==", false)]
	public void Probe_ValueThatIsNotAPicture_IsText (string value, bool picture) =>
		Assert.AreEqual (picture, MetadataBlockPictureProbe.IsPicture (value));

	[TestMethod]
	public void Probe_EncodedPicture_IsAPicture ()
	{
		var picture = new FlacPicture ("image/jpeg", TagLibSharp2.Core.PictureType.FrontCover, "Front", new TagLibSharp2.Core.BinaryData ([0xFF, 0xD8, 0xFF, 0xD9]), 1, 1, 24, 0);
		var value = Convert.ToBase64String (picture.RenderContent ().ToArray ());

		Assert.IsTrue (MetadataBlockPictureProbe.IsPicture (value));
		Assert.IsTrue (MetadataBlockPictureProbe.IsPicture (value[..8] + " \t\r\n" + value[8..]), "whitespace is skipped");
		Assert.IsFalse (MetadataBlockPictureProbe.IsPicture (value[..^4]), "a picture cut short is text");
	}

	static bool Oracle (string value)
	{
		byte[] decoded;
		try {
			decoded = Convert.FromBase64String (value);
		} catch (FormatException) {
			return false;
		}

		try {
			return FlacPicture.Read (decoded).IsSuccess;
		} catch (ArgumentOutOfRangeException) {
			// A length that wraps the offset arithmetic throws in Read: a full read keeps no text for it either.
			return true;
		}
	}

	static bool Pieces (string value, int size)
	{
		var probe = new MetadataBlockPictureProbe ();
		var bytes = Encoding.UTF8.GetBytes (value);
		for (var at = 0; at < bytes.Length; at += size)
			probe.Push (bytes.AsSpan (at, Math.Min (size, bytes.Length - at)));
		return probe.Finish ();
	}

	// A picture header with lengths near every boundary of Read, encoded, then damaged in one of several ways.
	static string Generate (Random random)
	{
		var mime = random.Next (4) == 0 ? 0 : random.Next (12);
		var description = random.Next (4) == 0 ? 0 : random.Next (12);
		var data = random.Next (40);
		var header = new byte[32 + mime + description + data];
		BinaryPrimitives.WriteUInt32BigEndian (header, 3);
		BinaryPrimitives.WriteUInt32BigEndian (header.AsSpan (4), Length (random, mime));
		BinaryPrimitives.WriteUInt32BigEndian (header.AsSpan (8 + mime), Length (random, description));
		BinaryPrimitives.WriteUInt32BigEndian (header.AsSpan (28 + mime + description), Length (random, data));
		var cut = random.Next (5) == 0 ? random.Next (header.Length + 1) : header.Length;
		var text = Convert.ToBase64String (header, 0, cut);
		return random.Next (6) switch {
			0 => text.Insert (random.Next (text.Length + 1), " \t\r\n\v="[random.Next (6)].ToString ()),
			1 when text.Length > 0 => text.Remove (random.Next (text.Length), 1),
			2 when text.Length > 0 => text[..^1] + "ABCDQRST+/=!é"[random.Next (13)],
			_ => text
		};
	}

	// The true length, or one of the values the offset checks turn on.
	static uint Length (Random random, int actual) => random.Next (6) switch {
		0 => (uint)actual + 1,
		1 => (uint)Math.Max (0, actual - 1),
		2 => int.MaxValue,
		3 => (uint)int.MaxValue - (uint)random.Next (40),
		4 => uint.MaxValue - (uint)random.Next (4),
		_ => (uint)actual
	};
}
