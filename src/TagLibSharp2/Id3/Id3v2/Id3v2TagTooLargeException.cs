// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// Thrown when an ID3v2 tag, or one of its frames, would be larger than its size field can hold (#275): a syncsafe
/// size holds at most <see cref="MaxSyncSafe"/> (https://id3.org/id3v2.4.0-structure §3.1, §4).
/// </summary>
internal sealed class Id3v2TagTooLargeException : InvalidOperationException
{
	/// <summary>The largest value a 28-bit syncsafe size holds.</summary>
	public const long MaxSyncSafe = 0x0FFFFFFF;

	static readonly AsyncLocal<long?> s_limit = new ();

	/// <summary>The largest tag or frame size allowed: <see cref="MaxSyncSafe"/>, or a test's lower limit.</summary>
	public static long Limit => s_limit.Value ?? MaxSyncSafe;

	/// <summary>
	/// A test seam: lowers <see cref="Limit"/> for the calling flow until disposed, so a test needs no 256 MiB tag.
	/// </summary>
	public static IDisposable LowerLimit (long limit)
	{
		var previous = s_limit.Value;
		s_limit.Value = limit;
		return new Restore (previous);
	}

	sealed class Restore (long? previous) : IDisposable
	{
		public void Dispose () => s_limit.Value = previous;
	}

	public Id3v2TagTooLargeException (string what, long size, long limit = MaxSyncSafe)
		: base ($"The ID3v2 {what} would be {size} bytes, more than an ID3v2 size can hold ({limit}).")
	{
	}

	public Id3v2TagTooLargeException ()
	{
	}

	public Id3v2TagTooLargeException (string message) : base (message)
	{
	}

	public Id3v2TagTooLargeException (string message, Exception innerException) : base (message, innerException)
	{
	}
}
