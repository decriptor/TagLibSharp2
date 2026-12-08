// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// A stream that reads its bytes once, front to back, and cannot seek or report its length or position, as a network
/// or pipe stream does.
/// </summary>
public sealed class NonSeekableStream (Stream inner) : Stream
{
	/// <summary>A stream over <paramref name="data"/>.</summary>
	public NonSeekableStream (byte[] data) : this (new MemoryStream (data, writable: false))
	{
	}

	/// <summary>How many bytes the reads have taken.</summary>
	public long BytesRead { get; private set; }

	public override bool CanRead => true;
	public override bool CanSeek => false;
	public override bool CanWrite => false;
	public override long Length => throw new NotSupportedException ();
	public override long Position { get => throw new NotSupportedException (); set => throw new NotSupportedException (); }
	public override void Flush () { }

	public override int Read (byte[] buffer, int offset, int count)
	{
		var read = inner.Read (buffer, offset, count);
		BytesRead += read;
		return read;
	}

	public override long Seek (long offset, SeekOrigin origin) => throw new NotSupportedException ();
	public override void SetLength (long value) => throw new NotSupportedException ();
	public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();

	protected override void Dispose (bool disposing)
	{
		if (disposing)
			inner.Dispose ();
		base.Dispose (disposing);
	}
}
