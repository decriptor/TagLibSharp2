// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// One edit a caller makes to a file object: a field, the pictures, a custom field, a value written back as it was
/// read, a clear, or a stored tag removed or replaced. The same edit applied to two objects that describe the same file
/// leaves them describing the same file, so a save of each must write the same bytes. The stored-tag edits are found
/// from the file type (<see cref="TagVariant.StoredTags"/>), so a format that gains a stored tag is edited with no
/// change here.
/// </summary>
public sealed class Edit
{
	/// <summary>A JPEG with a distinctive body.</summary>
	public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0, 0xA5, 0x5A, 0xFF, 0xD9];

	/// <summary>The start of a PNG file.</summary>
	public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0];

	readonly Action<IMediaFile> _apply;

	Edit (string name, Action<IMediaFile> apply)
	{
		Name = name;
		_apply = apply;
	}

	/// <summary>The edit's name, as rows and logs give it.</summary>
	public string Name { get; }

	/// <summary>The custom-field name <paramref name="tag"/> stores: a RIFF INFO list takes a four-character code.</summary>
	public static string CustomField (Tag tag) => tag is RiffInfoTag ? "MYFL" : "MYFIELD";

	/// <summary>The edits every file with a tag takes, whatever its format.</summary>
	public static IReadOnlyList<Edit> Common { get; } = [
		new ("none", _ => { }),
		new ("title", file => WithTag (file, tag => tag.Title = "T2")),
		// Longer than any padding, so the structure holding it grows or moves.
		new ("title-long", file => WithTag (file, tag => tag.Title = new string ('L', 3000))),
		new ("title-null", file => WithTag (file, tag => tag.Title = null)),
		new ("performers", file => WithTag (file, tag => tag.Performers = ["P1", "P2"])),
		new ("picture", file => WithTag (file, tag => tag.Pictures = [Picture (Jpeg, "image/jpeg", PictureType.FrontCover)])),
		new ("pictures-two", file => WithTag (file, tag => tag.Pictures = [Picture (Png, "image/png", PictureType.BackCover), Picture (Jpeg, "image/jpeg", PictureType.FrontCover)])),
		new ("pictures-none", file => WithTag (file, tag => tag.Pictures = [])),
		new ("custom", file => WithTag (file, tag => tag.SetCustomField (CustomField (tag), "c1"))),
		new ("custom-remove", file => WithTag (file, tag => tag.RemoveCustomField (CustomField (tag)))),
		new ("writeback", file => WithTag (file, tag => {
			tag.Title = tag.Title;
			tag.Artist = tag.Artist;
			tag.Album = tag.Album;
			tag.Pictures = tag.Pictures;
		})),
		new ("clear", file => WithTag (file, tag => tag.Clear ())),
	];

	/// <summary>Every edit a file of <paramref name="fileType"/> takes: <see cref="Common"/>, then its stored-tag edits.</summary>
	public static IReadOnlyList<Edit> For (Type fileType)
	{
		var edits = new List<Edit> (Common);
		foreach (var store in TagVariant.StoredTags (fileType).Where (store => store.GetSetMethod () is not null)) {
			edits.Add (new ("drop:" + store.Name, file => store.SetValue (file, null)));
			if (store.PropertyType == typeof (Id3v2Tag)) {
				foreach (var version in TagVariant.WrittenId3v2Versions)
					edits.Add (new ($"new:{store.Name}.v{(int)version}", file => store.SetValue (file, new Id3v2Tag (version) { Title = "New", Artist = "A" })));
			} else if (store.PropertyType.GetConstructor (Type.EmptyTypes) is { } create)
				edits.Add (new ("new:" + store.Name, file => store.SetValue (file, Titled ((Tag)create.Invoke (null)))));
		}

		return edits;
	}

	/// <summary>
	/// An edit that sets one <see cref="Tag"/> member to one of the values a caller gives it: the member's sample
	/// (<see cref="TagMemberSamples.Sample"/>), its cleared value, an empty string, or a long one. Chosen by
	/// <paramref name="random"/>, so a seed repeats it.
	/// </summary>
	public static Edit RandomMember (Random random)
	{
		var members = TagMemberSamples.Settable;
		var member = members[random.Next (members.Count)];
		var choice = random.Next (4);
		object? value = choice switch {
			0 => TagMemberSamples.Sample (member),
			1 => TagMemberSamples.Cleared (member),
			_ when member.PropertyType != typeof (string) => TagMemberSamples.Sample (member),
			2 => "",
			_ => new string ('m', 1 + random.Next (2000)),
		};
		var label = value is string text && text.Length > 12 ? $"string[{text.Length}]" : TagMemberSamples.Describe (value);
		return new ($"set:{member.Name}={label}", file => WithTag (file, tag => member.SetValue (tag, value)));
	}

	/// <summary>The edit of <paramref name="fileType"/> named <paramref name="name"/>.</summary>
	public static Edit Named (Type fileType, string name) => For (fileType).Single (edit => edit.Name == name);

	/// <summary>Applies the edit to <paramref name="file"/>.</summary>
	public void Apply (IMediaFile file) => _apply (file);

	/// <inheritdoc/>
	public override string ToString () => Name;

	/// <summary>A picture of <paramref name="data"/>.</summary>
	public static IPicture Picture (byte[] data, string mimeType, PictureType type) => new PictureFrame (mimeType, type, "", new BinaryData (data));

	static Tag Titled (Tag tag)
	{
		tag.Title = "New";
		return tag;
	}

	// A file whose format stores no text (an image without a text store) has no tag; the edit leaves it as it is.
	static void WithTag (IMediaFile file, Action<Tag> edit)
	{
		if (file.Tag is { } tag)
			edit (tag);
	}
}
