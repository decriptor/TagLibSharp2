// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// A file of a head, a run of <see cref="Pattern"/> bytes and a tail. The run costs nothing to hold, so a file of
/// several gigabytes is a few hundred bytes of memory, and a save that copies its run is checked as it streams.
/// </summary>
internal sealed class SparseFile (byte[] head, long runLength, byte[] tail)
{
	public byte[] Head { get; } = head;

	public long RunLength { get; } = runLength;

	public byte[] Tail { get; } = tail;

	public long Length => Head.Length + RunLength + Tail.Length;

	/// <summary>Where the run starts.</summary>
	public long RunStart => Head.Length;

	/// <summary>Copies the bytes at <paramref name="position"/> into <paramref name="into"/>.</summary>
	public void Read (long position, Span<byte> into)
	{
		while (!into.IsEmpty) {
			int count;
			if (position < Head.Length) {
				count = (int)Math.Min (into.Length, Head.Length - position);
				Head.AsSpan ((int)position, count).CopyTo (into);
			} else if (position < RunStart + RunLength) {
				count = (int)Math.Min (into.Length, RunStart + RunLength - position);
				count = Pattern.Copy (position - RunStart, into[..count]);
			} else {
				var at = position - RunStart - RunLength;
				count = (int)Math.Min (into.Length, Tail.Length - at);
				Tail.AsSpan ((int)at, count).CopyTo (into);
			}

			position += count;
			into = into[count..];
		}
	}
}

/// <summary>
/// The bytes of a <see cref="SparseFile"/>'s run: a pseudo-random block of a prime length, repeated. A run copied to
/// another offset, cut, or shifted by any number of bytes but a multiple of <see cref="Period"/> no longer matches.
/// </summary>
internal static class Pattern
{
	public const int Period = 65_521;

	// A run is found in a written file by its first bytes.
	public const int SignatureLength = 64;

	static readonly byte[] Block = Make ();

	public static ReadOnlySpan<byte> Signature => Block.AsSpan (0, SignatureLength);

	/// <summary>Copies the run's bytes from <paramref name="index"/> into <paramref name="into"/>, up to the end of a block.</summary>
	public static int Copy (long index, Span<byte> into)
	{
		var at = (int)(index % Period);
		var count = Math.Min (into.Length, Period - at);
		Block.AsSpan (at, count).CopyTo (into);
		return count;
	}

	/// <summary>How many of <paramref name="data"/>'s first bytes are the run's bytes from <paramref name="index"/>.</summary>
	public static int Matching (long index, ReadOnlySpan<byte> data)
	{
		var matched = 0;
		while (matched < data.Length) {
			var at = (int)((index + matched) % Period);
			var count = Math.Min (data.Length - matched, Period - at);
			var same = data.Slice (matched, count).CommonPrefixLength (Block.AsSpan (at, count));
			matched += same;
			if (same < count)
				break;
		}

		return matched;
	}

	static byte[] Make ()
	{
		var block = new byte[Period];
		var state = 0x2545F491u;
		for (var i = 0; i < block.Length; i++) {
			state ^= state << 13;
			state ^= state >> 17;
			state ^= state << 5;
			block[i] = (byte)state;
		}

		return block;
	}
}

/// <summary>
/// A file system of <see cref="SparseFile"/>s. A file written to it is kept as a head, the run of
/// <see cref="Pattern"/> bytes the writer copied (found by its first bytes, then checked byte by byte as it streams),
/// and a tail; at most 16 MB of head and of tail, so a save that copies a run of gigabytes needs no more memory.
/// </summary>
internal sealed class SparseFileSystem : IFileSystem
{
	const int MaxKept = 16 << 20;

	readonly Dictionary<string, SparseFile> _files = new (StringComparer.Ordinal);

	public void Add (string path, SparseFile file) => _files[path] = file;

	public SparseFile Get (string path) => _files.TryGetValue (path, out var file) ? file : throw new FileNotFoundException (path);

	public bool FileExists (string path) => _files.ContainsKey (path);

	public Stream OpenRead (string path) => new Reader (Get (path));

	public Stream OpenReadWrite (string path) => throw new NotSupportedException ("A sparse file is written whole.");

	public Stream Create (string path) => new Sink (this, path);

	public byte[] ReadAllBytes (string path)
	{
		var file = Get (path);
		if (file.Length > MaxKept)
			throw new IOException ($"{path} is {file.Length} bytes; a sparse file is read whole only up to {MaxKept}");
		var bytes = new byte[file.Length];
		file.Read (0, bytes);
		return bytes;
	}

	public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default) =>
		Task.FromResult (ReadAllBytes (path));

	public void WriteAllBytes (string path, ReadOnlySpan<byte> data)
	{
		using var sink = Create (path);
		sink.Write (data);
	}

	public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
	{
		WriteAllBytes (path, data.Span);
		return Task.CompletedTask;
	}

	public void Delete (string path) => _files.Remove (path);

	public void Move (string sourcePath, string destinationPath)
	{
		_files[destinationPath] = Get (sourcePath);
		_files.Remove (sourcePath);
	}

	public string? GetDirectoryName (string path) => Path.GetDirectoryName (path);

	public string GetFileName (string path) => Path.GetFileName (path);

	public string CombinePath (string path1, string path2) => Path.Combine (path1, path2);

	sealed class Reader (SparseFile file) : Stream
	{
		long _position;

		public override bool CanRead => true;
		public override bool CanSeek => true;
		public override bool CanWrite => false;
		public override long Length => file.Length;

		public override long Position {
			get => _position;
			set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException (nameof (value));
		}

		public override int Read (byte[] buffer, int offset, int count) => Read (buffer.AsSpan (offset, count));

		public override int Read (Span<byte> buffer)
		{
			var count = (int)Math.Max (0, Math.Min (buffer.Length, file.Length - _position));
			file.Read (_position, buffer[..count]);
			_position += count;
			return count;
		}

		public override long Seek (long offset, SeekOrigin origin) => Position = origin switch {
			SeekOrigin.Begin => offset,
			SeekOrigin.Current => _position + offset,
			_ => file.Length + offset,
		};

		public override void Flush () { }
		public override void SetLength (long value) => throw new NotSupportedException ();
		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}

	// Head until the run's signature is written, then the run while each byte matches, then the tail. A writer may
	// seek back to patch a size in the head or the tail; a patch over the run must leave it as it was.
	sealed class Sink (SparseFileSystem owner, string path) : Stream
	{
		readonly MemoryStream _head = new ();
		readonly MemoryStream _tail = new ();
		long _runLength = -1;
		bool _inTail;
		long _length;
		long _position;
		bool _committed;

		public override bool CanRead => false;
		public override bool CanSeek => true;
		public override bool CanWrite => true;
		public override long Length => _length;

		public override long Position {
			get => _position;
			set => _position = value >= 0 && value <= _length ? value : throw new IOException ("A sparse file is written in order, then patched");
		}

		public override long Seek (long offset, SeekOrigin origin) => Position = origin switch {
			SeekOrigin.Begin => offset,
			SeekOrigin.Current => _position + offset,
			_ => _length + offset,
		};

		public override void Write (byte[] buffer, int offset, int count) => Write (buffer.AsSpan (offset, count));

		public override void Write (ReadOnlySpan<byte> data)
		{
			if (_position < _length) {
				Patch (data);
				return;
			}

			_length += data.Length;
			_position = _length;
			if (_inTail) {
				Keep (_tail, data);
				return;
			}

			if (_runLength < 0) {
				var searchFrom = (int)Math.Max (0, _head.Length - (Pattern.SignatureLength - 1));
				Keep (_head, data);
				var held = _head.GetBuffer ().AsSpan (0, (int)_head.Length);
				var found = held[searchFrom..].IndexOf (Pattern.Signature);
				if (found < 0)
					return;

				var start = searchFrom + found;
				var after = held[start..].ToArray ();
				_head.SetLength (start);
				_runLength = 0;
				data = after;
			}

			var matched = Pattern.Matching (_runLength, data);
			_runLength += matched;
			if (matched < data.Length) {
				_inTail = true;
				Keep (_tail, data[matched..]);
			}
		}

		void Patch (ReadOnlySpan<byte> data)
		{
			if (_position + data.Length > _length)
				throw new IOException ("A patch runs past the end of a sparse file");
			var runStart = _runLength < 0 ? _length : _head.Length;
			var runEnd = runStart + Math.Max (0, _runLength);
			if (_position + data.Length <= runStart) {
				data.CopyTo (_head.GetBuffer ().AsSpan ((int)_position));
			} else if (_position >= runEnd) {
				data.CopyTo (_tail.GetBuffer ().AsSpan ((int)(_position - runEnd)));
			} else if (_position < runStart || _position + data.Length > runEnd || Pattern.Matching (_position - runStart, data) < data.Length) {
				throw new IOException ("A patch changes the run of a sparse file");
			}

			_position += data.Length;
		}

		static void Keep (MemoryStream into, ReadOnlySpan<byte> data)
		{
			if (into.Length + data.Length > MaxKept)
				throw new IOException ($"A sparse file keeps at most {MaxKept} bytes before and after its run");
			into.Write (data);
		}

		protected override void Dispose (bool disposing)
		{
			if (disposing && !_committed) {
				_committed = true;
				owner._files[path] = new SparseFile (_head.ToArray (), Math.Max (0, _runLength), _tail.ToArray ());
			}

			base.Dispose (disposing);
		}

		public override void Flush () { }
		public override int Read (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
		public override void SetLength (long value) => throw new NotSupportedException ();
	}
}
