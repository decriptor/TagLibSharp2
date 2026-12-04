// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// A <see cref="MockFileSystem"/> that fails one operation of its choosing with an <see cref="IOException"/>. Every
/// call that opens, reads, writes, moves or deletes a file is an operation, and so is every read, write and flush on a
/// stream it opened. <see cref="Operations"/> counts them, so a first run with no fault finds how many a save makes, and
/// a run per index fails each in turn.
/// </summary>
public sealed class FaultInjectingFileSystem : IFileSystem
{
	readonly MockFileSystem _inner = new ();

	/// <summary>The index of the operation to fail, or null to fail none.</summary>
	public int? FailAt { get; set; }

	/// <summary>How many operations ran since the count was last reset.</summary>
	public int Operations { get; private set; }

	/// <summary>Whether the fault was raised.</summary>
	public bool Faulted { get; private set; }

	/// <summary>Starts a new count and clears <see cref="Faulted"/>; <paramref name="failAt"/> picks the operation to fail.</summary>
	public void Arm (int? failAt)
	{
		FailAt = failAt;
		Operations = 0;
		Faulted = false;
	}

	public void AddFile (string path, byte[] data) => _inner.AddFile (path, data);

	/// <summary>Every file and its bytes.</summary>
	public IReadOnlyDictionary<string, byte[]> Files => _inner.GetAllFiles ();

	public bool FileExists (string path) => _inner.FileExists (path);
	public Stream OpenRead (string path) => new Counted (Step (() => _inner.OpenRead (path)), this);
	public Stream OpenReadWrite (string path) => new Counted (Step (() => _inner.OpenReadWrite (path)), this);
	public Stream Create (string path) => new Counted (Step (() => _inner.Create (path)), this);
	public byte[] ReadAllBytes (string path) => Step (() => _inner.ReadAllBytes (path));
	public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default) => Step (() => _inner.ReadAllBytesAsync (path, cancellationToken));

	public void WriteAllBytes (string path, ReadOnlySpan<byte> data)
	{
		Step ();
		_inner.WriteAllBytes (path, data);
	}

	public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
		Step (() => _inner.WriteAllBytesAsync (path, data, cancellationToken));

	public void Delete (string path) => Step (() => { _inner.Delete (path); return 0; });
	public void Move (string sourcePath, string destinationPath) => Step (() => { _inner.Move (sourcePath, destinationPath); return 0; });
	public string? GetDirectoryName (string path) => _inner.GetDirectoryName (path);
	public string GetFileName (string path) => _inner.GetFileName (path);
	public string CombinePath (string path1, string path2) => _inner.CombinePath (path1, path2);

	void Step ()
	{
		if (Operations++ == FailAt) {
			Faulted = true;
			throw new IOException ($"injected fault at operation {FailAt}");
		}
	}

	T Step<T> (Func<T> operation)
	{
		Step ();
		return operation ();
	}

	sealed class Counted (Stream inner, FaultInjectingFileSystem owner) : Stream
	{
		public override bool CanRead => inner.CanRead;
		public override bool CanSeek => inner.CanSeek;
		public override bool CanWrite => inner.CanWrite;
		public override long Length => inner.Length;
		public override long Position { get => inner.Position; set => inner.Position = value; }
		public override void Flush () => owner.Step (() => { inner.Flush (); return 0; });
		public override int Read (byte[] buffer, int offset, int count) => owner.Step (() => inner.Read (buffer, offset, count));
		public override long Seek (long offset, SeekOrigin origin) => inner.Seek (offset, origin);
		public override void SetLength (long value) => inner.SetLength (value);
		public override void Write (byte[] buffer, int offset, int count) => owner.Step (() => { inner.Write (buffer, offset, count); return 0; });

		protected override void Dispose (bool disposing)
		{
			if (disposing)
				inner.Dispose ();
			base.Dispose (disposing);
		}
	}
}
