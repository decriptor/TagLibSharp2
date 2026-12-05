// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// A format's own path read through the stream reader <see cref="MediaFile.Read(string, IFileSystem?)"/> uses, so the
/// two give the same object (#282): the payload stays on disk, and a save after a save over the source copies it from
/// the file that save wrote. A failure to open or read the file is a result, worded as
/// <see cref="FileHelper.SafeReadAllBytes"/> words it.
/// </summary>
internal static class PathRead
{
	/// <summary>Opens <paramref name="path"/> and hands the stream to <paramref name="read"/>.</summary>
	public static TResult Read<TResult> (string path, IFileSystem? fileSystem, Func<Stream, IFileSystem, TResult> read,
		Func<string, TResult> failure, CancellationToken cancellationToken = default)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (path is null)
			throw new ArgumentNullException (nameof (path));
#else
		ArgumentNullException.ThrowIfNull (path);
#endif

		var fs = fileSystem ?? DefaultFileSystem.Instance;
		if (!fs.FileExists (path))
			return failure ($"File not found: {path}");

		try {
			cancellationToken.ThrowIfCancellationRequested ();
			using var stream = fs.OpenRead (path);
			return read (stream, fs);
		} catch (Exception ex) when (Describe (ex, path) is { } message) {
			return failure (message);
		}
	}

	/// <summary>
	/// <see cref="Read{TResult}"/> for a format's ReadFromFileAsync, which reads synchronously: whatever it throws, a null
	/// path included, faults the task, as an async method reports it. A cancellation is the failure result
	/// <see cref="Read{TResult}"/> gives every path read ("Operation was cancelled").
	/// </summary>
	public static Task<TResult> ReadAsync<TResult> (string path, IFileSystem? fileSystem, Func<Stream, IFileSystem, TResult> read,
		Func<string, TResult> failure, CancellationToken cancellationToken)
	{
		try {
			return Task.FromResult (Read (path, fileSystem, read, failure, cancellationToken));
#pragma warning disable CA1031 // Not swallowed: the task carries it, as an async method's would.
		} catch (Exception ex) {
			return Task.FromException<TResult> (ex);
		}
#pragma warning restore CA1031
	}

	/// <summary>
	/// The failure a path read reports for <paramref name="ex"/>, or null for an exception that is not a read failure:
	/// the one wording for every path read, <see cref="MediaFile.Read(string, IFileSystem?)"/> and its async twin included.
	/// The stream readers ASF and DFF use seek through the headers and leave the payload on disk (#282), synchronously,
	/// as <see cref="MediaFile.ReadAsync(string, IFileSystem?, CancellationToken)"/> reads those formats too.
	/// </summary>
	public static string? Describe (Exception ex, string path) => ex switch {
		FileNotFoundException or DirectoryNotFoundException => $"File not found: {path}",
		IOException => $"Failed to read file: {ex.Message}",
		UnauthorizedAccessException => $"Access denied: {ex.Message}",
		OperationCanceledException => "Operation was cancelled",
		_ => null,
	};
}
