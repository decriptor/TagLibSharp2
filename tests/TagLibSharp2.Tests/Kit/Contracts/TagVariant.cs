// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// One tag a file can be written through: the file's unified view (<see cref="IMediaFile.Tag"/>), each tag it stores
/// as it was read, each stored tag replaced by a new one, and an ID3v2 tag at each version the library writes. Found
/// from the file type's public properties of a <see cref="Tag"/> subtype, so a format that gains a stored tag joins
/// the read-back contract with no edit here.
/// </summary>
public sealed class TagVariant
{
	/// <summary>The ID3v2 versions the library writes; v2.2 is read only.</summary>
	public static readonly Id3v2Version[] WrittenId3v2Versions = [Id3v2Version.V23, Id3v2Version.V24];

	readonly Func<IMediaFile, Tag?> _select;
	readonly Func<IMediaFile, Tag?> _read;

	TagVariant (string name, Func<IMediaFile, Tag?> select, Func<IMediaFile, Tag?> read, bool createsTag = false)
	{
		Name = name;
		CreatesTag = createsTag;
		_select = select;
		_read = read;
	}

	/// <summary>The variant's name: <c>view</c>, a property's name, or the name then <c>.new</c> or the ID3v2 version.</summary>
	public string Name { get; }

	/// <summary>Whether <see cref="Select"/> gives the file a new tag, rather than taking the one it has.</summary>
	public bool CreatesTag { get; }

	/// <summary>The view, which every file that can store text has.</summary>
	public static TagVariant View { get; } = new ("view", file => file.Tag, file => file.Tag);

	/// <summary>Every variant of a file of <paramref name="fileType"/>, the view first.</summary>
	public static IReadOnlyList<TagVariant> Of (Type fileType)
	{
		var variants = new List<TagVariant> { View };
		foreach (var store in StoredTags (fileType)) {
			Tag? Read (IMediaFile file) => (Tag?)store.GetValue (file);
			variants.Add (new (store.Name, Read, Read));
			if (store.GetSetMethod () is null)
				continue;
			if (store.PropertyType == typeof (Id3v2Tag)) {
				foreach (var version in WrittenId3v2Versions)
					variants.Add (new ($"{store.Name}.v{(int)version}", file => Assign (store, file, new Id3v2Tag (version)), Read, createsTag: true));
			} else if (store.PropertyType.GetConstructor (Type.EmptyTypes) is { } create)
				variants.Add (new (store.Name + ".new", file => Assign (store, file, (Tag)create.Invoke (null)), Read, createsTag: true));
		}

		return variants;
	}

	/// <summary>The variant of <paramref name="fileType"/> named <paramref name="name"/>.</summary>
	public static TagVariant Named (Type fileType, string name) => Of (fileType).Single (variant => variant.Name == name);

	/// <summary>
	/// The public properties of <paramref name="fileType"/> that hold a tag the file stores: each of a <see cref="Tag"/>
	/// subtype, but not one typed <see cref="Tag"/> itself, which is the view.
	/// </summary>
	public static IEnumerable<PropertyInfo> StoredTags (Type fileType) =>
		fileType.GetProperties (BindingFlags.Public | BindingFlags.Instance)
			.Where (p => p.PropertyType != typeof (Tag) && typeof (Tag).IsAssignableFrom (p.PropertyType) && p.GetIndexParameters ().Length == 0)
			.OrderBy (p => p.Name, StringComparer.Ordinal);

	/// <summary>Whether <paramref name="file"/> can be written through this variant: it creates its tag, or the file has it.</summary>
	public bool AppliesTo (IMediaFile file) => CreatesTag || _read (file) is not null;

	/// <summary>Makes this variant the tag edits go to, and returns it, or null when the file has no such tag.</summary>
	public Tag? Select (IMediaFile file) => _select (file);

	/// <summary>This variant's tag on a file read back, or null when it has none.</summary>
	public Tag? ReadBack (IMediaFile file) => _read (file);

	/// <inheritdoc/>
	public override string ToString () => Name;

	static Tag Assign (PropertyInfo store, IMediaFile file, Tag tag)
	{
		store.SetValue (file, tag);
		return tag;
	}
}
