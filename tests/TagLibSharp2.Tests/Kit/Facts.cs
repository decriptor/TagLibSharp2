// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Collections;
using System.Reflection;
using System.Text;
using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// A deep, reflection-based description of everything a read returned, for comparing two reads of the same file.
/// </summary>
/// <remarks>
/// With <c>withoutPictures</c>, members whose name holds "Picture", "Cover" or "Artwork" are left out, and so are
/// the picture items of the two formats that keep them in a general item list: an APEv2 binary item whose key
/// starts with "Cover Art" (APEv2 item types, https://wiki.hydrogenaud.io/index.php?title=APE_Tag_Item), and an
/// ASF <c>WM/Picture</c> descriptor (ASF Extended Content Description, Microsoft WM/Picture attribute). The raw
/// bytes of an AIFF ID3 chunk are left out too: they hold the tag, pictures included. A tag that holds nothing is
/// written as no tag, since a skip read leaves out a tag that held only pictures.
/// </remarks>
public static class Facts
{
	const int MaxDepth = 5;

	static readonly HashSet<string> Ignored = new (StringComparer.Ordinal) {
		"SourcePath", "PicturesLoaded", "IsDisposed",
	};

	/// <summary>Describes <paramref name="value"/>, every public property, recursively.</summary>
	public static string Of (object? value, bool withoutPictures)
	{
		var text = new StringBuilder ();
		Write (text, value, 0, withoutPictures, new HashSet<object> (ReferenceEqualityComparer.Instance));
		return text.ToString ();
	}

	/// <summary>The first character where two descriptions differ, with some context, for a failure message.</summary>
	public static string FirstDifference (string expected, string actual)
	{
		var at = 0;
		while (at < expected.Length && at < actual.Length && expected[at] == actual[at])
			at++;
		var from = Math.Max (0, at - 80);
		static string Cut (string text, int from) => text.Substring (from, Math.Min (200, text.Length - from));
		return $"at {at}:\n  expected …{Cut (expected, from)}\n  actual   …{Cut (actual, from)}";
	}

	static bool IsPictureMember (string name) =>
		name.Contains ("Picture", StringComparison.OrdinalIgnoreCase)
		|| name.Contains ("Cover", StringComparison.OrdinalIgnoreCase)
		|| name.Contains ("Artwork", StringComparison.OrdinalIgnoreCase);

	// AiffFile.AllChunks holds each chunk's raw bytes. A skip read's ID3 chunk holds the tag without its picture
	// frames, so its bytes and sizes are picture-bearing; the parsed tag is compared instead.
	static bool IsPictureBearing (object owner, string member) =>
		owner is TagLibSharp2.Aiff.AiffChunk { FourCC: "ID3 " or "ID3" or "id3 " } && member is "Data" or "Size" or "TotalSize";

	static bool IsPictureItem (object item) => item switch {
		ApeTagItem ape => ape.ItemType == ApeItemType.Binary && ape.Key.StartsWith ("Cover Art", StringComparison.OrdinalIgnoreCase),
		AsfDescriptor asf => string.Equals (asf.Name, "WM/Picture", StringComparison.OrdinalIgnoreCase),
		_ => false
	};

	static void Write (StringBuilder text, object? value, int depth, bool withoutPictures, HashSet<object> seen)
	{
		switch (value) {
			case null:
				text.Append ("null");
				return;
			case string s:
				text.Append ('"').Append (s).Append ('"');
				return;
			case bool or char or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal:
				text.Append (Convert.ToString (value, System.Globalization.CultureInfo.InvariantCulture));
				return;
			case Enum e:
				text.Append (e);
				return;
			case TimeSpan t:
				text.Append (t.Ticks);
				return;
			case DateTime d:
				text.Append (d.Ticks);
				return;
			case DateTimeOffset o:
				text.Append (o.UtcTicks);
				return;
			case Guid g:
				text.Append (g);
				return;
			case byte[] bytes:
				text.Append ("bytes[").Append (Convert.ToHexString (bytes)).Append (']');
				return;
			case BinaryData data:
				text.Append ("data[").Append (Convert.ToHexString (data.Span)).Append (']');
				return;
			case ReadOnlyMemory<byte> memory:
				text.Append ("memory[").Append (Convert.ToHexString (memory.Span)).Append (']');
				return;
		}

		// A tag that holds nothing reads the same as no tag: a skip read leaves out a tag that held only pictures.
		if (withoutPictures && depth > 0 && value is Tag { IsEmpty: true } && value is not CombinedTag) {
			text.Append ("null");
			return;
		}

		var type = value.GetType ();
		if (depth > MaxDepth) {
			text.Append ('~').Append (type.Name);
			return;
		}

		if (!type.IsValueType && !seen.Add (value)) {
			text.Append ("@seen");
			return;
		}

		if (value is IDictionary dictionary) {
			text.Append ('{');
			foreach (var entry in dictionary.Cast<DictionaryEntry> ().OrderBy (e => e.Key.ToString (), StringComparer.Ordinal)) {
				if (withoutPictures && entry.Value is not null && IsPictureItem (entry.Value))
					continue;
				Write (text, entry.Key, depth + 1, withoutPictures, seen);
				text.Append (':');
				Write (text, entry.Value, depth + 1, withoutPictures, seen);
				text.Append (',');
			}

			text.Append ('}');
			return;
		}

		if (value is IEnumerable items) {
			text.Append ('[');
			foreach (var item in items) {
				if (withoutPictures && item is not null && IsPictureItem (item))
					continue;
				Write (text, item, depth + 1, withoutPictures, seen);
				text.Append (',');
			}

			text.Append (']');
			return;
		}

		text.Append (type.Name).Append ('{');
		foreach (var property in type.GetProperties (BindingFlags.Public | BindingFlags.Instance).OrderBy (p => p.Name, StringComparer.Ordinal)) {
			if (property.GetIndexParameters ().Length > 0 || property.PropertyType.IsByRefLike || Ignored.Contains (property.Name))
				continue;
			if (withoutPictures && (IsPictureMember (property.Name) || IsPictureBearing (value, property.Name)))
				continue;
			text.Append (property.Name).Append ('=');
			object? member;
			try {
				member = property.GetValue (value);
			} catch (TargetInvocationException ex) {
				text.Append ("threw ").Append (ex.InnerException?.GetType ().Name).Append (';');
				continue;
			}

			Write (text, member, depth + 1, withoutPictures, seen);
			text.Append (';');
		}

		text.Append ('}');
	}
}
