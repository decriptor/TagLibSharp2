// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Asf;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// An edit keeps the field order (#287), in the Metadata Library Object (ASF §4.8) as in the Extended Content
/// Description: the second and later values of an attribute, which Windows writes as file-level library records, are
/// written where the attribute's records were.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public sealed class AsfLibraryOrderTests
{
	static readonly string[] GenreThenComposer = ["WM/Genre=J2", "WM/Composer=C2"];

	[TestMethod]
	public void NewValues_OfAnAttributeWithLibraryRecords_KeepTheirPlace ()
	{
		var tag = new AsfTag { Genres = ["G1", "G2"], Composers = ["C1", "C2"] };

		tag.Genres = ["J1", "J2"];

		CollectionAssert.AreEqual (
			GenreThenComposer,
			tag.LibraryRecords!.Select (r => r.Name + "=" + r.Text).ToArray ());
	}
}
