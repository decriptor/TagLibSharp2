// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers;
using TagLibSharp2.Ape;

namespace TagLibSharp2.Core;

/// <summary>
/// Drops a picture payload without keeping it.
/// </summary>
internal static class PictureSkip
{
	/// <summary>Returned when a save is asked for a file whose pictures were not loaded.</summary>
	public const string SaveRefused =
		"Cannot save because pictures were not loaded. Read the file again without SkipPictures.";

	/// <summary>
	/// Advances <paramref name="count"/> bytes. A seekable stream seeks. Any other stream
	/// is read into a rented buffer that is returned.
	/// </summary>
	public static void Discard (Stream stream, long count)
	{
		if (count <= 0)
			return;

		if (stream.CanSeek) {
			var position = stream.Position;
			var length = stream.Length;
			if ((ulong)position > (ulong)length)
				return;
			var room = (ulong)(length - position);
			if ((ulong)count > room)
				count = (long)room;
			stream.Position = position + count;
			return;
		}

		var rented = ArrayPool<byte>.Shared.Rent (8192);
		try {
			var left = count;
			while (left > 0) {
				var take = (int)Math.Min (rented.Length, left);
				var read = stream.Read (rented, 0, take);
				if (read <= 0)
					break;
				left -= read;
			}
		} finally {
			ArrayPool<byte>.Shared.Return (rented);
		}
	}

	/// <summary>
	/// Drops every picture a skip read's tag still holds, through each format's own picture rule, so a walk that
	/// missed a picture, or a skip that fell back to a full parse, cannot hand one back. A combined tag forgets in
	/// each member. An APE tag loses only its picture items (<see cref="ApeTag.IsPictureItem(string, ApeItemType)"/>); its text and
	/// locator items are not pictures, whatever their key.
	/// </summary>
	public static void Forget (Tag? tag)
	{
		switch (tag) {
			case null:
				break;
			case CombinedTag combined:
				foreach (var member in combined.Members)
					Forget (member);
				break;
			case ApeTag ape:
				ape.RemovePictureItems ();
				break;
			case Asf.AsfTag asf:
				// The setter also drops an unreadable WM/Picture descriptor, so it runs even when no picture is held.
				asf.Pictures = [];
				asf.RemoveRecordPictures ();
				break;
			case Audible.AudibleTag audible:
				// Its Pictures setter is read-only: the cover chunk is saved unchanged.
				audible.SetPictures ([]);
				break;
			default:
				// The Matroska setter marks the attachments for a rewrite, so a render drops the image the walk left
				// out; it runs even when no picture is held.
				if (tag.Pictures.Length > 0 || tag is Matroska.MatroskaTag)
					tag.Pictures = [];
				break;
		}
	}

	/// <summary>A failure when <see cref="IMediaFile.PicturesLoaded"/> is false. Null when a save may proceed.</summary>
	public static FileWriteResult? Refuse (IMediaFile file) =>
		file.PicturesLoaded ? null : FileWriteResult.Failure (SaveRefused);

	/// <summary>
	/// The save gate of a file that carries an ID3v2 tag: <see cref="Refuse(IMediaFile)"/>, then a failure when the tag would render
	/// larger than an ID3v2 size can hold (#275), so the save writes nothing and does not throw. Null when a save may
	/// proceed.
	/// </summary>
	public static FileWriteResult? Refuse (IMediaFile file, Id3.Id3v2.Id3v2Tag? id3v2,
		int paddingSize = Id3.Id3v2.Id3v2Tag.DefaultPaddingSize) =>
		Refuse (file) ?? Id3.Id3v2.Id3v2Tag.SizeRefusal (id3v2, paddingSize);
}

/// <summary>A file type whose read can leave its pictures out.</summary>
internal interface IPictureSkippable
{
	/// <summary>Marks the file as read without pictures and drops any picture it still holds.</summary>
	void MarkPicturesSkipped ();
}
