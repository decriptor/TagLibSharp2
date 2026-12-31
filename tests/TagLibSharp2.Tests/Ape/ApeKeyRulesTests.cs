// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Ape;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// Every entry point applies the same APEv2 key rules (https://wiki.hydrogenaud.io/index.php?title=APE_key):
/// creating an item, parsing one, and the custom field API. A key is 2 to 255 characters from 0x20 to 0x7E, and is
/// not ID3, TAG, OggS or MP+, in any case. A key that breaks a rule is refused with the rule it breaks, a different
/// message for each (implementation guide, library rule 9: "Every refusal returns its own error message").
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public class ApeKeyRulesTests
{
	/// <summary>
	/// Each key with why it is refused, or null when it is valid. A key from a file is one byte a character, so the é
	/// of Café is the byte 0xE9.
	/// </summary>
	[TestMethod]
	[DataRow ("AB", null)]
	[DataRow ("XY", null)]
	[DataRow ("Title", null)]
	[DataRow ("ID3X", null)]
	[DataRow ("Tilde~", null)]
	[DataRow ("", "APE item key too short: 0 chars, minimum is 2")]
	[DataRow ("A", "APE item key too short: 1 chars, minimum is 2")]
	[DataRow ("X", "APE item key too short: 1 chars, minimum is 2")]
	[DataRow ("ID3", "APE item key 'ID3' is reserved and cannot be used")]
	[DataRow ("TAG", "APE item key 'TAG' is reserved and cannot be used")]
	[DataRow ("tag", "APE item key 'TAG' is reserved and cannot be used")]
	[DataRow ("OggS", "APE item key 'OggS' is reserved and cannot be used")]
	[DataRow ("OGGS", "APE item key 'OggS' is reserved and cannot be used")]
	[DataRow ("oggs", "APE item key 'OggS' is reserved and cannot be used")]
	[DataRow ("MP+", "APE item key 'MP+' is reserved and cannot be used")]
	[DataRow ("Mp+", "APE item key 'MP+' is reserved and cannot be used")]
	[DataRow ("mp+", "APE item key 'MP+' is reserved and cannot be used")]
	[DataRow ("Tab\tKey", "APE item key contains invalid character: 0x09")]
	[DataRow ("Key\u0001Name", "APE item key contains invalid character: 0x01")]
	[DataRow ("Title\u0001", "APE item key contains invalid character: 0x01")]
	[DataRow ("Del\u007F", "APE item key contains invalid character: 0x7F")]
	[DataRow ("Café", "APE item key contains invalid character: 0xE9")]
	public void KeyRules_AgreeAcrossEntryPoints (string key, string? refusal)
	{
		var valid = refusal is null;
		var parsed = ApeTagItem.Parse (RawItem (Encoding.Latin1.GetBytes (key)));

		Assert.AreEqual (valid, ApeTagItem.IsValidKey (key));
		Assert.AreEqual (valid, TryCreate (key));
		Assert.AreEqual (valid, new ApeTag ().SetCustomField (key, "v"));
		Assert.AreEqual (valid, parsed.IsSuccess);
		Assert.AreEqual (refusal, parsed.Error);
		Assert.AreEqual (valid, Measures (RawItem (Encoding.Latin1.GetBytes (key))));
		if (valid) {
			Assert.AreEqual (key, parsed.Item!.Key);
			AssertCustomFieldRoundTrips (key);
		}
	}

	[TestMethod]
	public void KeyRules_LengthBoundsAgreeAcrossEntryPoints ()
	{
		foreach (var (length, refusal) in new[] { (255, null), (256, "APE item key too long: 256 chars, maximum is 255") }) {
			var valid = refusal is null;
			var key = new string ('K', length);
			var parsed = ApeTagItem.Parse (RawItem (Encoding.ASCII.GetBytes (key)));

			Assert.AreEqual (valid, ApeTagItem.IsValidKey (key));
			Assert.AreEqual (valid, TryCreate (key));
			Assert.AreEqual (valid, parsed.IsSuccess);
			Assert.AreEqual (refusal, parsed.Error);
			Assert.AreEqual (valid, Measures (RawItem (Encoding.ASCII.GetBytes (key))));
			Assert.AreEqual (valid, new ApeTag ().SetCustomField (key, "v"));

			// A tag that holds the item reads it when its key is the longest one, and is refused when it is longer.
			var tag = ApeTag.Parse (TestBuilders.Ape.CreateItemTag (true, [(key, 0, "value"u8.ToArray ())]));
			Assert.AreEqual (valid, tag.IsSuccess, tag.Error);
			if (valid) {
				Assert.AreEqual (key, parsed.Item!.Key);
				Assert.AreEqual ("value", tag.Tag!.GetValue (key));
				AssertCustomFieldRoundTrips (key);
			}
		}
	}

	/// <summary>The non-copying item check a tag placement uses, from its window only.</summary>
	static bool Measures (byte[] item) =>
		ApeTagItem.TryMeasure (item.AsSpan (0, Math.Min (item.Length, ApeTagItem.MeasureWindow)), item.Length, out _);

	/// <summary>
	/// A field SetCustomField accepts renders as an item that the measure and the tag parser accept, and reads back.
	/// </summary>
	static void AssertCustomFieldRoundTrips (string key)
	{
		var tag = new ApeTag ();
		Assert.IsTrue (tag.SetCustomField (key, "v1", "v2"));
		var rendered = tag.Render ().ToArray ();

		var parsed = ApeTag.Parse (rendered);
		Assert.IsTrue (parsed.IsSuccess, parsed.Error);
		CollectionAssert.AreEqual (V1V2, parsed.Tag!.GetCustomField (key).ToArray ());

		// Render writes the one item and a 32-byte footer (APEv2 tag layout, no header).
		var items = rendered.AsSpan (0, rendered.Length - 32);
		Assert.IsTrue (ApeTagItem.TryMeasure (items[..Math.Min (items.Length, ApeTagItem.MeasureWindow)], items.Length, out var consumed),
			$"the measure refuses the item SetCustomField wrote for '{key}'");
		Assert.AreEqual (items.Length, consumed);
	}

	static readonly string[] V1V2 = ["v1", "v2"];

	static bool TryCreate (string key)
	{
		try {
			ApeTagItem.CreateText (key, "v");
			return true;
		} catch (ArgumentException refused) when (refused.GetType () == typeof (ArgumentException)) {
			return false;
		}
	}

	// A text item whose key is these bytes, which need not be a valid key, and whose value is "v".
	static byte[] RawItem (byte[] key) => TestBuilders.Ape.CreateItem (key, 0, "v"u8.ToArray ());
}
