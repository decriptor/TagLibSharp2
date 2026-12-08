// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests;

public static partial class TestBuilders
{
	/// <summary>
	/// Builders for DSF (DSD Stream File) test data.
	/// </summary>
	/// <remarks>
	/// DSF format: "DSD " chunk + "fmt " chunk + "data" chunk.
	/// Metadata stored in ID3v2 tag at offset specified in DSD chunk.
	/// Spec: dsd-guide.com/sites/default/files/white-papers/DSFFileFormatSpec_E.pdf
	/// </remarks>
	public static class Dsf
	{
		const int DsdChunkSize = 28;

		/// <summary>
		/// Creates a minimal valid DSF file.
		/// </summary>
		public static byte[] CreateMinimal (
			int sampleRate = 2822400, // Standard DSD64 rate
			int channels = 2,
			int bitsPerSample = 1)
		{
			var audio = new byte[4096];
			Array.Fill (audio, (byte)0x69); // DSD silence pattern

			return File (
				FmtChunk (1, 0, (uint)channels, (uint)channels, (uint)sampleRate, (uint)bitsPerSample, (ulong)sampleRate, 4096),
				DataChunk (audio));
		}

		/// <summary>
		/// Creates a DSF file with ID3v2 metadata.
		/// </summary>
		public static byte[] CreateWithMetadata (
			string? title = null,
			string? artist = null,
			string? album = null,
			int sampleRate = 2822400,
			int audioBytes = 4096)
		{
			// Build ID3v2 tag
			using var tagBuilder = new BinaryDataBuilder ();
			if (!string.IsNullOrEmpty (title))
				tagBuilder.Add (Id3v2.CreateTextFrame (TestConstants.FrameIds.Title, title!, TestConstants.Id3v2.Version4));
			if (!string.IsNullOrEmpty (artist))
				tagBuilder.Add (Id3v2.CreateTextFrame (TestConstants.FrameIds.Artist, artist!, TestConstants.Id3v2.Version4));
			if (!string.IsNullOrEmpty (album))
				tagBuilder.Add (Id3v2.CreateTextFrame (TestConstants.FrameIds.Album, album!, TestConstants.Id3v2.Version4));

			// A tag holds at least one frame (ID3v2.4.0 structure §4): with no value given, the file has no tag.
			var frames = tagBuilder.ToArray ();
			byte[]? id3Tag = frames.Length == 0 ? null : [.. Id3v2.CreateHeader (TestConstants.Id3v2.Version4, (uint)frames.Length), .. frames];

			var audio = new byte[audioBytes];
			Array.Fill (audio, (byte)0x69);

			return File (
				FmtChunk (1, 0, 2, 2, (uint)sampleRate, 1, (ulong)sampleRate, 4096),
				DataChunk (audio),
				id3Tag);
		}

		/// <summary>
		/// Builds the 28-byte DSD chunk that opens a DSF file.
		/// </summary>
		/// <remarks>DSF spec 1.01, "DSD chunk": the id <c>DSD </c>, the chunk size (28), the total file size and the offset of the metadata (0 when there is none), each a 64-bit little-endian field.</remarks>
		/// <param name="chunkSize">The chunk size field.</param>
		/// <param name="fileSize">The total file size field.</param>
		/// <param name="metadataOffset">The offset of the ID3v2 tag, or 0.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] DsdChunk (ulong chunkSize, ulong fileSize, ulong metadataOffset)
		{
			var data = new byte[DsdChunkSize];
			TestConstants.Magic.Dsf.CopyTo (data, 0);
			BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (4), chunkSize);
			BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (12), fileSize);
			BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (20), metadataOffset);
			return data;
		}

		/// <summary>
		/// Builds the 52-byte <c>fmt </c> chunk of a DSF file.
		/// </summary>
		/// <remarks>DSF spec 1.01, "fmt chunk": format version, format id, channel type, channel count, sampling frequency, bits per sample, sample count, block size per channel and four reserved bytes.</remarks>
		/// <param name="formatVersion">The format version.</param>
		/// <param name="formatId">The format id; 0 is DSD raw.</param>
		/// <param name="channelType">The channel type.</param>
		/// <param name="channelCount">The channel count.</param>
		/// <param name="sampleRate">The sampling frequency in Hz.</param>
		/// <param name="bitsPerSample">The bits per sample.</param>
		/// <param name="sampleCount">The sample count per channel.</param>
		/// <param name="blockSizePerChannel">The block size per channel.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] FmtChunk (
			uint formatVersion,
			uint formatId,
			uint channelType,
			uint channelCount,
			uint sampleRate,
			uint bitsPerSample,
			ulong sampleCount,
			uint blockSizePerChannel)
		{
			var data = new byte[52];
			"fmt "u8.CopyTo (data);
			BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (4), 52UL);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (12), formatVersion);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (16), formatId);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (20), channelType);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (24), channelCount);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (28), sampleRate);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (32), bitsPerSample);
			BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (36), sampleCount);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (44), blockSizePerChannel);
			return data;
		}

		/// <summary>
		/// Builds the 12-byte header of the <c>data</c> chunk.
		/// </summary>
		/// <remarks>DSF spec 1.01, "data chunk": the id <c>data</c> and the chunk size, which includes these 12 bytes.</remarks>
		/// <param name="chunkSize">The chunk size field.</param>
		/// <returns>The header bytes.</returns>
		public static byte[] DataChunkHeader (ulong chunkSize)
		{
			var data = new byte[12];
			"data"u8.CopyTo (data);
			BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (4), chunkSize);
			return data;
		}

		/// <summary>
		/// Builds a <c>data</c> chunk around <paramref name="audio"/> with the true size.
		/// </summary>
		/// <param name="audio">The audio bytes.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] DataChunk (ReadOnlySpan<byte> audio)
		{
			var chunk = new byte[12 + audio.Length];
			DataChunkHeader ((ulong)chunk.Length).CopyTo (chunk, 0);
			audio.CopyTo (chunk.AsSpan (12));
			return chunk;
		}

		/// <summary>
		/// Builds a DSF file from its chunks: a DSD chunk with the true total size and, when there is an ID3v2 tag, the
		/// offset the tag is appended at.
		/// </summary>
		/// <param name="fmtChunk">The <c>fmt </c> chunk, as <see cref="FmtChunk"/> builds it.</param>
		/// <param name="dataChunk">The <c>data</c> chunk, as <see cref="DataChunk"/> builds it.</param>
		/// <param name="id3Tag">The ID3v2 tag appended after the data chunk, or <see langword="null"/>.</param>
		/// <returns>The file bytes.</returns>
		public static byte[] File (byte[] fmtChunk, byte[] dataChunk, byte[]? id3Tag = null)
		{
			var audioSize = (ulong)DsdChunkSize + (ulong)fmtChunk.Length + (ulong)dataChunk.Length;
			var tag = id3Tag ?? [];
			var dsd = DsdChunk (DsdChunkSize, audioSize + (ulong)tag.Length, id3Tag is null ? 0 : audioSize);

			var file = new byte[dsd.Length + fmtChunk.Length + dataChunk.Length + tag.Length];
			dsd.CopyTo (file, 0);
			fmtChunk.CopyTo (file, dsd.Length);
			dataChunk.CopyTo (file, dsd.Length + fmtChunk.Length);
			tag.CopyTo (file, dsd.Length + fmtChunk.Length + dataChunk.Length);
			return file;
		}
	}

	/// <summary>
	/// Builders for DFF (DSDIFF) file test data.
	/// </summary>
	/// <remarks>
	/// DFF format: "FRM8" container + "DSD " form type + property chunks.
	/// Metadata stored in DITI (title), DIAR (artist), ID3 chunks.
	/// A chunk is a four-character id, a 64-bit big-endian size that excludes the 12-byte header and the pad, the data,
	/// and one pad byte after odd data.
	/// Spec: dsd-guide.com/sites/default/files/white-papers/DSDIFF_1.5_Spec.pdf
	/// </remarks>
	public static class Dff
	{
		/// <summary>
		/// Creates a minimal valid DFF file.
		/// </summary>
		public static byte[] CreateMinimal (
			int sampleRate = 2822400,
			int channels = 2,
			int audioBytes = 4096)
		{
			var audio = new byte[audioBytes];
			Array.Fill (audio, (byte)0x69);
			return Frm8 (
				VersionChunk (),
				Prop (SampleRateChunk ((uint)sampleRate), ChannelsChunk ((ushort)channels), CompressionChunk ("DSD ", "")),
				Chunk ("DSD ", audio));
		}

		/// <summary>
		/// Creates a malformed DFF file: <see cref="CreateMinimal"/>'s file whose sound chunk holds an odd number of bytes
		/// and leaves out the pad byte DSDIFF 1.5 §2 puts after odd data, so the file has an odd length.
		/// </summary>
		/// <param name="audioBytes">The odd number of sound bytes.</param>
		/// <returns>The file bytes.</returns>
		public static byte[] CreateWithUnpaddedSound (int audioBytes)
		{
			var audio = new byte[audioBytes];
			Array.Fill (audio, (byte)0x69);
			return Frm8 (
				VersionChunk (),
				Prop (SampleRateChunk (2822400), ChannelsChunk (2), CompressionChunk ("DSD ", "")),
				Chunk ("DSD ", audio, padByte: null));
		}

		/// <summary>
		/// Creates a DFF file with metadata in DITI and DIAR chunks.
		/// </summary>
		public static byte[] CreateWithMetadata (
			string? title = null,
			string? artist = null,
			int sampleRate = 2822400)
		{
			var chunks = new List<byte[]> {
				VersionChunk (),
				Prop (SampleRateChunk ((uint)sampleRate), ChannelsChunk (2), CompressionChunk ("DSD ", "")),
			};
			if (!string.IsNullOrEmpty (title))
				chunks.Add (TextChunk ("DITI", title));
			if (!string.IsNullOrEmpty (artist))
				chunks.Add (TextChunk ("DIAR", artist));

			var audio = new byte[4096];
			Array.Fill (audio, (byte)0x69);
			chunks.Add (Chunk ("DSD ", audio));
			return Frm8 ([.. chunks]);
		}

		/// <summary>
		/// Creates a DFF file with ID3v2 metadata chunk (the writable format).
		/// </summary>
		public static byte[] CreateWithId3v2 (
			string? title = null,
			string? artist = null,
			string? album = null,
			int sampleRate = 2822400,
			int channels = 2)
		{
			// First create base file without ID3
			var baseFile = CreateMinimal (sampleRate, channels);

			// If no metadata requested, return base file
			if (string.IsNullOrEmpty (title) && string.IsNullOrEmpty (artist) && string.IsNullOrEmpty (album))
				return baseFile;

			// Parse and add ID3v2 tag
			var parseResult = TagLibSharp2.Dff.DffFile.Read (baseFile);
			if (!parseResult.IsSuccess)
				throw new InvalidOperationException ($"Failed to parse DFF: {parseResult.Error}");

			var file = parseResult.File!;
			file.EnsureId3v2Tag ();

			if (!string.IsNullOrEmpty (title))
				file.Id3v2Tag!.Title = title;
			if (!string.IsNullOrEmpty (artist))
				file.Id3v2Tag!.Artist = artist;
			if (!string.IsNullOrEmpty (album))
				file.Id3v2Tag!.Album = album;

			return file.Render ().ToArray ();
		}

		/// <summary>
		/// Creates a DFF file with a known audio pattern for byte-level verification.
		/// The audio pattern repeats 0xAA, 0xBB, 0xCC throughout the DSD data.
		/// </summary>
		public static byte[] CreateWithKnownAudioPattern (
			int sampleRate = 2822400,
			int channels = 2,
			int audioSize = 4096)
		{
			var audio = new byte[audioSize];
			for (var i = 0; i < audioSize; i++)
				audio[i] = (byte)(0xAA + (i % 3) * 0x11);

			return Frm8 (
				VersionChunk (),
				Prop (SampleRateChunk ((uint)sampleRate), ChannelsChunk ((ushort)channels), CompressionChunk ("DSD ", "")),
				Chunk ("DSD ", audio));
		}

		/// <summary>
		/// Builds one DSDIFF local chunk: id, 64-bit big-endian size, data and, when the data length is odd, a pad byte.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §3.2: ckID, ckDataSize (the data only) and the data, padded to an even length.</remarks>
		/// <param name="id">The four-character chunk id.</param>
		/// <param name="data">The chunk data.</param>
		/// <param name="declaredSize">The size field to write instead of the data length.</param>
		/// <param name="padByte">The pad written after odd-length data, or <see langword="null"/> to write none.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] Chunk (string id, ReadOnlySpan<byte> data, ulong? declaredSize = null, byte? padByte = 0)
		{
			var pad = padByte is not null && (data.Length & 1) != 0 ? 1 : 0;
			var chunk = new byte[12 + data.Length + pad];
			Encoding.ASCII.GetBytes (id).CopyTo (chunk, 0);
			BinaryPrimitives.WriteUInt64BigEndian (chunk.AsSpan (4), declaredSize ?? (ulong)data.Length);
			data.CopyTo (chunk.AsSpan (12));
			if (pad != 0)
				chunk[^1] = padByte!.Value;
			return chunk;
		}

		/// <summary>
		/// Builds an <c>FRM8</c> container of form type <c>DSD </c> with the true size: the form type and the chunks.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §3.1: the id <c>FRM8</c>, a 64-bit size of everything after it, the form type and the local chunks.</remarks>
		/// <param name="chunks">The chunks, each as <see cref="Chunk"/> builds it.</param>
		/// <returns>The file bytes.</returns>
		public static byte[] Frm8 (params byte[][] chunks)
		{
			var size = 4UL;
			foreach (var chunk in chunks)
				size += (ulong)chunk.Length;
			return Frm8Declaring (size, chunks);
		}

		/// <summary>
		/// Builds an <c>FRM8</c> container whose size field is <paramref name="declaredSize"/> whatever the chunks hold.
		/// </summary>
		/// <param name="declaredSize">The size field.</param>
		/// <param name="chunks">The chunks.</param>
		/// <returns>The file bytes.</returns>
		public static byte[] Frm8Declaring (ulong declaredSize, params byte[][] chunks)
		{
			var length = 16;
			foreach (var chunk in chunks)
				length += chunk.Length;

			var file = new byte[length];
			TestConstants.Magic.Frm8.CopyTo (file, 0);
			BinaryPrimitives.WriteUInt64BigEndian (file.AsSpan (4), declaredSize);
			TestConstants.Magic.DsdType.CopyTo (file, 12);
			var offset = 16;
			foreach (var chunk in chunks) {
				chunk.CopyTo (file, offset);
				offset += chunk.Length;
			}

			return file;
		}

		/// <summary>
		/// Inserts bytes into an <c>FRM8</c> file and sets its size field to the new length less the 12-byte header.
		/// </summary>
		/// <param name="file">The file.</param>
		/// <param name="offset">Where the bytes go.</param>
		/// <param name="insertion">The bytes, normally whole chunks.</param>
		/// <returns>The longer file.</returns>
		public static byte[] Insert (byte[] file, int offset, byte[] insertion)
		{
			var merged = new byte[file.Length + insertion.Length];
			file.AsSpan (0, offset).CopyTo (merged);
			insertion.CopyTo (merged.AsSpan (offset));
			file.AsSpan (offset).CopyTo (merged.AsSpan (offset + insertion.Length));
			BinaryPrimitives.WriteUInt64BigEndian (merged.AsSpan (4, 8), (ulong)(merged.Length - 12));
			return merged;
		}

		/// <summary>
		/// Builds the <c>FVER</c> chunk.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §3.3: the format version, 0x01050000 for 1.5.0.0; it must be the first chunk.</remarks>
		/// <param name="version">The version field.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] VersionChunk (uint version = 0x01050000)
		{
			var data = new byte[4];
			BinaryPrimitives.WriteUInt32BigEndian (data, version);
			return Chunk ("FVER", data);
		}

		/// <summary>
		/// Builds the <c>PROP</c> chunk of property type <c>SND </c> around <paramref name="subChunks"/>.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §3.4: the property type, then the property chunks, each with its pad byte after odd data (§2), which PROP's size counts.</remarks>
		/// <param name="subChunks">The property chunks, as the <c>*Chunk</c> builders below build them.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] Prop (params byte[][] subChunks)
		{
			var data = new List<byte> ();
			data.AddRange ("SND "u8.ToArray ());
			foreach (var chunk in subChunks)
				data.AddRange (chunk);
			return Chunk ("PROP", [.. data]);
		}

		/// <summary>
		/// Builds the <c>PROP</c> chunk a reader needs: sample rate, channels and compression type.
		/// </summary>
		/// <param name="sampleRate">The sample rate in Hz.</param>
		/// <param name="channelCount">The channel count.</param>
		/// <param name="compressionType">The four-character compression type: <c>DSD </c> or <c>DST </c>.</param>
		/// <param name="compressionName">The compression name.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] StandardProp (uint sampleRate, ushort channelCount, string compressionType = "DSD ", string compressionName = "not compressed") =>
			Prop (SampleRateChunk (sampleRate), ChannelsChunk (channelCount), CompressionChunk (compressionType, compressionName));

		/// <summary>
		/// Builds the <c>FS  </c> chunk.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §3.4.1: the sampling frequency, a 32-bit field.</remarks>
		/// <param name="sampleRate">The sample rate in Hz.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] SampleRateChunk (uint sampleRate)
		{
			var data = new byte[4];
			BinaryPrimitives.WriteUInt32BigEndian (data, sampleRate);
			return Chunk ("FS  ", data);
		}

		/// <summary>
		/// Builds the <c>CHNL</c> chunk with the standard channel ids: <c>SLFT</c>, <c>SRGT</c>, then <c>C   </c>.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §3.4.2: a 16-bit channel count, then one four-character channel id per channel.</remarks>
		/// <param name="channelCount">The channel count.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] ChannelsChunk (ushort channelCount)
		{
			var ids = new string[channelCount];
			for (var i = 0; i < ids.Length; i++)
				ids[i] = i == 0 ? "SLFT" : i == 1 ? "SRGT" : "C   ";
			return ChannelsChunk (channelCount, ids);
		}

		/// <summary>
		/// Builds the <c>CHNL</c> chunk with the given channel ids.
		/// </summary>
		/// <param name="channelCount">The channel count field.</param>
		/// <param name="channelIds">The four-character channel ids.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] ChannelsChunk (ushort channelCount, params string[] channelIds)
		{
			var data = new byte[2 + 4 * channelIds.Length];
			BinaryPrimitives.WriteUInt16BigEndian (data, channelCount);
			for (var i = 0; i < channelIds.Length; i++)
				Encoding.ASCII.GetBytes (channelIds[i]).CopyTo (data, 2 + 4 * i);
			return Chunk ("CHNL", data);
		}

		/// <summary>
		/// Builds the <c>CMPR</c> chunk.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §3.4.3: the four-character compression type, then the compression name as a counted string; odd data takes a pad byte its size leaves out (§2).</remarks>
		/// <param name="compressionType">The compression type.</param>
		/// <param name="compressionName">The compression name.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] CompressionChunk (string compressionType, string compressionName)
		{
			var name = Encoding.ASCII.GetBytes (compressionName);
			byte[] data = [.. Encoding.ASCII.GetBytes (compressionType), (byte)name.Length, .. name];
			return Chunk ("CMPR", data);
		}

		/// <summary>
		/// Builds a <c>DITI</c> or <c>DIAR</c> text chunk: a 32-bit text length, then the ASCII text.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §5.1, 5.2: the disc title and artist, each a counted text.</remarks>
		/// <param name="id">The chunk id.</param>
		/// <param name="text">The text.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] TextChunk (string id, string text)
		{
			var bytes = Encoding.ASCII.GetBytes (text);
			var data = new byte[4 + bytes.Length];
			BinaryPrimitives.WriteUInt32BigEndian (data, (uint)bytes.Length);
			bytes.CopyTo (data, 4);
			return Chunk (id, data);
		}

		/// <summary>
		/// Builds the <c>DSTI</c> chunk: one 64-bit offset and one 32-bit length per DST frame.
		/// </summary>
		/// <remarks>DSDIFF 1.5 §3.7: the DST sound index.</remarks>
		/// <param name="entries">The index entries.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] DstiChunk (params (ulong Offset, uint Length)[] entries)
		{
			var data = new byte[12 * entries.Length];
			for (var i = 0; i < entries.Length; i++) {
				BinaryPrimitives.WriteUInt64BigEndian (data.AsSpan (12 * i), entries[i].Offset);
				BinaryPrimitives.WriteUInt32BigEndian (data.AsSpan (12 * i + 8), entries[i].Length);
			}

			return Chunk ("DSTI", data);
		}
	}
}
