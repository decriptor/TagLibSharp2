// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using System.Xml;
using static TagLibSharp2.Image.MirrorFields;

namespace TagLibSharp2.Image.Xmp;

/// <summary>
/// Reads one field's value from the text of an XMP packet with an XML reader, so every entity and character
/// reference is decoded (XML 1.0 §4.1, §4.6). The property is the first one, as an attribute or a child element, of
/// a top-level <c>rdf:Description</c> (XMP Part 1 §7.4, §7.5). A language alternative gives its
/// <c>x-default</c> item, else its first item (XMP Part 1 §7.9); a simple property gives its text.
/// </summary>
static class XmpValues
{
	/// <returns>The value, or null when the packet holds none or is not well-formed XML.</returns>
	public static string? Read (string packet, MirrorField field)
	{
		var (start, end) = XmlText.PacketXml (packet);
		try {
			using var reader = XmlReader.Create (new StringReader (packet.Substring (start, end - start)), XmpProperties.ReaderSettings ());
			var value = Scan (reader, field);
			// The rest of the packet is read too: a packet that is not well-formed holds no value for exiv2, which
			// drops it, or for exiftool, which reports a format error and shows no XMP title (measured, 13.55).
			while (reader.Read ()) {
			}

			return value;
		} catch (XmlException) {
			return null;
		}
	}

	static string? Scan (XmlReader reader, MirrorField field)
	{
		var descriptionDepth = -1;
		while (reader.Read ()) {
			if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == descriptionDepth) {
				descriptionDepth = -1;
				continue;
			}

			if (reader.NodeType != XmlNodeType.Element)
				continue;
			if (descriptionDepth < 0) {
				if (reader.LocalName != "Description" || reader.NamespaceURI != XmpProperties.RdfNamespace)
					continue;
				if (reader.GetAttribute (field.XmpName, field.XmpNamespace) is string attribute)
					return attribute;
				if (!reader.IsEmptyElement)
					descriptionDepth = reader.Depth;
				continue;
			}

			if (reader.Depth == descriptionDepth + 1 && reader.LocalName == field.XmpName && reader.NamespaceURI == field.XmpNamespace)
				return reader.IsEmptyElement ? null : Property (reader);
		}

		return null;
	}

	// The reader is on the property's start tag. Its x-default item, else its first item, else its own text.
	static string? Property (XmlReader reader)
	{
		var depth = reader.Depth;
		var text = new StringBuilder ();
		string? first = null;
		while (reader.Read () && reader.Depth > depth) {
			if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && reader.Depth == depth + 1) {
				text.Append (reader.Value);
				continue;
			}

			if (reader.NodeType != XmlNodeType.Element || reader.Depth != depth + 2 || reader.LocalName != "li" || reader.NamespaceURI != XmpProperties.RdfNamespace)
				continue;
			var lang = reader.XmlLang;
			var item = reader.IsEmptyElement ? "" : Item (reader);
			if (lang == "x-default")
				return item;
			first ??= item;
		}

		return first ?? (text.Length > 0 ? text.ToString () : null);
	}

	// The text of an item, read to its end tag.
	static string Item (XmlReader reader)
	{
		var depth = reader.Depth;
		var text = new StringBuilder ();
		while (reader.Read () && reader.Depth > depth) {
			if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
				text.Append (reader.Value);
		}

		return text.ToString ();
	}
}
