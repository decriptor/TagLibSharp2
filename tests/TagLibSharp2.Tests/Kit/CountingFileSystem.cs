// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// A <see cref="MockFileSystem"/> whose read streams count what they read, to pin how much a path read reads
/// (<see cref="BytesRead"/> over every stream it opened).
/// </summary>
public sealed class CountingFileSystem : IFileSystem
{
	readonly MockFileSystem _inner = new ();
	readonly List<CountingStream> _opened = [];

	public long BytesRead => _opened.Sum (stream => stream.BytesRead);

	public void AddFile (string path, byte[] data) => _inner.AddFile (path, data);

	public Stream OpenRead (string path)
	{
		var stream = new CountingStream (_inner.OpenRead (path));
		_opened.Add (stream);
		return stream;
	}

	public bool FileExists (string path) => _inner.FileExists (path);
	public Stream OpenReadWrite (string path) => _inner.OpenReadWrite (path);
	public Stream Create (string path) => _inner.Create (path);
	public byte[] ReadAllBytes (string path) => _inner.ReadAllBytes (path);
	public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default) => _inner.ReadAllBytesAsync (path, cancellationToken);
	public void WriteAllBytes (string path, ReadOnlySpan<byte> data) => _inner.WriteAllBytes (path, data);
	public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) => _inner.WriteAllBytesAsync (path, data, cancellationToken);
	public void Delete (string path) => _inner.Delete (path);
	public void Move (string sourcePath, string destinationPath) => _inner.Move (sourcePath, destinationPath);
	public string? GetDirectoryName (string path) => _inner.GetDirectoryName (path);
	public string GetFileName (string path) => _inner.GetFileName (path);
	public string CombinePath (string path1, string path2) => _inner.CombinePath (path1, path2);
}
