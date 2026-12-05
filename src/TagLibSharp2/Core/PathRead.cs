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
		} catch (IOException ex) {
			return failure ($"Failed to read file: {ex.Message}");
		} catch (UnauthorizedAccessException ex) {
			return failure ($"Access denied: {ex.Message}");
		} catch (OperationCanceledException) {
			return failure ("Operation was cancelled");
		}
	}
}
