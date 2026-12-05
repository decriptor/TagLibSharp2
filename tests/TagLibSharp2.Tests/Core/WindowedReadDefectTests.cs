// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Riff;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
public class WindowedReadDefectTests
{
	[TestMethod]
	public void Read_TwoDataChunks_DurationUsesTheFirstAndSaveKeepsBoth ()
	{
		var first = new byte[] { 0x01, 0x01, 0x01, 0x01 };
		var second = new byte[] { 0x02, 0x02, 0x02, 0x02, 0x02, 0x02 };
		var wav = TwoDataChunks (first, second, "Window");
		var files = new MockFileSystem ();
		files.AddFile ("/song.wav", wav);

		var streamed = MediaFile.Read ("/song.wav", files);
		var loaded = MediaFile.ReadFromData (wav, "song.wav");

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual ("Window", streamed.Tag!.Title);
		Assert.AreEqual (Duration (loaded), Duration (streamed));
		Assert.AreEqual (TimeSpan.FromSeconds (first.Length / 8000.0), Duration (streamed));

		streamed.Tag.Title = "After";
		var saved = streamed.GetFileAs<WavFile> ()!.SaveToFile ("/song.wav", files);
		Assert.IsTrue (saved.IsSuccess, saved.Error);

		var payloads = DataPayloads (files.ReadAllBytes ("/song.wav"));
		Assert.HasCount (2, payloads);
		CollectionAssert.AreEqual (first, payloads[0]);
		CollectionAssert.AreEqual (second, payloads[1]);
		Assert.AreEqual ("After", MediaFile.Read ("/song.wav", files).Tag!.Title);
	}

	[TestMethod]
	public void Read_EmptySecondDataChunk_DoesNotClearTheFirstPayload ()
	{
		var first = new byte[] { 0x01, 0x01, 0x01, 0x01 };
		var wav = TwoDataChunks (first, [], "Window");
		var files = new MockFileSystem ();
		files.AddFile ("/song.wav", wav);

		var streamed = MediaFile.Read ("/song.wav", files);
		var loaded = MediaFile.ReadFromData (wav, "song.wav");

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual (Duration (loaded), Duration (streamed));
		Assert.AreEqual (TimeSpan.FromSeconds (0.0005), Duration (streamed));

		var saved = streamed.GetFileAs<WavFile> ()!.SaveToFile ("/song.wav", files);
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var payloads = DataPayloads (files.ReadAllBytes ("/song.wav"));
		Assert.HasCount (2, payloads);
		CollectionAssert.AreEqual (first, payloads[0]);
		Assert.IsEmpty (payloads[1]);
	}

	// The save copies the 2 GB of samples from the source, as an AIFF save copies its sound (#203); it used to refuse
	// them as past what an array holds. The samples are a Kit.SparseFile run, checked byte for byte as they stream.
	[TestMethod]
	public void Read_DataChunkPastTwoGigabytes_KeepsTheFollowingTitleAndSavesTheSamples ()
	{
		var layout = PastTwoGigabytes ();
		var files = new Kit.SparseFileSystem ();
		files.Add ("/song.wav", new Kit.SparseFile (layout.Head, layout.Hole, layout.Tail));
		using var opened = files.OpenRead ("/song.wav");
		var streamed = WavFile.Read (opened, "/song.wav", files);

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual ("Window", streamed.File!.Title);
		Assert.AreEqual (TimeSpan.FromSeconds (0x80000000 / 8000.0), streamed.File.Properties.Duration);

		var saved = streamed.File.SaveToFile ("/song.wav", files);
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		Assert.AreEqual (0x80000000L, files.Get ("/song.wav").RunLength, "the samples, byte for byte");
		using var back = files.OpenRead ("/song.wav");
		Assert.AreEqual ("Window", WavFile.Read (back, "/song.wav", files).File!.Title);
	}

	[TestMethod]
	public void Read_XingByteCountPastFourGigabytes_UsesTheFrameCount ()
	{
		var mp3 = new SparseMp3 (XingPastFourGigabytes ());
		var streamed = MediaFile.Read (mp3, "song.mp3");

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual (TimeSpan.FromSeconds (100 * 1152 / 44100.0), Duration (streamed));
	}

	[TestMethod]
	public async Task ReadAsync_XingByteCountPastFourGigabytes_UsesTheFrameCount ()
	{
		var mp3 = new SparseMp3 (XingPastFourGigabytes ());
		var streamed = await MediaFile.ReadAsync (mp3, "song.mp3");

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual (TimeSpan.FromSeconds (100 * 1152 / 44100.0), Duration (streamed));
	}

	static TimeSpan Duration (MediaFileResult result) =>
		((IMediaFile)result.File!).AudioProperties!.Duration;

	static byte[] TwoDataChunks (byte[] first, byte[] second, string title) => TestBuilders.Riff.Form ("WAVE",
		TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload (channels: 1, sampleRate: 8000, bitsPerSample: 8)),
		TestBuilders.Riff.Chunk ("data", first),
		TestBuilders.Riff.Chunk ("data", second),
		InfoChunk (title));

	// A LIST of an INFO list holding the title, with no pad after an odd INAM or after the LIST.
	static byte[] InfoChunk (string title) => TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (null, ("INAM", title)), padByte: null);

	static List<byte[]> DataPayloads (byte[] wav)
	{
		var payloads = new List<byte[]> ();
		var offset = 12;
		while (offset + 8 <= wav.Length) {
			var id = Encoding.ASCII.GetString (wav, offset, 4);
			var size = BitConverter.ToUInt32 (wav, offset + 4);
			var start = offset + 8;
			if (id == "data") {
				var count = (int)Math.Min (size, (uint)Math.Max (0, wav.Length - start));
				var payload = new byte[count];
				Buffer.BlockCopy (wav, start, payload, 0, count);
				payloads.Add (payload);
			}

			var step = 8L + size + (size & 1);
			if (step <= 0 || offset + step > wav.Length)
				break;
			offset += (int)step;
		}

		return payloads;
	}

	static SparseLayout PastTwoGigabytes ()
	{
		var tail = InfoChunk ("Window");
		var head = TestBuilders.Riff.FormDeclaring ("WAVE", 0,
			TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload (channels: 1, sampleRate: 8000, bitsPerSample: 8)),
			TestBuilders.Riff.Chunk ("data", [], declaredSize: 0x80000000));
		var total = head.Length + 0x80000000L + tail.Length;
		BinaryPrimitives.WriteUInt32LittleEndian (head.AsSpan (4), (uint)(total - 8));
		return new SparseLayout (head, 0x80000000L, tail);
	}

	static SparseLayout XingPastFourGigabytes ()
	{
		var header = new byte[] { 0xFF, 0xFB, 0x90, 0x00 };
		Assert.IsTrue (MpegFrame.TryParse (new BinaryData (header), 0, out var frame));
		var audio = new byte[frame!.FrameSize + MpegFrame.HeaderSize];
		header.CopyTo (audio, 0);
		header.CopyTo (audio, frame.FrameSize);
		audio[36] = (byte)'X';
		audio[37] = (byte)'i';
		audio[38] = (byte)'n';
		audio[39] = (byte)'g';
		audio[40] = 0;
		audio[41] = 0;
		audio[42] = 0;
		audio[43] = 0x03;
		audio[44] = 0;
		audio[45] = 0;
		audio[46] = 0;
		audio[47] = 100;
		audio[48] = 0;
		audio[49] = 0;
		audio[50] = 0x17;
		audio[51] = 0x70;
		return new SparseLayout (audio, (long)uint.MaxValue + 5000 - audio.Length, []);
	}

	internal readonly struct SparseLayout
	{
		public SparseLayout (byte[] head, long hole, byte[] tail)
		{
			Head = head;
			Hole = hole;
			Tail = tail;
		}

		public byte[] Head { get; }

		public long Hole { get; }

		public byte[] Tail { get; }

		public long Length => Head.Length + Hole + Tail.Length;
	}

	sealed class SparseMp3 : SparseStream
	{
		public SparseMp3 (SparseLayout layout) : base (layout)
		{
		}
	}

	class SparseStream : Stream
	{
		readonly SparseLayout _layout;
		long _position;

		public SparseStream (SparseLayout layout) => _layout = layout;

		public override bool CanRead => true;

		public override bool CanSeek => true;

		public override bool CanWrite => false;

		public override long Length => _layout.Length;

		public override long Position {
			get => _position;
			set => _position = value;
		}

		public override void Flush ()
		{
		}

		public override int Read (byte[] buffer, int offset, int count)
		{
			if (count <= 0 || _position >= Length)
				return 0;

			var written = 0;
			while (written < count && _position < Length) {
				var tailAt = _layout.Head.Length + _layout.Hole;
				if (_position < _layout.Head.Length) {
					var n = (int)Math.Min (count - written, _layout.Head.Length - _position);
					Buffer.BlockCopy (_layout.Head, (int)_position, buffer, offset + written, n);
					_position += n;
					written += n;
				} else if (_position < tailAt) {
					var n = (int)Math.Min (count - written, tailAt - _position);
					Array.Clear (buffer, offset + written, n);
					_position += n;
					written += n;
				} else {
					var tailOffset = (int)(_position - tailAt);
					var n = Math.Min (count - written, _layout.Tail.Length - tailOffset);
					if (n <= 0)
						break;
					Buffer.BlockCopy (_layout.Tail, tailOffset, buffer, offset + written, n);
					_position += n;
					written += n;
				}
			}

			return written;
		}

		public override long Seek (long offset, SeekOrigin origin)
		{
			_position = origin switch {
				SeekOrigin.Begin => offset,
				SeekOrigin.Current => _position + offset,
				SeekOrigin.End => Length + offset,
				_ => throw new ArgumentOutOfRangeException (nameof (origin))
			};
			return _position;
		}

		public override void SetLength (long value) => throw new NotSupportedException ();

		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}
}
