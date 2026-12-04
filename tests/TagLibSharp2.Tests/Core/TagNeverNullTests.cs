// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// An audio or video file's <see cref="IMediaFile.Tag"/> is not null before Dispose, whatever tags the caller removed:
/// every settable stored-tag property set to null (MP4's settable <c>Tag</c> included), and each <c>Remove…Tag</c> or <c>Remove…Comment</c> method called
/// (#236). The view then creates a tag on its first write.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class TagNeverNullTests
{
	public static IEnumerable<object[]> Formats => TaglessFixtures.All.Keys.Select (key => new object[] { key });

	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void EveryStoredTagRemoved_TagIsAViewThatTakesAWrite (string format)
	{
		var fixture = TaglessFixtures.All[format];
		var bytes = fixture.Build ();
		var file = (IMediaFile)MediaFile.ReadFromData (bytes, "file" + fixture.Extension).File!;

		var removed = RemoveEveryStoredTag (file);

		Assert.IsNotNull (file.Tag, $"{format}: Tag is null after removing {string.Join (", ", removed)}");
		file.Tag.Title = "Written";
		Assert.AreEqual ("Written", file.Tag.Title, format);
	}

	static List<string> RemoveEveryStoredTag (IMediaFile file)
	{
		var removed = new List<string> ();
		foreach (var property in file.GetType ().GetProperties (BindingFlags.Public | BindingFlags.Instance)) {
			if (!typeof (Tag).IsAssignableFrom (property.PropertyType) || property.SetMethod is not { IsPublic: true })
				continue;
			property.SetValue (file, null);
			removed.Add (property.Name);
		}

		foreach (var method in file.GetType ().GetMethods (BindingFlags.Public | BindingFlags.Instance)) {
			if (method.GetParameters ().Length != 0 || !method.Name.StartsWith ("Remove", StringComparison.Ordinal)
				|| !(method.Name.EndsWith ("Tag", StringComparison.Ordinal) || method.Name.EndsWith ("Comment", StringComparison.Ordinal)))
				continue;
			method.Invoke (file, null);
			removed.Add (method.Name + " ()");
		}

		return removed;
	}
}
