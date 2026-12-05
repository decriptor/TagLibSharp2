// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// A seekable stream whose synchronous reads throw, as a stream that only reads asynchronously does (an ASP.NET request
/// body with synchronous I/O disallowed, for one). An async read that makes a synchronous read on it fails, so a test
/// over it shows that a read reaches the stream only through <c>ReadAsync</c>.
/// </summary>
public sealed class AsyncOnlyStream (byte[] data) : Stream
{
	readonly MemoryStream _inner = new (data, writable: false);

	public override bool CanRead => true;
	public override bool CanSeek => true;
	public override bool CanWrite => false;
	public override long Length => _inner.Length;
	public override long Position { get => _inner.Position; set => _inner.Position = value; }
	public override void Flush () { }

	public override int Read (byte[] buffer, int offset, int count) =>
		throw new NotSupportedException ("Synchronous read on a stream that reads only asynchronously");

	public override int Read (Span<byte> buffer) =>
		throw new NotSupportedException ("Synchronous read on a stream that reads only asynchronously");

	public override int ReadByte () =>
		throw new NotSupportedException ("Synchronous read on a stream that reads only asynchronously");

	// Stream's own ReadAsync runs the synchronous Read on the thread pool, so both overloads read the bytes here.
	public override Task<int> ReadAsync (byte[] buffer, int offset, int count, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested ();
		return Task.FromResult (_inner.Read (buffer, offset, count));
	}

	public override ValueTask<int> ReadAsync (Memory<byte> buffer, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested ();
		return new ValueTask<int> (_inner.Read (buffer.Span));
	}

	public override long Seek (long offset, SeekOrigin origin) => _inner.Seek (offset, origin);
	public override void SetLength (long value) => throw new NotSupportedException ();
	public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();

	protected override void Dispose (bool disposing)
	{
		if (disposing)
			_inner.Dispose ();
		base.Dispose (disposing);
	}
}
