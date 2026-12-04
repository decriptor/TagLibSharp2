// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// The files a file object describes, by length (#178). <c>SaveToFile (path, span)</c> and its async twin take the
/// payload from the bytes passed in, so those bytes must be one of these files: the file the object was read from,
/// and, for a format whose save leaves the object describing what it wrote, each file it saved. The rule is a length
/// check: another file of the same length passes.
/// </summary>
internal sealed class SourceLength
{
	readonly List<long> _lengths = new (2);

	// The first length is the file the object last saved over its source, not the one it read.
	bool _rewritten;

	/// <summary>Records the file a read saw, the one file the object describes from now on.</summary>
	public void Record (long length)
	{
		_lengths.Clear ();
		_lengths.Add (length);
		_rewritten = false;
	}

	/// <summary>
	/// Records the file a save wrote over the source, for a format that from then on describes that file in place of
	/// the one it read (#179).
	/// </summary>
	public void Rewrote (long length)
	{
		Record (length);
		_rewritten = true;
	}

	/// <summary>
	/// Records the length of the file a read saw in the file of <paramref name="result"/>, when the read made one, and
	/// returns the result. A stream reader passes the stream's length: it parses only part of the stream.
	/// </summary>
	public static TResult Recorded<TResult> (TResult result, long length) where TResult : ISourceRecorder
	{
		result.Source?.Record (length);
		return result;
	}

	/// <summary>
	/// Adds the file a successful save wrote, for a format whose state then describes that file. A write of
	/// <see cref="int.MaxValue"/> bytes or more reports <see cref="int.MaxValue"/>
	/// (<see cref="FileWriteResult.BytesWritten"/> is an <see cref="int"/>), which is not the file's length, so that
	/// count is not added.
	/// </summary>
	public FileWriteResult Saved (FileWriteResult result)
	{
		if (result.IsSuccess && result.BytesWritten < int.MaxValue && !_lengths.Contains (result.BytesWritten))
			_lengths.Add (result.BytesWritten);
		return result;
	}

	/// <inheritdoc cref="Saved(FileWriteResult)"/>
	public async Task<FileWriteResult> Saved (Task<FileWriteResult> save) =>
		Saved (await save.ConfigureAwait (false));

	/// <summary>
	/// The length of the file the read saw, or of the file the object last saved over its source (<see cref="Rewrote"/>);
	/// null before a read recorded one.
	/// </summary>
	public long? First => _lengths.Count > 0 ? _lengths[0] : null;

	/// <summary>Whether <paramref name="length"/> is the length of a file the object describes.</summary>
	public bool Describes (long length) => _lengths.Contains (length);

	/// <summary>
	/// The failure a save from <paramref name="length"/> bytes returns when they are not a file the object describes,
	/// or null when they are. <paramref name="bytes"/> names them in the message: the original data a span save was
	/// given, or the source file a path save copies from.
	/// </summary>
	public FileWriteResult? Refuse (string format, long length, string bytes = "the original data")
	{
		if (Describes (length))
			return null;

		var first = _lengths.Count > 0 ? _lengths[0] : 0;
		var described = _rewritten ? "the file it last saved over its source" : "the file it was read from";
		var saved = _lengths.Count switch {
			<= 1 => "",
			2 => $", and the file it saved was {_lengths[1]} bytes",
			_ => $", and the files it saved were {string.Join (", ", _lengths.Skip (1))} bytes",
		};
		return FileWriteResult.Failure (
			$"Cannot save this {format} file: {bytes} is {length} bytes, but {described} was {first} bytes{saved}.");
	}
}

/// <summary>A read result whose file keeps the lengths of the files it describes.</summary>
internal interface ISourceRecorder
{
	/// <summary>The lengths the file of the result keeps, or null when the read failed.</summary>
	SourceLength? Source { get; }
}
