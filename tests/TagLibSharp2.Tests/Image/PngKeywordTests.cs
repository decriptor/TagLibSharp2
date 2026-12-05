// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Image.Png;

namespace TagLibSharp2.Tests.Image;

[TestClass]
public class PngKeywordTests
{
	// tEXt holds a Latin-1 value, iTXt anything else; PNG 3rd ed. §11.3.3 gives both the same Latin-1 keyword.
	[TestMethod]
	[DataRow ("tEXt", "Café", "Latin-1 value")]
	[DataRow ("iTXt", "Café", "日本")]
	[DataRow ("tEXt", "Größe", "Latin-1 value")]
	[DataRow ("iTXt", "Größe", "日本")]
	[DataRow ("tEXt", "ÿ", "Latin-1 value")]
	[DataRow ("iTXt", "ÿ", "日本")]
	[DataRow ("iTXt", "Creation Time", "日本")]
	public void Add_WritesTheKeywordAsLatin1AndReadsItBack (string type, string keyword, string value)
	{
		var builder = new BinaryDataBuilder ();

		Assert.IsTrue (PngText.Add (builder, keyword, value));

		var chunk = builder.ToBinaryData ().ToArray ();
		Assert.AreEqual (type, Encoding.ASCII.GetString (chunk, 4, 4));
		var payload = chunk.AsSpan (8, chunk.Length - 12);
		Assert.IsTrue (PngText.TryKeyword (payload, out var read, out _));
		Assert.AreEqual (keyword, read);
		CollectionAssert.AreEqual (Encoding.GetEncoding ("ISO-8859-1").GetBytes (keyword), payload.Slice (0, keyword.Length).ToArray ());
	}

	[TestMethod]
	[DataRow ("日本")]
	[DataRow ("")]
	[DataRow (" Title")]
	[DataRow ("Title ")]
	[DataRow ("Two  Spaces")]
	[DataRow ("Tab\tKey")]
	[DataRow ("Del\u007F")]
	[DataRow ("C1\u0080")]
	public void Add_RefusesAKeywordTheChunkCannotHold (string keyword)
	{
		foreach (var value in new[] { "Latin-1", "日本" }) {
			var builder = new BinaryDataBuilder ();

			Assert.IsFalse (PngText.Add (builder, keyword, value));
			Assert.AreEqual (0, builder.ToBinaryData ().Length);
		}
	}

	[TestMethod]
	public void Add_RefusesAKeywordOf80CharactersAndKeepsOneOf79 ()
	{
		Assert.IsFalse (PngText.Add (new BinaryDataBuilder (), new string ('k', 80), "日本"));
		Assert.IsTrue (PngText.Add (new BinaryDataBuilder (), new string ('k', 79), "日本"));
	}
}
