// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The lengths of the files an object describes (#178), checked on the type itself where a file of the length in
/// question cannot be built in a test.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class SourceLengthTests
{
	// AtomicFileWriter reports a write of int.MaxValue bytes or more as int.MaxValue (FileWriteResult.BytesWritten is an
	// int), so that count does not give the length of the file. A span over native memory can be exactly that long.
	[TestMethod]
	public void Saved_TheCountOfALargeWrite_IsNotAFileItDescribes ()
	{
		var source = new SourceLength ();
		source.Record (100);

		source.Saved (FileWriteResult.Success (int.MaxValue));

		Assert.IsFalse (source.Describes (int.MaxValue));
		Assert.IsTrue (source.Describes (100));
	}

	[TestMethod]
	public void Saved_TheLargestExactCount_IsAFileItDescribes ()
	{
		var source = new SourceLength ();
		source.Record (100);

		source.Saved (FileWriteResult.Success (int.MaxValue - 1));

		Assert.IsTrue (source.Describes (int.MaxValue - 1));
	}

	// After a save over its source the object describes that file in place of the one it read (#179); the refusal
	// names it as such.
	[TestMethod]
	public void Refuse_AfterASaveOverTheSource_NamesTheFileItSaved ()
	{
		var source = new SourceLength ();
		source.Record (100);

		source.Rewrote (200);

		Assert.IsTrue (source.Describes (200));
		Assert.IsFalse (source.Describes (100));
		Assert.AreEqual (
			"Cannot save this MP3 file: the original data is 100 bytes, but the file it last saved over its source was 200 bytes.",
			source.Refuse ("MP3", 100)!.Value.Error);
	}

	// A later read-style record (a reader of the object) names the file read again.
	[TestMethod]
	public void Refuse_AfterARecord_NamesTheFileItRead ()
	{
		var source = new SourceLength ();
		source.Rewrote (200);

		source.Record (100);

		Assert.AreEqual (
			"Cannot save this MP3 file: the original data is 5 bytes, but the file it was read from was 100 bytes.",
			source.Refuse ("MP3", 5)!.Value.Error);
	}
}
