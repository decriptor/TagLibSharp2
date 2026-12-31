// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Riff;

namespace TagLibSharp2.Tests;

public static partial class TestBuilders
{
	/// <summary>
	/// Builders for generic RIFF structures: chunks, forms and INFO lists.
	/// </summary>
	/// <remarks>
	/// Microsoft RIFF: a chunk is a four-character id, a 32-bit little-endian size that excludes the 8-byte header and the
	/// pad, the data, and one pad byte when the size is odd. A form is a <c>RIFF</c> chunk whose data starts with a
	/// four-character form type. The builders take the declared size as a separate argument so a test can write the sizes
	/// real writers get wrong.
	/// </remarks>
	public static class Riff
	{
		/// <summary>
		/// Builds one RIFF chunk: id, little-endian size, data and, when the data length is odd, a pad byte.
		/// </summary>
		/// <param name="id">The four-character chunk id.</param>
		/// <param name="data">The chunk data.</param>
		/// <param name="declaredSize">The size field to write instead of the data length.</param>
		/// <param name="padByte">The pad written after odd-length data, or <see langword="null"/> to write none.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] Chunk (string id, ReadOnlySpan<byte> data, uint? declaredSize = null, byte? padByte = 0)
		{
			var pad = padByte is not null && (data.Length & 1) != 0 ? 1 : 0;
			var chunk = new byte[8 + data.Length + pad];
			Encoding.Latin1.GetBytes (id).CopyTo (chunk, 0);
			BinaryPrimitives.WriteUInt32LittleEndian (chunk.AsSpan (4), declaredSize ?? (uint)data.Length);
			data.CopyTo (chunk.AsSpan (8));
			if (pad != 0)
				chunk[^1] = padByte!.Value;
			return chunk;
		}

		/// <summary>
		/// Builds a <c>RIFF</c> form around <paramref name="chunks"/> with the true size: the form type and the chunks.
		/// </summary>
		/// <param name="formType">The four-character form type, such as <c>WAVE</c> or <c>AVI </c>.</param>
		/// <param name="chunks">The chunks, each as <see cref="Chunk"/> builds it.</param>
		/// <returns>The form bytes.</returns>
		public static byte[] Form (string formType, params byte[][] chunks)
		{
			var size = 4;
			foreach (var chunk in chunks)
				size += chunk.Length;
			return FormDeclaring (formType, (uint)size, chunks);
		}

		/// <summary>
		/// Builds a <c>RIFF</c> form whose size field is <paramref name="declaredSize"/> whatever the chunks hold.
		/// </summary>
		/// <param name="formType">The four-character form type.</param>
		/// <param name="declaredSize">The size field: the true size, a streamed writer's placeholder, or any lie.</param>
		/// <param name="chunks">The chunks.</param>
		/// <returns>The form bytes.</returns>
		public static byte[] FormDeclaring (string formType, uint declaredSize, params byte[][] chunks)
		{
			var length = 12;
			foreach (var chunk in chunks)
				length += chunk.Length;

			var form = new byte[length];
			"RIFF"u8.CopyTo (form);
			BinaryPrimitives.WriteUInt32LittleEndian (form.AsSpan (4), declaredSize);
			Encoding.Latin1.GetBytes (formType).CopyTo (form, 8);
			var offset = 12;
			foreach (var chunk in chunks) {
				chunk.CopyTo (form, offset);
				offset += chunk.Length;
			}

			return form;
		}

		/// <summary>
		/// Builds an <c>RF64</c> form around <paramref name="chunks"/>: the size field 0xFFFFFFFF, the form type, a
		/// <c>ds64</c> chunk with the true RIFF size, the data chunk's size and a sample count of 0 with no table, then the
		/// chunks, whose <c>data</c> chunk's size field becomes 0xFFFFFFFF.
		/// </summary>
		/// <remarks>EBU Tech 3306 §3: riffSize, dataSize and sampleCount, 64-bit little-endian, then a table length.</remarks>
		/// <param name="formType">The four-character form type, such as <c>WAVE</c>.</param>
		/// <param name="chunks">The chunks, each as <see cref="Chunk"/> builds it.</param>
		/// <returns>The form bytes.</returns>
		public static byte[] Rf64Form (string formType, params byte[][] chunks)
		{
			var body = chunks.Select (chunk => (byte[])chunk.Clone ()).ToArray ();
			var dataSize = 0UL;
			foreach (var chunk in body.Where (chunk => chunk.AsSpan (0, 4).SequenceEqual ("data"u8))) {
				dataSize = BinaryPrimitives.ReadUInt32LittleEndian (chunk.AsSpan (4));
				BinaryPrimitives.WriteUInt32LittleEndian (chunk.AsSpan (4), uint.MaxValue);
			}

			var ds64 = new byte[28];
			var form = FormDeclaring (formType, uint.MaxValue, [Chunk ("ds64", ds64), .. body]);
			"RF64"u8.CopyTo (form);
			BinaryPrimitives.WriteUInt64LittleEndian (form.AsSpan (20), (ulong)(form.Length - 8));
			BinaryPrimitives.WriteUInt64LittleEndian (form.AsSpan (28), dataSize);
			return form;
		}

		/// <summary>
		/// Appends <paramref name="chunk"/> to a RIFF file and sets its size field to the new length less the 8-byte header.
		/// </summary>
		/// <param name="file">The RIFF file.</param>
		/// <param name="chunk">The chunk to append, as <see cref="Chunk"/> builds it.</param>
		/// <returns>The longer file.</returns>
		public static byte[] AppendChunk (byte[] file, byte[] chunk)
		{
			var full = new byte[file.Length + chunk.Length];
			file.CopyTo (full, 0);
			chunk.CopyTo (full, file.Length);
			BinaryPrimitives.WriteUInt32LittleEndian (full.AsSpan (4), (uint)(full.Length - 8));
			return full;
		}

		/// <summary>
		/// Builds the data of a <c>LIST</c> chunk of type <c>INFO</c>: the list type, then one sub-chunk per field.
		/// </summary>
		/// <remarks>
		/// Microsoft RIFF, "INFO list": each value is a zero-terminated string; the size counts the terminator and a
		/// pad byte follows an odd size.
		/// </remarks>
		/// <param name="fields">The field ids and the raw value bytes, without the terminator.</param>
		/// <returns>The list data, to be the data of a <c>LIST</c> chunk.</returns>
		public static byte[] InfoData (params (string Id, byte[] Value)[] fields) => InfoData (0, fields);

		/// <summary>
		/// Builds the data of a <c>LIST</c> chunk of type <c>INFO</c> with the pad of each sub-chunk as given.
		/// </summary>
		/// <remarks>
		/// Microsoft RIFF, "INFO list": each value is a zero-terminated string and a pad byte follows an odd size.
		/// A writer that leaves the pad out makes a list a reader must still take.
		/// </remarks>
		/// <param name="padByte">The pad written after an odd-length sub-chunk, or <see langword="null"/> to write none.</param>
		/// <param name="fields">The field ids and the raw value bytes, without the terminator.</param>
		/// <returns>The list data, to be the data of a <c>LIST</c> chunk.</returns>
		public static byte[] InfoData (byte? padByte, params (string Id, byte[] Value)[] fields)
		{
			var data = new List<byte> ();
			data.AddRange (Encoding.Latin1.GetBytes ("INFO"));
			foreach (var (id, value) in fields) {
				var terminated = new byte[value.Length + 1];
				value.CopyTo (terminated, 0);
				data.AddRange (Chunk (id, terminated, padByte: padByte));
			}

			return [.. data];
		}

		/// <summary>
		/// Builds the data of a <c>LIST</c> chunk of type <c>INFO</c> from Latin-1 text values.
		/// </summary>
		/// <param name="fields">The field ids and the text values.</param>
		/// <returns>The list data, as <see cref="InfoData(ValueTuple{string, byte[]}[])"/> builds it.</returns>
		public static byte[] InfoData (params (string Id, string Value)[] fields) => InfoData (0, fields);

		/// <summary>
		/// Builds the data of a <c>LIST</c> chunk of type <c>INFO</c> from Latin-1 text values, with the pad of each
		/// sub-chunk as given.
		/// </summary>
		/// <param name="padByte">The pad written after an odd-length sub-chunk, or <see langword="null"/> to write none.</param>
		/// <param name="fields">The field ids and the text values.</param>
		/// <returns>The list data, as <see cref="InfoData(byte?, ValueTuple{string, byte[]}[])"/> builds it.</returns>
		public static byte[] InfoData (byte? padByte, params (string Id, string Value)[] fields)
		{
			var raw = new (string, byte[])[fields.Length];
			for (var i = 0; i < fields.Length; i++)
				raw[i] = (fields[i].Id, Encoding.Latin1.GetBytes (fields[i].Value));
			return InfoData (padByte, raw);
		}
	}

	/// <summary>
	/// Builders for RIFF/WAV file test data.
	/// </summary>
	public static class Wav
	{
		/// <summary>
		/// Creates a minimal valid WAV file header.
		/// </summary>
		public static byte[] CreateMinimal (
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			int bitsPerSample = TestConstants.AudioProperties.BitsPerSample16,
			int soundBytes = 0)
		{
			var sound = new byte[soundBytes];
			for (var i = 0; i < soundBytes; i++)
				sound[i] = (byte)i;

			// The size counts the sound as written, with no pad: the file is a header and a data chunk of any length.
			return Riff.Form ("WAVE",
				Riff.Chunk (TestConstants.Riff.FormatChunkId, FmtPayload (TestConstants.Riff.FormatPcm, (ushort)channels, (uint)sampleRate, (ushort)bitsPerSample)),
				Riff.Chunk (TestConstants.Riff.DataChunkId, sound, padByte: null));
		}

		/// <summary>
		/// Builds the 16 data bytes of a <c>fmt </c> chunk: <c>WAVEFORMATEX</c> without <c>cbSize</c>.
		/// </summary>
		/// <remarks>Microsoft WAVEFORMAT: format tag, channels, samples per second, bytes per second, block align and bits per sample.</remarks>
		/// <param name="formatCode">The format tag: 1 is PCM, 3 is IEEE float, 0xFFFE is extensible.</param>
		/// <param name="channels">The channel count.</param>
		/// <param name="sampleRate">The samples per second.</param>
		/// <param name="bitsPerSample">The bits per sample; block align and bytes per second follow from it.</param>
		/// <returns>The fmt data.</returns>
		public static byte[] FmtPayload (ushort formatCode = 1, ushort channels = 2, uint sampleRate = 44100, ushort bitsPerSample = 16)
		{
			var blockAlign = (ushort)(channels * bitsPerSample / 8);
			var byteRate = sampleRate * blockAlign;

			var data = new byte[16];
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (0), formatCode);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (2), channels);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (4), sampleRate);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (8), byteRate);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (12), blockAlign);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (14), bitsPerSample);
			return data;
		}

		/// <summary>
		/// Builds the 40 data bytes of a <c>WAVE_FORMAT_EXTENSIBLE</c> <c>fmt </c> chunk.
		/// </summary>
		/// <remarks>
		/// Microsoft WAVEFORMATEXTENSIBLE: the 16 WAVEFORMAT bytes with tag 0xFFFE, <c>cbSize</c> 22, the valid bits,
		/// the channel mask and the 16-byte sub-format GUID. The PCM and IEEE float sub-formats are the
		/// KSDATAFORMAT_SUBTYPE_PCM and KSDATAFORMAT_SUBTYPE_IEEE_FLOAT GUIDs; any other is written as zeros.
		/// </remarks>
		/// <param name="channels">The channel count.</param>
		/// <param name="sampleRate">The samples per second.</param>
		/// <param name="bitsPerSample">The container bits per sample.</param>
		/// <param name="validBitsPerSample">The valid bits per sample.</param>
		/// <param name="channelMask">The speaker position mask.</param>
		/// <param name="subFormat">The sub-format.</param>
		/// <returns>The fmt data.</returns>
		public static byte[] ExtensiblePayload (
			int channels,
			int sampleRate,
			int bitsPerSample,
			int validBitsPerSample,
			uint channelMask,
			WavSubFormat subFormat)
		{
			var blockAlign = channels * bitsPerSample / 8;
			var byteRate = sampleRate * blockAlign;

			var data = new byte[40];
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (0), 0xFFFE);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (2), (ushort)channels);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (4), (uint)sampleRate);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (8), (uint)byteRate);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (12), (ushort)blockAlign);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (14), (ushort)bitsPerSample);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (16), 22);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (18), (ushort)validBitsPerSample);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (20), channelMask);

			// 00000001-0000-0010-8000-00aa00389b71 (PCM) and 00000003-... (IEEE float), as stored in a GUID.
			ReadOnlySpan<byte> tail = [0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71];
			if (subFormat == WavSubFormat.Pcm || subFormat == WavSubFormat.IeeeFloat) {
				data[24] = subFormat == WavSubFormat.Pcm ? (byte)0x01 : (byte)0x03;
				tail.CopyTo (data.AsSpan (26));
			}

			return data;
		}

		/// <summary>
		/// Builds the 20 data bytes of a compressed format's <c>fmt </c> chunk, or the 40 of a WAVE_FORMAT_EXTENSIBLE
		/// one when <paramref name="subFormat"/> is given.
		/// </summary>
		/// <remarks>
		/// Microsoft WAVEFORMATEX, with the word after <c>cbSize</c> that ADPCMWAVEFORMAT, DVIADPCMWAVEFORMAT and
		/// GSM610WAVEFORMAT call wSamplesPerBlock and WAVEFORMATEXTENSIBLE's union holds. Nothing is derived from another
		/// field, so a test can make any of them wrong.
		/// </remarks>
		public static byte[] CompressedFmtPayload (int formatCode, int channels, uint sampleRate, uint byteRate,
			int blockAlign, int bitsPerSample, int samplesPerBlock = 0, int? subFormat = null, int? cbSize = null, byte guidTail = 0x71)
		{
			var data = new byte[subFormat is null ? 20 : 40];
			BinaryPrimitives.WriteUInt16LittleEndian (data, (ushort)formatCode);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (2), (ushort)channels);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (4), sampleRate);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (8), byteRate);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (12), (ushort)blockAlign);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (14), (ushort)bitsPerSample);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (16), (ushort)(cbSize ?? data.Length - 18));
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (18), (ushort)samplesPerBlock);
			if (subFormat is int sub) {
				BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (24), (ushort)sub);
				// The rest of KSDATAFORMAT_SUBTYPE's GUID: 0000-0010-8000-00AA00389B71, the last byte as given.
				ReadOnlySpan<byte> tail = [0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, guidTail];
				tail.CopyTo (data.AsSpan (26));
			}

			return data;
		}

		/// <summary>
		/// Builds the 30 data bytes of an MPEG Layer III <c>fmt </c> chunk: one unpadded frame of
		/// <paramref name="frameBytes"/> bytes a block, and no encoder delay.
		/// </summary>
		/// <remarks>
		/// Microsoft MPEGLAYER3WAVEFORMAT (mmreg.h): WAVEFORMATEX with wFormatTag 0x55 and cbSize 12, then wID
		/// (MPEGLAYER3_ID_MPEG, 1), the 32-bit fdwFlags (MPEGLAYER3_FLAG_PADDING_OFF, 2), nBlockSize, nFramesPerBlock
		/// and nCodecDelay.
		/// </remarks>
		public static byte[] Mp3FmtPayload (int channels, uint sampleRate, uint byteRate, int blockAlign, int frameBytes)
		{
			var data = new byte[30];
			CompressedFmtPayload (0x55, channels, sampleRate, byteRate, blockAlign, 0, samplesPerBlock: 1, cbSize: 12).CopyTo (data, 0);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (20), 2);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (24), (ushort)frameBytes);
			BinaryPrimitives.WriteUInt16LittleEndian (data.AsSpan (26), 1);
			return data;
		}

		/// <summary>
		/// Builds the data of a <c>bext</c> chunk: the 602 bytes of the fixed fields, then the coding history.
		/// </summary>
		/// <remarks>
		/// EBU Tech 3285 (BWF) v2: Description (256 bytes at 0), Originator (32 at 256), OriginatorReference (32), OriginationDate (10),
		/// OriginationTime (8), TimeReference (8), Version (2 at 346), UMID (64 at 348), five loudness values (10 at 412),
		/// reserved (180 at 422), then CodingHistory. Each text field is cut to its width and the rest is zero.
		/// </remarks>
		/// <param name="description">The description bytes.</param>
		/// <param name="originator">The originator bytes.</param>
		/// <param name="version">The BWF version.</param>
		/// <param name="umid">The UMID bytes.</param>
		/// <param name="loudness">The five 16-bit loudness values as bytes.</param>
		/// <param name="firstReservedByte">The first byte of the reserved field.</param>
		/// <param name="codingHistory">The coding history bytes.</param>
		/// <returns>The bext data.</returns>
		public static byte[] BextPayload (
			ReadOnlySpan<byte> description = default,
			ReadOnlySpan<byte> originator = default,
			ushort version = 0,
			ReadOnlySpan<byte> umid = default,
			ReadOnlySpan<byte> loudness = default,
			byte firstReservedByte = 0,
			ReadOnlySpan<byte> codingHistory = default)
		{
			const int FixedSize = 602;
			var bext = new byte[FixedSize + codingHistory.Length];
			description[..Math.Min (description.Length, 256)].CopyTo (bext);
			originator[..Math.Min (originator.Length, 32)].CopyTo (bext.AsSpan (256));
			BinaryPrimitives.WriteUInt16LittleEndian (bext.AsSpan (346), version);
			umid[..Math.Min (umid.Length, 64)].CopyTo (bext.AsSpan (348));
			loudness[..Math.Min (loudness.Length, 10)].CopyTo (bext.AsSpan (412));
			bext[422] = firstReservedByte;
			codingHistory.CopyTo (bext.AsSpan (FixedSize));
			return bext;
		}

		/// <summary>
		/// Builds the 4 data bytes of a <c>fact</c> chunk.
		/// </summary>
		/// <remarks>Microsoft RIFF/WAVE: the number of sample frames in the file.</remarks>
		/// <param name="sampleCount">The sample frame count.</param>
		/// <returns>The fact data.</returns>
		public static byte[] FactPayload (uint sampleCount)
		{
			var data = new byte[4];
			BinaryPrimitives.WriteUInt32LittleEndian (data, sampleCount);
			return data;
		}

		/// <summary>
		/// Builds the data of a <c>cue </c> chunk: the cue point count, then 24 bytes per cue point.
		/// </summary>
		/// <remarks>Microsoft RIFF/WAVE: id, position, data chunk id, chunk start, block start and sample offset, each a 32-bit field.</remarks>
		/// <param name="points">The cue points.</param>
		/// <returns>The cue data.</returns>
		public static byte[] CuePayload (params (uint Id, uint Position, string ChunkId, uint ChunkStart, uint BlockStart, uint SampleOffset)[] points)
		{
			var data = new byte[4 + 24 * points.Length];
			BinaryPrimitives.WriteUInt32LittleEndian (data, (uint)points.Length);
			for (var i = 0; i < points.Length; i++) {
				var at = 4 + 24 * i;
				BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (at), points[i].Id);
				BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (at + 4), points[i].Position);
				Encoding.Latin1.GetBytes (points[i].ChunkId).CopyTo (data, at + 8);
				BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (at + 12), points[i].ChunkStart);
				BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (at + 16), points[i].BlockStart);
				BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (at + 20), points[i].SampleOffset);
			}

			return data;
		}

		/// <summary>
		/// Builds the 36 data bytes of a <c>smpl</c> chunk with no sample loops and no sampler data.
		/// </summary>
		/// <remarks>Microsoft RIFF/WAVE: manufacturer, product, sample period, MIDI unity note, MIDI pitch fraction, SMPTE format, SMPTE offset, loop count and sampler data size.</remarks>
		/// <param name="samplePeriod">The sample period in nanoseconds.</param>
		/// <param name="midiUnityNote">The MIDI unity note.</param>
		/// <returns>The smpl data.</returns>
		public static byte[] SmplPayload (uint samplePeriod = 0, uint midiUnityNote = 0)
		{
			var data = new byte[36];
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (8), samplePeriod);
			BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (12), midiUnityNote);
			return data;
		}
	}

	/// <summary>
	/// Builders for AIFF file test data.
	/// </summary>
	/// <remarks>
	/// Audio Interchange File Format 1.3 and AIFF-C: an IFF <c>FORM</c> whose chunks have a four-character id, a 32-bit
	/// big-endian size that excludes the header and the pad, the data, and one pad byte after odd data.
	/// </remarks>
	public static class Aiff
	{
		/// <summary>
		/// Creates a minimal valid AIFF file header.
		/// </summary>
		public static byte[] CreateMinimal (
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			int bitsPerSample = TestConstants.AudioProperties.BitsPerSample16,
			int soundBytes = 0)
		{
			var sound = new byte[soundBytes];
			for (var i = 0; i < soundBytes; i++)
				sound[i] = (byte)i;

			// The FORM size counts the SSND as written, with no pad (#197): both reads must take the FORM's end.
			return Form ("AIFF",
				CommChunk (channels, 0, bitsPerSample, sampleRate),
				Chunk (TestConstants.Aiff.SoundDataChunkId, [.. new byte[8], .. sound], padByte: null));
		}

		/// <summary>
		/// Builds one IFF chunk: id, big-endian size, data and, when the data length is odd, a pad byte.
		/// </summary>
		/// <param name="id">The four-character chunk id.</param>
		/// <param name="data">The chunk data.</param>
		/// <param name="declaredSize">The size field to write instead of the data length.</param>
		/// <param name="padByte">The pad written after odd-length data, or <see langword="null"/> to write none.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] Chunk (string id, ReadOnlySpan<byte> data, uint? declaredSize = null, byte? padByte = 0)
		{
			var pad = padByte is not null && (data.Length & 1) != 0 ? 1 : 0;
			var chunk = new byte[8 + data.Length + pad];
			Encoding.Latin1.GetBytes (id).CopyTo (chunk, 0);
			BinaryPrimitives.WriteUInt32BigEndian (chunk.AsSpan (4), declaredSize ?? (uint)data.Length);
			data.CopyTo (chunk.AsSpan (8));
			if (pad != 0)
				chunk[^1] = padByte!.Value;
			return chunk;
		}

		/// <summary>
		/// Builds a <c>FORM</c> around <paramref name="chunks"/> with the true size: the form type and the chunks.
		/// </summary>
		/// <param name="formType">The four-character form type: <c>AIFF</c> or <c>AIFC</c>.</param>
		/// <param name="chunks">The chunks, each as <see cref="Chunk"/> builds it.</param>
		/// <returns>The form bytes.</returns>
		public static byte[] Form (string formType, params byte[][] chunks)
		{
			var size = 4;
			foreach (var chunk in chunks)
				size += chunk.Length;
			return FormDeclaring (formType, (uint)size, chunks);
		}

		/// <summary>
		/// Appends <paramref name="chunk"/> to a <c>FORM</c> file and sets its size field to the new length less the 8-byte header.
		/// </summary>
		/// <remarks>IFF/AIFF: the form size counts everything after the size field, big-endian.</remarks>
		/// <param name="file">The FORM file.</param>
		/// <param name="chunk">The chunk to append, as <see cref="Chunk"/> builds it.</param>
		/// <returns>The longer file.</returns>
		public static byte[] AppendChunk (byte[] file, byte[] chunk)
		{
			var full = new byte[file.Length + chunk.Length];
			file.CopyTo (full, 0);
			chunk.CopyTo (full, file.Length);
			BinaryPrimitives.WriteUInt32BigEndian (full.AsSpan (4), (uint)(full.Length - 8));
			return full;
		}

		/// <summary>
		/// Builds a <c>FORM</c> whose size field is <paramref name="declaredSize"/> whatever the chunks hold.
		/// </summary>
		/// <param name="formType">The four-character form type.</param>
		/// <param name="declaredSize">The size field.</param>
		/// <param name="chunks">The chunks.</param>
		/// <returns>The form bytes.</returns>
		public static byte[] FormDeclaring (string formType, uint declaredSize, params byte[][] chunks)
		{
			var length = 12;
			foreach (var chunk in chunks)
				length += chunk.Length;

			var form = new byte[length];
			"FORM"u8.CopyTo (form);
			BinaryPrimitives.WriteUInt32BigEndian (form.AsSpan (4), declaredSize);
			Encoding.Latin1.GetBytes (formType).CopyTo (form, 8);
			var offset = 12;
			foreach (var chunk in chunks) {
				chunk.CopyTo (form, offset);
				offset += chunk.Length;
			}

			return form;
		}

		/// <summary>
		/// Builds the 18 data bytes of a <c>COMM</c> chunk.
		/// </summary>
		/// <remarks>AIFF 1.3: channels, sample frames, bits per sample and the sample rate as an 80-bit IEEE 754 extended number.</remarks>
		/// <param name="channels">The channel count.</param>
		/// <param name="sampleFrames">The sample frame count.</param>
		/// <param name="bitsPerSample">The bits per sample.</param>
		/// <param name="sampleRate">The sample rate.</param>
		/// <returns>The COMM data.</returns>
		public static byte[] CommPayload (int channels, uint sampleFrames, int bitsPerSample, double sampleRate)
		{
			var data = new byte[18];
			BinaryPrimitives.WriteUInt16BigEndian (data.AsSpan (0), (ushort)channels);
			BinaryPrimitives.WriteUInt32BigEndian (data.AsSpan (2), sampleFrames);
			BinaryPrimitives.WriteUInt16BigEndian (data.AsSpan (6), (ushort)bitsPerSample);
			ExtendedSampleRate (sampleRate).CopyTo (data, 8);
			return data;
		}

		/// <summary>
		/// Builds the 18 data bytes of a <c>COMM</c> chunk whose sample rate is given as the 80-bit extended number
		/// itself, for a rate a double does not hold exactly: a positive, finite, normal number.
		/// </summary>
		/// <param name="channels">The channel count, 0 to 32767 (AIFF 1.3: a signed 16-bit number).</param>
		/// <param name="sampleFrames">The sample frame count.</param>
		/// <param name="bitsPerSample">The bits per sample, 0 to 32767 (a signed 16-bit number).</param>
		/// <param name="rateExponent">The biased exponent of the rate, 1 to 0x7FFE (0x400E is 2^15), with no sign bit.</param>
		/// <param name="rateMantissa">The mantissa of the rate, with its explicit integer bit (bit 63) set.</param>
		/// <returns>The COMM data.</returns>
		public static byte[] CommPayload (int channels, uint sampleFrames, int bitsPerSample, ushort rateExponent, ulong rateMantissa)
		{
			// A value the 16 bits written cannot hold as the number asked for is refused, as is an exponent or a mantissa
			// that would make the rate negative, zero, infinite, not a number or not normal.
			if (channels is < 0 or > short.MaxValue)
				throw new ArgumentOutOfRangeException (nameof (channels), channels, "The channel count is a signed 16-bit number.");
			if (bitsPerSample is < 0 or > short.MaxValue)
				throw new ArgumentOutOfRangeException (nameof (bitsPerSample), bitsPerSample, "The sample size is a signed 16-bit number.");
			if (rateExponent is 0 or >= 0x7FFF)
				throw new ArgumentOutOfRangeException (nameof (rateExponent), rateExponent, "The exponent is 1 to 0x7FFE, with no sign bit.");
			if ((rateMantissa & 0x8000000000000000) == 0)
				throw new ArgumentOutOfRangeException (nameof (rateMantissa), rateMantissa, "A normal extended number has its integer bit set.");

			var data = new byte[18];
			BinaryPrimitives.WriteUInt16BigEndian (data.AsSpan (0), (ushort)channels);
			BinaryPrimitives.WriteUInt32BigEndian (data.AsSpan (2), sampleFrames);
			BinaryPrimitives.WriteUInt16BigEndian (data.AsSpan (6), (ushort)bitsPerSample);
			BinaryPrimitives.WriteUInt16BigEndian (data.AsSpan (8), rateExponent);
			BinaryPrimitives.WriteUInt64BigEndian (data.AsSpan (10), rateMantissa);
			return data;
		}

		/// <summary>
		/// Builds a <c>COMM</c> chunk.
		/// </summary>
		/// <param name="channels">The channel count.</param>
		/// <param name="sampleFrames">The sample frame count.</param>
		/// <param name="bitsPerSample">The bits per sample.</param>
		/// <param name="sampleRate">The sample rate.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] CommChunk (int channels, uint sampleFrames, int bitsPerSample, double sampleRate) =>
			Chunk (TestConstants.Aiff.CommonChunkId, CommPayload (channels, sampleFrames, bitsPerSample, sampleRate));

		/// <summary>
		/// Builds an AIFF-C <c>COMM</c> chunk: the 18 AIFF bytes, the compression type and the compression name.
		/// </summary>
		/// <remarks>AIFF-C 1.0: the compression type is four characters; the name is a Pascal string padded to an even length.</remarks>
		/// <param name="channels">The channel count.</param>
		/// <param name="sampleFrames">The sample frame count.</param>
		/// <param name="bitsPerSample">The bits per sample.</param>
		/// <param name="sampleRate">The sample rate.</param>
		/// <param name="compressionType">The compression type, cut or padded with spaces to four characters.</param>
		/// <param name="compressionName">The compression name.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] AifcCommChunk (
			int channels, uint sampleFrames, int bitsPerSample, double sampleRate, string compressionType, string compressionName)
		{
			var name = Encoding.ASCII.GetBytes (compressionName);
			var pascal = new byte[1 + name.Length + ((1 + name.Length) % 2)];
			pascal[0] = (byte)name.Length;
			name.CopyTo (pascal, 1);

			byte[] data = [
				.. CommPayload (channels, sampleFrames, bitsPerSample, sampleRate),
				.. Encoding.ASCII.GetBytes (compressionType.PadRight (4).Substring (0, 4)),
				.. pascal,
			];
			return Chunk (TestConstants.Aiff.CommonChunkId, data);
		}

		/// <summary>The time stamp of AIFF-C version 1, the only version: May 23, 1990, 2:40 pm, in seconds since 1904.</summary>
		public const uint AifcVersion1 = 0xA2805140;

		/// <summary>
		/// Builds the <c>FVER</c> chunk of an AIFF-C form: the 4-byte time stamp of the format version.
		/// </summary>
		/// <remarks>
		/// AIFF-C draft 08/26/91, Format Version Chunk: "The Format Version Chunk is required. One and only one Format
		/// Version Chunk must appear in a FORM AIFC." An AIFF form has none. The draft fixes no order for the local chunks;
		/// ffmpeg writes FVER first, before COMM (measured on <c>ffmpeg -c:a adpcm_ima_qt</c> output).
		/// </remarks>
		/// <param name="timestamp">The time stamp field.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] FormatVersionChunk (uint timestamp = AifcVersion1)
		{
			var data = new byte[4];
			BinaryPrimitives.WriteUInt32BigEndian (data, timestamp);
			return Chunk ("FVER", data);
		}

		/// <summary>
		/// Builds an <c>SSND</c> chunk: the offset and block size fields, both zero, then <paramref name="sampleDataSize"/> zero bytes.
		/// </summary>
		/// <param name="sampleDataSize">The number of sound bytes.</param>
		/// <returns>The chunk bytes.</returns>
		public static byte[] SsndChunk (int sampleDataSize) =>
			Chunk (TestConstants.Aiff.SoundDataChunkId, new byte[8 + sampleDataSize]);

		/// <summary>
		/// Builds one entry of a <c>COMT</c> chunk: time stamp, marker id, text length and the text, padded to an even length.
		/// </summary>
		/// <remarks>AIFF 1.3, Comments chunk: a 32-bit time stamp, a 16-bit marker id and a 16-bit count of text bytes.</remarks>
		/// <param name="timestamp">The time stamp.</param>
		/// <param name="marker">The marker id; 0 is no marker.</param>
		/// <param name="text">The text bytes.</param>
		/// <param name="declaredLength">The count field to write instead of the text length.</param>
		/// <returns>The entry bytes.</returns>
		public static byte[] CommentEntry (uint timestamp, ushort marker, ReadOnlySpan<byte> text, ushort? declaredLength = null)
		{
			var entry = new byte[8 + text.Length + (text.Length & 1)];
			BinaryPrimitives.WriteUInt32BigEndian (entry.AsSpan (0), timestamp);
			BinaryPrimitives.WriteUInt16BigEndian (entry.AsSpan (4), marker);
			BinaryPrimitives.WriteUInt16BigEndian (entry.AsSpan (6), declaredLength ?? (ushort)text.Length);
			text.CopyTo (entry.AsSpan (8));
			return entry;
		}

		/// <summary>
		/// Builds the data of a <c>COMT</c> chunk: the entry count, then the entries.
		/// </summary>
		/// <param name="entries">The entries, as <see cref="CommentEntry"/> builds them.</param>
		/// <returns>The COMT data.</returns>
		public static byte[] CommentsData (params byte[][] entries) =>
			CommentsDataDeclaring ((ushort)entries.Length, entries);

		/// <summary>
		/// Builds the data of a <c>COMT</c> chunk whose count field is <paramref name="declaredCount"/> whatever the entries hold.
		/// </summary>
		/// <param name="declaredCount">The count field.</param>
		/// <param name="entries">The entries.</param>
		/// <returns>The COMT data.</returns>
		public static byte[] CommentsDataDeclaring (ushort declaredCount, params byte[][] entries)
		{
			var data = new List<byte> { (byte)(declaredCount >> 8), (byte)declaredCount };
			foreach (var entry in entries)
				data.AddRange (entry);
			return [.. data];
		}

		/// <summary>
		/// Encodes a sample rate as the 80-bit IEEE 754 extended number a <c>COMM</c> chunk holds.
		/// </summary>
		/// <remarks>Sign and 15-bit exponent biased by 16383, then a 64-bit mantissa with an explicit integer bit; zero is all zeros.</remarks>
		static byte[] ExtendedSampleRate (double value)
		{
			var result = new byte[10];
			var bits = BitConverter.DoubleToInt64Bits (value);
			var exponent = (int)((bits >> 52) & 0x7FF);
			if (exponent == 0)
				return result;

			var mantissa = (ulong)(bits & 0xFFFFFFFFFFFFFL) | (1UL << 52);
			var biased = exponent - 1023 + 16383;
			result[0] = (byte)(((bits < 0 ? 0x80 : 0) | (biased >> 8)) & 0xFF);
			result[1] = (byte)biased;
			BinaryPrimitives.WriteUInt64BigEndian (result.AsSpan (2), mantissa << 11);
			return result;
		}
	}
}
