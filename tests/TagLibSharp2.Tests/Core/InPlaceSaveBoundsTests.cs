// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.Tracing;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Mpeg;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A save over its source reads the source back to see whether it wrote over it (#179): the bytes it wrote at their
/// offsets, in chunks, never the payload. Measured at payloads of 1 MiB and 4 MiB, an in-place save of an audio file
/// stays under a fixed ceiling. A PNG, JPEG or GIF object holds its whole file, and after a save over
/// its source it holds the file it wrote: that costs one copy of the file.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[DoNotParallelize]
public sealed class InPlaceSaveBoundsTests
{
	const int N = 1024 * 1024;
	const long Ceiling = 256 * 1024;

	static readonly Dictionary<string, Func<int, byte[]>> Audio = new () {
		[".mp3"] = n => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. AacTestBuilder.Mp3Frames (n / 417), .. TestBuilders.Id3v1.CreateTag (title: "Title")],
		[".flac"] = n => [.. TestBuilders.Flac.CreateWithVorbisComment (title: "Title"), .. Sound (n)],
		[".aac"] = n => [.. AacTestBuilder.Id3v2Bytes ("Title"), .. AacTestBuilder.Adts (n / 1024, length: 1024), .. TestBuilders.Id3v1.CreateTag ("Back")],
		[".mpg"] = n => [
			.. new Id3v2Tag { Title = "Title" }.Render ().Span,
			.. MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options {
				VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None, PaddingBytes = n, PaddingPack = 1 })],
		[".untagged.dsf"] = UntaggedDsf,
	};

	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".flac")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	[DataRow (".untagged.dsf")]
	public void InPlaceSave_StaysUnderACeilingAsThePayloadGrows (string fixture)
	{
		var one = InPlaceSave (Audio[fixture] (N), Extension (fixture));
		var four = InPlaceSave (Audio[fixture] (4 * N), Extension (fixture));

		Assert.IsLessThanOrEqualTo (Ceiling, one, $"{fixture} at 1 MiB");
		Assert.IsLessThanOrEqualTo (Ceiling, four, $"{fixture} at 4 MiB");
	}

	// The measure does not depend on what the shared array pool holds (#382). A rent is served from the thread's own
	// buffer, then from the buffers returned on any core, so once 64 chunks have each been a new array the pool holds
	// none, and every chunk the save rents is a new array too. The save then allocates those chunks and the measure
	// is still what it is with the pool full, give or take the few hundred bytes each of the pool's events costs.
	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".flac")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	[DataRow (".untagged.dsf")]
	public void InPlaceSave_MeasuresTheSame_WhenThePoolHoldsNoChunk (string fixture)
	{
		var bytes = Audio[fixture] (N);
		var full = InPlaceSave (bytes, Extension (fixture));
		var held = new List<byte[]> ();
		var chunksAllocated = 0;
		try {
			var empty = InPlaceSave (bytes, Extension (fixture), beforeEachSave: () => {
				using var pool = new PoolAllocations ();
				do {
					pool.Reset ();
					for (var i = 0; i < 64; i++)
						held.Add (ArrayPool<byte>.Shared.Rent (64 * 1024));
				} while (pool.Count < 64);
			}, afterEachSave: pool => chunksAllocated += pool.Count);

			Assert.IsGreaterThan (0, chunksAllocated, "the save rented no chunk the pool had to allocate, so this compared nothing");
			Assert.IsLessThan (4096, Math.Abs (empty - full), $"{fixture}: {full} bytes with the pool full, {empty} with it empty");
		} finally {
			foreach (var chunk in held)
				ArrayPool<byte>.Shared.Return (chunk);
		}
	}

	[TestMethod]
	public void ImageInPlaceSave_CopiesTheFileOnce ()
	{
		static byte[] Png (int n) => Nesting.Concat (
			ImageTestBuilder.PngSignature,
			ImageTestBuilder.PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
			ImageTestBuilder.Text ("Comment", "Old"),
			ImageTestBuilder.PngChunk ("IDAT", new byte[n]),
			ImageTestBuilder.PngChunk ("IEND", []));

		var one = InPlaceSave (Png (N), ".png");
		var four = InPlaceSave (Png (4 * N), ".png");

		// The file is copied once more for each 3 MiB it grows, and not twice.
		Assert.IsGreaterThanOrEqualTo (3L * N, four - one);
		Assert.IsLessThan (6L * N, four - one);
	}

	// TestBuilders.Dsf.CreateMinimal with n bytes of sound: the DSD chunk's file size (offset 12) and the data
	// chunk's size (offset 84) grow with it.
	static byte[] UntaggedDsf (int n)
	{
		var head = TestBuilders.Dsf.CreateMinimal ()[..92];
		BinaryPrimitives.WriteUInt64LittleEndian (head.AsSpan (12), (ulong)(92 + n));
		BinaryPrimitives.WriteUInt64LittleEndian (head.AsSpan (84), (ulong)(12 + n));
		return [.. head, .. Sound (n)];
	}

	// The least a save over the source allocates once the object describes that file, edited each time, not counting
	// what the shared array pool allocated for it. The save rents its 64 KiB chunks from that pool, and whether a
	// rent is served from a buffer the pool holds or by a new array depends on what ran before on this thread and
	// this core, and on whether a collection trimmed the pool (#382). The pool reports each array it allocates
	// (PoolAllocations), so those bytes are taken out and what is left is what the save itself allocates. A pooled
	// buffer over the ceiling, as one the size of the payload would be, fails by itself.
	//
	// The file is in memory (FixedFiles), in buffers made before anything is measured, so the four saves that follow
	// each other do not depend on a disk either: #382 lists saves over a real file that fail on a loaded Windows
	// machine with "Unable to remove the file to be replaced".
	static long InPlaceSave (byte[] bytes, string extension, Action? beforeEachSave = null, Action<PoolAllocations>? afterEachSave = null)
	{
		var files = new FixedFiles (bytes.Length + 64 * 1024);
		var path = "/in" + extension;
		files.WriteAllBytes (path, bytes);
		var read = MediaFile.Read (path, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (IMediaFile)read.File!;
		var edits = 0;
		FileWriteResult saved = default;
		void Save ()
		{
			Edit (file, "Saved " + edits++);
			saved = SavePath (file, null, sync: true, files).GetAwaiter ().GetResult ();
		}

		Save ();
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var least = long.MaxValue;
		using var pool = new PoolAllocations ();
		for (var run = 0; run < 3; run++) {
			beforeEachSave?.Invoke ();
			pool.Reset ();
			var allocated = Bounds.AllocatedBytes (Save);
			Assert.IsTrue (saved.IsSuccess, saved.Error);
			Assert.IsLessThanOrEqualTo (Ceiling, pool.Largest, "the largest buffer the pool allocated for the save");
			least = Math.Min (least, allocated - pool.Bytes);
			afterEachSave?.Invoke (pool);
		}

		var title = "Saved " + (edits - 1);
		Assert.IsGreaterThan (0, Bytes.Count (files.ReadAllBytes (path), System.Text.Encoding.ASCII.GetBytes (title)), "the file holds the last save");
		Assert.AreEqual (0, files.BuffersMade, "the saves needed a buffer made while they were measured");
		return least;
	}

	/// <summary>
	/// Files in memory whose bytes sit in buffers of one size made up front, so writing a file allocates nothing that
	/// grows with it: a new file takes a spare buffer, and a file deleted or replaced gives its buffer back.
	/// </summary>
	sealed class FixedFiles : IFileSystem
	{
		readonly Dictionary<string, (byte[] Buffer, int Length)> _files = new (StringComparer.Ordinal);
		readonly Stack<byte[]> _spare = new ();
		readonly int _capacity;

		public FixedFiles (int capacity)
		{
			_capacity = capacity;
			for (var i = 0; i < 3; i++)
				_spare.Push (new byte[capacity]);
		}

		/// <summary>The buffers made after the first three, which a measured save would be charged for.</summary>
		public int BuffersMade { get; private set; }

		byte[] Spare ()
		{
			if (_spare.Count > 0)
				return _spare.Pop ();
			BuffersMade++;
			return new byte[_capacity];
		}

		void Store (string path, byte[] buffer, int length)
		{
			if (_files.TryGetValue (path, out var old) && !ReferenceEquals (old.Buffer, buffer))
				_spare.Push (old.Buffer);
			_files[path] = (buffer, length);
		}

		(byte[] Buffer, int Length) Held (string path) =>
			_files.TryGetValue (path, out var held) ? held : throw new FileNotFoundException ("File not found", path);

		public bool FileExists (string path) => _files.ContainsKey (path);

		public Stream OpenRead (string path)
		{
			var (buffer, length) = Held (path);
			return new MemoryStream (buffer, 0, length, writable: false);
		}

		public Stream OpenReadWrite (string path) => throw new NotSupportedException ();

		public Stream Create (string path) => new Written (this, path, Spare ());

		public byte[] ReadAllBytes (string path)
		{
			var (buffer, length) = Held (path);
			return buffer.AsSpan (0, length).ToArray ();
		}

		public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default) =>
			Task.FromResult (ReadAllBytes (path));

		public void WriteAllBytes (string path, ReadOnlySpan<byte> data)
		{
			var buffer = Spare ();
			data.CopyTo (buffer);
			Store (path, buffer, data.Length);
		}

		public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
		{
			WriteAllBytes (path, data.Span);
			return Task.CompletedTask;
		}

		public void Delete (string path)
		{
			if (_files.Remove (path, out var held))
				_spare.Push (held.Buffer);
		}

		public void Move (string sourcePath, string destinationPath)
		{
			var (buffer, length) = Held (sourcePath);
			_files.Remove (sourcePath);
			Store (destinationPath, buffer, length);
		}

		public string? GetDirectoryName (string path) => Path.GetDirectoryName (path);

		public string GetFileName (string path) => Path.GetFileName (path);

		public string CombinePath (string path1, string path2) => Path.Combine (path1, path2);

		// A stream over a spare buffer that becomes the file when it is closed.
		sealed class Written : MemoryStream
		{
			readonly FixedFiles _owner;
			readonly string _path;
			readonly byte[] _buffer;
			bool _stored;

			public Written (FixedFiles owner, string path, byte[] buffer)
				: base (buffer, 0, buffer.Length, writable: true)
			{
				_owner = owner;
				_path = path;
				_buffer = buffer;
				SetLength (0);
				_owner.Store (path, buffer, 0);
			}

			protected override void Dispose (bool disposing)
			{
				if (disposing && !_stored) {
					_stored = true;
					_owner.Store (_path, _buffer, (int)Length);
				}

				base.Dispose (disposing);
			}
		}
	}

	/// <summary>
	/// The arrays <see cref="System.Buffers.ArrayPool{T}.Shared"/> allocates on the thread that made this, from the
	/// pool's own event source: <c>BufferAllocated (bufferId, bufferSize, poolId, bucketId, reason)</c> is written, on
	/// the renting thread, each time a rent is not served from a buffer the pool holds.
	/// </summary>
	sealed class PoolAllocations : EventListener
	{
		// An array's header and length, which the pool's bufferSize (the element count) leaves out.
		const int ArrayOverhead = 24;

		readonly int _thread = Environment.CurrentManagedThreadId;

		public long Bytes { get; private set; }

		public int Largest { get; private set; }

		public int Count { get; private set; }

		public void Reset ()
		{
			Bytes = 0;
			Largest = 0;
			Count = 0;
		}

		protected override void OnEventSourceCreated (EventSource eventSource)
		{
			if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
				EnableEvents (eventSource, EventLevel.Informational);
		}

		protected override void OnEventWritten (EventWrittenEventArgs eventData)
		{
			if (eventData.EventName != "BufferAllocated" || Environment.CurrentManagedThreadId != _thread)
				return;
			var size = (int)eventData.Payload![eventData.PayloadNames!.IndexOf ("bufferSize")]!;
			Bytes += size + ArrayOverhead;
			Largest = Math.Max (Largest, size);
			Count++;
		}
	}

	static void Edit (IMediaFile file, string text)
	{
		if (file is StillImageFile image)
			image.Tag!.Comment = text;
		else
			Retitle (file, text);
	}
}
