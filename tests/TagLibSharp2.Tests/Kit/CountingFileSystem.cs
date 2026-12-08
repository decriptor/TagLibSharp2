// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// A <see cref="MockFileSystem"/> whose read streams count what they read, to pin how much a path read reads
/// (<see cref="BytesRead"/> over every stream it opened) and whether it loaded the whole file instead
/// (<see cref="ReadAllBytesCalls"/>).
/// </summary>
public sealed class CountingFileSystem : IFileSystem
{
	readonly MockFileSystem _inner = new ();
	readonly List<CountingStream> _opened = [];
	readonly int _readBufferSize;

	/// <summary>
	/// <paramref name="readBufferSize"/> wraps each <see cref="OpenRead"/> in a <see cref="BufferedStream"/> of that
	/// size, the buffer <c>File.OpenRead</c> uses (4096), so <see cref="BytesRead"/> counts bytes pulled from the
	/// underlying stream rather than the calls the reader makes.
	/// </summary>
	public CountingFileSystem (int readBufferSize = 0) => _readBufferSize = readBufferSize;

	/// <summary>The bytes read through every stream <see cref="OpenRead"/> returned.</summary>
	public long BytesRead => _opened.Sum (stream => stream.BytesRead);

	/// <summary>The calls to <see cref="ReadAllBytes"/> and <see cref="ReadAllBytesAsync"/>.</summary>
	public int ReadAllBytesCalls { get; private set; }

	public void AddFile (string path, byte[] data) => _inner.AddFile (path, data);

	/// <summary>Reads <paramref name="path"/> directly from the inner store without counting as a read operation.</summary>
	public byte[]? Peek (string path) => _inner.FileExists (path) ? _inner.ReadAllBytes (path) : null;

	public Stream OpenRead (string path)
	{
		var stream = new CountingStream (_inner.OpenRead (path));
		_opened.Add (stream);
		return _readBufferSize > 0 ? new BufferedStream (stream, _readBufferSize) : stream;
	}

	public bool FileExists (string path) => _inner.FileExists (path);
	public Stream OpenReadWrite (string path) => _inner.OpenReadWrite (path);
	public Stream Create (string path) => _inner.Create (path);

	public byte[] ReadAllBytes (string path)
	{
		ReadAllBytesCalls++;
		return _inner.ReadAllBytes (path);
	}

	public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default)
	{
		ReadAllBytesCalls++;
		return _inner.ReadAllBytesAsync (path, cancellationToken);
	}

	public void WriteAllBytes (string path, ReadOnlySpan<byte> data) => _inner.WriteAllBytes (path, data);
	public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) => _inner.WriteAllBytesAsync (path, data, cancellationToken);
	public void Delete (string path) => _inner.Delete (path);
	public void Move (string sourcePath, string destinationPath) => _inner.Move (sourcePath, destinationPath);
	public string? GetDirectoryName (string path) => _inner.GetDirectoryName (path);
	public string GetFileName (string path) => _inner.GetFileName (path);
	public string CombinePath (string path1, string path2) => _inner.CombinePath (path1, path2);
}
