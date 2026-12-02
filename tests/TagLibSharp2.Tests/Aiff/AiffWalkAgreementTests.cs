// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Aiff;

/// <summary>
/// The AIFF twin of <see cref="Riff.RiffWalkAgreementTests"/> (#197): a read from memory and a read from a stream walk
/// the same IFF chunks by one rule, a chunk's bytes present up to its size and never past the end of the FORM. Every
/// chunk kind (COMM, SSND, NAME, one no reader knows), last in the form or not, is given a size below its bytes, past
/// them, past <see cref="int.MaxValue"/> or 0xFFFFFFFF, with and without bytes after the form, in a FORM of its true
/// size, the placeholder, 0, 4, 12 (the review's aif-form-0.aif and its siblings), half its size or larger than the
/// file: the ten entry points must read the same file.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Aiff")]
public sealed class AiffWalkAgreementTests
{
	static readonly string[] Chunks = ["COMM", "SSND", "NAME", "junk"];

	static readonly string[] Sizes = ["below", "+1", "+1000", "0x7FFFFFFF", "0x80000000", "0xFFFFFFFF"];

	static readonly string[] Forms = ["exact", "placeholder", "0", "4", "12", "half", "larger"];

	static readonly bool[] Booleans = [false, true];

	public static IEnumerable<object[]> Rows () =>
		from chunk in Chunks
		from last in Booleans
		from size in Sizes
		from trailing in Booleans
		from form in Forms
		select new object[] { chunk, last, size, trailing, form };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void ChunkAndFormSizes_ReadTheSameOnEveryEntryPoint (string chunk, bool last, string size, bool trailing, string form)
	{
		var bytes = Aiff (chunk, last, size, trailing, form);

		var reads = ReadEverywhere (bytes);

		EntryAgreement.AssertAgree (reads, "read");
	}

	// The rule itself, not only agreement: a chunk past the FORM's end is not read (a FORM that ends after SSND leaves
	// the NAME after it unread), and a FORM larger than the file reads every chunk.
	[TestMethod]
	public void FormEnd_BoundsTheChunks ()
	{
		var nameOutside = Aiff ("NAME", last: true, "+1", trailing: false, "exact");
		BinaryPrimitives.WriteUInt32BigEndian (nameOutside.AsSpan (4), (uint)(nameOutside.Length - 8 - 8 - 6));
		var larger = Aiff ("NAME", last: true, "+1", trailing: false, "larger");

		foreach (var read in ReadEverywhere (nameOutside))
			Assert.EndsWith (": 10000000/8000/1/", read);
		foreach (var read in ReadEverywhere (larger))
			Assert.EndsWith ("/8000/1/Title", read);
	}

	static string[] ReadEverywhere (byte[] bytes) =>
		EntryAgreement.ReadEverywhere (bytes, "/clip.aif", data => AiffFile.Read (data).File, (path, files) => AiffFile.ReadFromFile (path, files).File);

	// COMM (mono, 8,000 frames, 8 bits, 8,000 Hz: one second), SSND (offset and block size, then 8,000 bytes), NAME
	// ("Title", odd, so padded) and a chunk no reader knows. The chunk under test goes last or stays in the middle;
	// then its size and the FORM's size are set.
	internal static byte[] Aiff (string target, bool last, string size, bool trailing, string form)
	{
		var order = new List<string> { "COMM", "SSND", "NAME", "junk" };
		order.Remove (target);
		if (last)
			order.Add (target);
		else
			order.Insert (1, target);

		using var body = new MemoryStream ();
		body.Write ("AIFF"u8);
		var sizeAt = -1;
		var trueSize = 0;
		foreach (var id in order) {
			var payload = Payload (id);
			if (id == target) {
				sizeAt = (int)body.Position + 4;
				trueSize = payload.Length;
			}

			var header = new byte[8];
			System.Text.Encoding.ASCII.GetBytes (id).CopyTo (header, 0);
			BinaryPrimitives.WriteUInt32BigEndian (header.AsSpan (4), (uint)payload.Length);
			body.Write (header);
			body.Write (payload);
			if ((payload.Length & 1) != 0)
				body.WriteByte (0);
		}

		var formBytes = body.ToArray ();
		var declared = size switch {
			"below" => (uint)(trueSize - 1),
			"+1" => (uint)(trueSize + 1),
			"+1000" => (uint)(trueSize + 1000),
			_ => Convert.ToUInt32 (size, 16),
		};
		BinaryPrimitives.WriteUInt32BigEndian (formBytes.AsSpan (sizeAt), declared);

		byte[] aiff = [.. "FORM"u8, .. new byte[4], .. formBytes, .. trailing ? Enumerable.Repeat ((byte)0x33, 128) : []];
		var formSize = form switch {
			"placeholder" => uint.MaxValue,
			"0" => 0u,
			"4" => 4u,
			"12" => 12u,
			"half" => (uint)(formBytes.Length / 2),
			"larger" => (uint)(formBytes.Length + 1000),
			_ => (uint)formBytes.Length,
		};
		BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (4), formSize);
		return aiff;
	}

	static byte[] Payload (string id) => id switch {
		// channels, frames, bits, then 8,000 Hz as an 80-bit extended real: exponent 16383 + 12, mantissa 8000 / 2^12.
		"COMM" => [0, 1, 0, 0, 0x1F, 0x40, 0, 8, 0x40, 0x0B, 0xFA, 0, 0, 0, 0, 0, 0, 0],
		"SSND" => [0, 0, 0, 0, 0, 0, 0, 0, .. Enumerable.Range (0, 8000).Select (i => (byte)(i * 7))],
		"NAME" => [.. "Title"u8],
		_ => [.. Enumerable.Repeat ((byte)0x5A, 10)],
	};
}
