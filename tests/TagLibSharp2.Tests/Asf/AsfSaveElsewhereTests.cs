// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// An ASF save to another path leaves the object describing its source (contract suite round 3, R3): a second save
/// elsewhere writes what a fresh read of the source, given both edits, writes.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfSaveElsewhereTests
{
	static readonly string[] Edits = ["title-null", "custom", "title", "clear"];
	static readonly bool[] Titled = [true, false];

	public static IEnumerable<object[]> Pairs =>
		from first in Edits
		from second in Edits
		from titled in Titled
		select new object[] { titled, first, second };

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void SaveElsewhereTwice_IsTheFreshReadsSave (bool titled, string first, string second)
	{
		var source = titled ? AsfTestBuilder.CreateMinimalWma (title: "Title") : AsfTestBuilder.CreateMinimalWma ();
		SaveElsewhere.AssertSecondSaveIsFresh (source, ".wma", file => Apply (file, first), file => Apply (file, second),
			$"titled {titled}: {first}, then {second}");
	}

	static void Apply (IMediaFile file, string step)
	{
		var tag = file.Tag!;
		switch (step) {
			case "title-null": tag.Title = null; break;
			case "custom": tag.SetCustomField ("MYFIELD", "c1"); break;
			case "title": tag.Title = "T2"; break;
			default: tag.Clear (); break;
		}
	}
}
