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

	/// <summary>Records the file a read saw, or the one file the object describes from now on.</summary>
	public void Record (long length)
	{
		_lengths.Clear ();
		_lengths.Add (length);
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

	/// <summary>Whether <paramref name="length"/> is the length of a file the object describes.</summary>
	public bool Describes (long length) => _lengths.Contains (length);

	/// <summary>
	/// The failure a save from <paramref name="length"/> bytes returns when they are not a file the object describes,
	/// or null when they are.
	/// </summary>
	public FileWriteResult? Refuse (string format, long length)
	{
		if (Describes (length))
			return null;

		var read = _lengths.Count > 0 ? _lengths[0] : 0;
		var saved = _lengths.Count switch {
			<= 1 => "",
			2 => $", and the file it saved was {_lengths[1]} bytes",
			_ => $", and the files it saved were {string.Join (", ", _lengths.Skip (1))} bytes",
		};
		return FileWriteResult.Failure (
			$"Cannot save this {format} file: the original data is {length} bytes, but the file it was read from was {read} bytes{saved}.");
	}
}

/// <summary>A read result whose file keeps the lengths of the files it describes.</summary>
internal interface ISourceRecorder
{
	/// <summary>The lengths the file of the result keeps, or null when the read failed.</summary>
	SourceLength? Source { get; }
}
