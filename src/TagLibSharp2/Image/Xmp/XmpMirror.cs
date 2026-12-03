// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;

namespace TagLibSharp2.Image.Xmp;

/// <summary>
/// Replaces each changed field's property in an XMP packet, or removes it when the field is null. A property the
/// packet does not hold is added only for the fields the caller names (the fields the packet is the store of), to
/// its first top-level <c>rdf:Description</c>. The property's own start and end tags (and so any namespace they
/// declare) are kept; only its content changes. A language alternative is written as one <c>x-default</c> item
/// (XMP Part 1 §7.9): the other languages are dropped, so that no reader shows an old title in its own language
/// after a set. Every other character of the packet is kept, in one forward pass.
/// </summary>
static class XmpMirror
{
	/// <summary>Characters the splice has written on this thread, for tests that pin it to one pass.</summary>
	[ThreadStatic]
	internal static long SpliceWrites;

	/// <param name="packet">The packet text.</param>
	/// <param name="tag">The tag whose changed fields are written.</param>
	/// <param name="carrier">Names the block in an error, such as "PNG XMP packet".</param>
	/// <param name="updated">The new packet, or <paramref name="packet"/> itself when nothing changed.</param>
	/// <param name="error">Why the packet cannot be updated.</param>
	/// <param name="add">The changed fields to add when the packet does not hold them.</param>
	/// <returns>False, with an error, when the packet is not well-formed XML or a value cannot be written as XML.</returns>
	internal static bool TryUpdate (string packet, ImageTag tag, string carrier, out string updated, out string? error, ImageStores add = ImageStores.None)
	{
		var (start, end) = XmlText.PacketXml (packet);
		if (start == 0 && end == packet.Length)
			return TrySplice (packet, tag, carrier, add, out updated, out error);

		// The byte order mark and the tail are not XML; they are copied back as they are.
		updated = packet;
		var xml = packet.Substring (start, end - start);
		if (!TrySplice (xml, tag, carrier, add, out var edited, out error))
			return false;
		if (!string.Equals (edited, xml, StringComparison.Ordinal))
			updated = Join (packet, start, edited, end);
		return true;
	}

	// The packet with its XML between start and end replaced.
	static string Join (string packet, int start, string xml, int end) =>
#if NETSTANDARD2_0 || NETSTANDARD2_1
		packet.Substring (0, start) + xml + packet.Substring (end);
#else
		string.Concat (packet.AsSpan (0, start), xml.AsSpan (), packet.AsSpan (end));
#endif

	static bool TrySplice (string packet, ImageTag tag, string carrier, ImageStores add, out string updated, out string? error)
	{
		updated = packet;
		var edits = new List<XmpEdit> ();
		var adding = Adding (tag, add);
		var target = adding.Count > 0 ? new XmpTarget () : null;
		if (!XmpProperties.TryFind (packet, tag, carrier, edits, target, out error))
			return false;
		adding.RemoveAll (field => edits.Exists (edit => edit.Field == field));
		if (adding.Count > 0) {
			if (!TryInsert (packet, tag, carrier, adding, target!, out var insert, out error))
				return false;
			edits.Add (insert);
		}

		if (edits.Count == 0)
			return true;

		// One forward pass: copy the text between edits, then each edit's replacement. Edits never overlap.
		edits.Sort ((a, b) => a.Start.CompareTo (b.Start));
		var builder = new StringBuilder (packet.Length + 64);
		var written = new HashSet<ImageStores> ();
		var at = 0;
		foreach (var edit in edits) {
			if (edit.Inserted is string inserted) {
				Append (builder, packet, at, edit.Start);
				Write (builder, inserted);
				at = edit.End;
				continue;
			}

			var value = tag.Field (edit.Field.Store);
			var keep = value is not null && written.Add (edit.Field.Store);
			if (keep && !XmlText.IsXmlText (value!)) {
				error = $"The {carrier} holds {edit.Field.Name}, and the new value has a character XML cannot store, so the copy there cannot be updated.";
				return false;
			}

			at = keep ? Replace (builder, packet, at, edit, value!) : Remove (builder, packet, at, edit);
		}

		Append (builder, packet, at, packet.Length);
		updated = builder.ToString ();
		if (!XmlText.IsWellFormed (updated)) {
			error = $"The {carrier} could not be updated: the edited packet is not well-formed XML.";
			return false;
		}

		return true;
	}

	// The changed fields with a value that the caller asks to add.
	static List<MirrorFields.MirrorField> Adding (ImageTag tag, ImageStores add) =>
		[.. MirrorFields.All.Where (field => (add & field.Store) != 0 && tag.Changed (field.Store) && tag.Field (field.Store) is not null)];

	// The added properties, as one edit: in the first top-level description, or in a new description at the end of
	// rdf:RDF when the packet has none.
	static bool TryInsert (string packet, ImageTag tag, string carrier, List<MirrorFields.MirrorField> fields, XmpTarget target, out XmpEdit insert, out string? error)
	{
		insert = null!;
		error = null;
		var spot = target.Description.Located ? target.Description : target.Rdf;
		if (!spot.Located) {
			var why = XmlText.IsWellFormed (packet) ? "has no rdf:RDF" : "is not well-formed XML";
			error = $"The {carrier} {why}, so {fields[0].Name} cannot be added to it.";
			return false;
		}

		var text = new StringBuilder (spot.Close.Length > 0 ? ">" : "");
		// A new description names the RDF namespace by a prefix, since rdf:about is an attribute (XML Namespaces 1.0
		// §6.2: the default namespace does not apply to attributes).
		var rdfPrefix = spot == target.Description ? spot.RdfPrefix : spot.RdfPrefix is { Length: > 0 } ? spot.RdfPrefix : "rdf";
		var newDescription = spot == target.Rdf ? $"{rdfPrefix}:Description" : null;
		if (newDescription is not null) {
			var declare = spot.RdfPrefix is { Length: > 0 } ? "" : $" xmlns:rdf=\"{XmpProperties.RdfNamespace}\"";
			text.Append ('<').Append (newDescription).Append (declare).Append (' ').Append (rdfPrefix).Append (":about=\"\">");
		}

		foreach (var field in fields) {
			var value = tag.Field (field.Store)!;
			if (!XmlText.IsXmlText (value)) {
				error = $"The new {field.Name} has a character XML cannot store, so it cannot be added to the {carrier}.";
				return false;
			}

			// A prefix in scope names the namespace. Otherwise the element declares its own (XML Namespaces 1.0 §5.1),
			// which also hides an outer binding of the same prefix to another namespace.
			var inScope = spot.Prefixes[field.XmpNamespace] is { Length: > 0 } found ? found : null;
			var name = (inScope ?? field.XmpPrefix) + ":" + field.XmpName;
			var declare = inScope is null ? $" xmlns:{field.XmpPrefix}=\"{field.XmpNamespace}\"" : "";
			text.Append ('<').Append (name).Append (declare).Append ('>').Append (PropertyContent (field, rdfPrefix, value)).Append ("</").Append (name).Append ('>');
		}

		if (newDescription is not null)
			text.Append ("</").Append (newDescription).Append ('>');
		text.Append (spot.Close);
		insert = new XmpEdit (fields[0], "", Attribute: false) { Start = spot.Start, End = spot.End, Inserted = text.ToString () };
		return true;
	}

	// Removed: an attribute takes the white space before it with it.
	static int Remove (StringBuilder builder, string packet, int at, XmpEdit edit)
	{
		Append (builder, packet, at, edit.Attribute ? edit.LeadStart : edit.Start);
		return edit.End;
	}

	static int Replace (StringBuilder builder, string packet, int at, XmpEdit edit, string value)
	{
		Append (builder, packet, at, edit.Start);
		if (edit.Attribute) {
			Write (builder, $"{edit.Name}=\"{XmlText.EscapeXml (value, attribute: true)}\"");
			return edit.End;
		}

		// The start tag, without rdf attributes that would contradict the new content.
		var tagAt = edit.Start;
		foreach (var (cutStart, cutEnd) in edit.Cuts) {
			Append (builder, packet, tagAt, cutStart);
			tagAt = cutEnd;
		}

		Append (builder, packet, tagAt, edit.StartTagEnd);
		Write (builder, edit.Empty ? ">" : "");
		Write (builder, PropertyContent (edit.Field, edit.RdfPrefix, value));
		if (edit.Empty)
			Write (builder, $"</{edit.Name}>");
		else
			Append (builder, packet, edit.ContentEnd, edit.End);
		return edit.End;
	}

	static void Append (StringBuilder builder, string text, int from, int to)
	{
		if (to <= from)
			return;
		builder.Append (text, from, to - from);
		SpliceWrites += to - from;
	}

	static void Write (StringBuilder builder, string text)
	{
		builder.Append (text);
		SpliceWrites += text.Length;
	}

	static string PropertyContent (MirrorFields.MirrorField field, string? rdfPrefix, string value)
	{
		var item = XmlText.EscapeXml (value, attribute: false);
		// The RDF namespace may have no prefix in scope at the property (a declaration on it can hide one);
		// then the container declares it as its default namespace.
		var rdf = rdfPrefix is null ? "" : rdfPrefix.Length == 0 ? "" : rdfPrefix + ":";
		var declare = rdfPrefix is null ? $" xmlns=\"{XmpProperties.RdfNamespace}\"" : "";
		return field.Ordered
			? $"<{rdf}Seq{declare}><{rdf}li>{item}</{rdf}li></{rdf}Seq>"
			: $"<{rdf}Alt{declare}><{rdf}li xml:lang=\"x-default\">{item}</{rdf}li></{rdf}Alt>";
	}
}
