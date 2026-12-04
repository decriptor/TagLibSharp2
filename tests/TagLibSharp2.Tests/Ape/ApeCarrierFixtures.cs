// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.WavPack;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// Monkey's Audio, WavPack and Musepack files whose header bytes end with chosen bytes, and the reads that compare a
/// path or stream read with the span read. A path or stream read keeps those header bytes (the descriptor and
/// header, the first block, the packets up to SH) and parses them joined to the tag it reads from the end, so bytes at
/// their end sit where a span read sees audio.
/// </summary>
public static class ApeCarrierFixtures
{
	public enum Entry { Path, PathAsync, Stream }

	static readonly string[] Carriers = [".ape", ".wv", ".mpc"];
	static readonly bool[] Skips = [false, true];
	static readonly Entry[] Entries = [Entry.Path, Entry.PathAsync, Entry.Stream];

	/// <summary>{ape, wv, mpc} × {full, SkipPictures} × {path, async path, stream}.</summary>
	public static IEnumerable<object[]> Cases =>
		from ext in Carriers
		from skip in Skips
		from entry in Entries
		select new object[] { ext, skip, entry };

	/// <summary>{full, SkipPictures} × {path, async path, stream}, for the RIFF-wrapped WavPack read.</summary>
	public static IEnumerable<object[]> RiffCases =>
		from skip in Skips
		from entry in Entries
		select new object[] { skip, entry };

	/// <summary>
	/// RIFF/WAVE holding WavPack: fmt, a "junk" chunk holding <paramref name="junk"/>, and a data chunk with a minimal
	/// block and <paramref name="audio"/> bytes after it. A stream read keeps everything up to the data chunk header and
	/// the 32-byte block header (the window); the rest stays on disk.
	/// </summary>
	public static byte[] RiffWavPack (byte[] junk, int audio)
	{
		var fmt = new byte[16];
		BinaryPrimitives.WriteUInt16LittleEndian (fmt, 1);
		BinaryPrimitives.WriteUInt16LittleEndian (fmt.AsSpan (2), 2);
		BinaryPrimitives.WriteUInt32LittleEndian (fmt.AsSpan (4), 44100);
		BinaryPrimitives.WriteUInt32LittleEndian (fmt.AsSpan (8), 44100 * 4);
		BinaryPrimitives.WriteUInt16LittleEndian (fmt.AsSpan (12), 4);
		BinaryPrimitives.WriteUInt16LittleEndian (fmt.AsSpan (14), 16);
		var body = Concat (TestBuilders.WavPack.CreateMinimal (), new byte[audio]);
		var file = Concat ("RIFF"u8.ToArray (), new byte[4], "WAVE"u8.ToArray (), Chunk ("fmt ", fmt), Chunk ("junk", junk), Chunk ("data", body));
		BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (4), (uint)(file.Length - 8));
		return file;
	}

	static byte[] Chunk (string id, byte[] payload)
	{
		var header = new byte[8];
		System.Text.Encoding.ASCII.GetBytes (id).CopyTo (header, 0);
		BinaryPrimitives.WriteUInt32LittleEndian (header.AsSpan (4), (uint)payload.Length);
		return Concat (header, payload, new byte[payload.Length % 2]);
	}

	/// <summary>
	/// The header bytes of a minimal file, with <paramref name="bytes"/> written <paramref name="fromEnd"/> bytes before
	/// the end of what a stream read keeps:
	/// <list type="bullet">
	/// <item>Monkey's Audio: the descriptor and header, which the reader keeps whole. The last 32 bytes are the end of
	/// the descriptor's MD5 and padding, then the header; a footer written there makes the header read version 2000
	/// compression and no frames.</item>
	/// <item>WavPack: the first block, with a dummy metadata sub-block (ID 0) after its header that holds the bytes.</item>
	/// <item>Musepack SV8: "MPCK", then an SH packet whose payload is the stream header fields and room for the bytes,
	/// then SE.</item>
	/// </list>
	/// </summary>
	public static byte[] HeaderBytesEndingWith (string ext, byte[] bytes, int fromEnd)
	{
		var (prefix, kept) = ext switch {
			".ape" => MonkeysAudio (),
			".wv" => WavPack (fromEnd),
			_ => Musepack (fromEnd),
		};
		bytes.CopyTo (prefix.AsSpan (kept - fromEnd));
		return prefix;
	}

	static (byte[] Prefix, int Kept) MonkeysAudio ()
	{
		var prefix = TestBuilders.MonkeysAudio.CreateMinimal ();
		return (prefix, prefix.Length);
	}

	static (byte[] Prefix, int Kept) WavPack (int room)
	{
		var subBlock = new byte[2 + room + (room % 2)];
		subBlock[1] = (byte)((subBlock.Length - 2) / 2);
		var prefix = Concat (TestBuilders.WavPack.CreateMinimal (), subBlock);
		BinaryPrimitives.WriteUInt32LittleEndian (prefix.AsSpan (4), (uint)(prefix.Length - 8));
		return (prefix, prefix.Length);
	}

	// The minimal file is "MPCK", SH (key, a 1-byte size, the fields) and SE. The SH written here has a size that
	// counts its key, itself and its payload, as the reader takes it.
	static (byte[] Prefix, int Kept) Musepack (int room)
	{
		var minimal = TestBuilders.Musepack.CreateMinimal ();
		var fieldsEnd = 7 + minimal[6] - 2;
		var fields = minimal[7..fieldsEnd];
		var payload = Concat (fields, new byte[room]);
		var sh = Concat ("SH"u8.ToArray (), [(byte)(3 + payload.Length)], payload);
		var prefix = Concat (minimal[..4], sh, minimal[fieldsEnd..]);
		return (prefix, 4 + sh.Length);
	}

	/// <summary>Reads <paramref name="data"/> from a path, an async path or a seekable stream.</summary>
	public static async Task<MediaFileResult> ReadAsync (Entry entry, byte[] data, string ext, MediaReadOptions options, MockFileSystem fs)
	{
		fs.AddFile ("/in" + ext, data);
		return entry switch {
			Entry.Path => MediaFile.Read ("/in" + ext, options, fs),
			Entry.PathAsync => await MediaFile.ReadAsync ("/in" + ext, options, fs),
			_ => MediaFile.Read (new MemoryStream (data, writable: false), options, "x" + ext),
		};
	}

	/// <summary>The APE tag the file holds, or null.</summary>
	public static ApeTag? ApeOf (object file) =>
		(ApeTag?)file.GetType ().GetProperty ("ApeTag")!.GetValue (file);

	/// <summary>The span read's no-edit save. Render takes a span, so it is called by type.</summary>
	public static byte[] SpanSave (object file, byte[] data) => file switch {
		MonkeysAudioFile ape => ape.Render (data),
		WavPackFile wv => wv.Render (data),
		MusepackFile mpc => mpc.Render (data),
		_ => throw new AssertFailedException (file.GetType ().Name),
	};

	/// <summary>A path read's no-edit save to "/out" plus <paramref name="ext"/>.</summary>
	public static byte[] PathSave (object file, string ext, MockFileSystem fs)
	{
		var save = file.GetType ().GetMethod ("SaveToFile", [typeof (string), typeof (IFileSystem)])!;
		var saved = (FileWriteResult)save.Invoke (file, ["/out" + ext, fs])!;
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		return fs.ReadAllBytes ("/out" + ext);
	}

	static byte[] Concat (params byte[][] parts)
	{
		var result = new byte[parts.Sum (p => p.Length)];
		var offset = 0;
		foreach (var part in parts) {
			part.CopyTo (result, offset);
			offset += part.Length;
		}
		return result;
	}
}
