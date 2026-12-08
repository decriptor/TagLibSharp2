// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// One input file for the format contracts: a name (the format, then the variant, as rows and known failures give it),
/// the file's extension, and its bytes, built in code or read from the corpus.
/// </summary>
public sealed class ContractFixture
{
	readonly Lazy<byte[]> _bytes;
	readonly Lazy<Type?> _fileType;

	public ContractFixture (string name, string extension, Func<byte[]> build, bool fromCorpus = false)
	{
		Name = name;
		Extension = extension;
		FromCorpus = fromCorpus;
		_bytes = new (build);
		_fileType = new (() => {
			var result = MediaFile.ReadFromData (Bytes, SourcePath);
			using (result.File as IDisposable)
				return result is { IsSuccess: true, File: IMediaFile file } ? file.GetType () : null;
		});
	}

	/// <summary>The fixture's name: the format, then the variant (<c>mp3.v23</c>), or <c>corpus:</c> and the file's path.</summary>
	public string Name { get; }

	/// <summary>The extension the file is stored under, which the detection's extension fallback reads.</summary>
	public string Extension { get; }

	/// <summary>Whether the file is a real file from <see cref="Corpus.Variable"/>, rather than one built in code.</summary>
	public bool FromCorpus { get; }

	/// <summary>
	/// Whether every save of the file must succeed: a fixture built in code is a well-formed file, so a refusal is a
	/// regression. A corpus file may be one the library refuses (a malformed file), and a refusal is then the result.
	/// </summary>
	public bool MustSave => !FromCorpus;

	/// <summary>The file's bytes. Each call returns the same array: copy it before changing it.</summary>
	public byte[] Bytes => _bytes.Value;

	/// <summary>The path the file is stored at in a contract's file system.</summary>
	public string SourcePath => "/in" + Extension;

	/// <summary>The type <see cref="MediaFile"/> reads the file as, or null when it does not read.</summary>
	public Type? FileType => _fileType.Value;

	/// <summary>A file system holding only this file, at <see cref="SourcePath"/>.</summary>
	public MockFileSystem NewFileSystem ()
	{
		var files = new MockFileSystem ();
		files.AddFile (SourcePath, [.. Bytes]);
		return files;
	}

	/// <summary>Reads the file from a new file system on <paramref name="entry"/>, failing the test when it does not read.</summary>
	public (IMediaFile File, MockFileSystem Files) Open (ReadEntry entry)
	{
		var files = NewFileSystem ();
		return (Open (entry, files), files);
	}

	/// <summary>
	/// Reads the file on <paramref name="entry"/> from <paramref name="files"/>, which holds it at <see cref="SourcePath"/>,
	/// failing the test when it does not read.
	/// </summary>
	public IMediaFile Open (ReadEntry entry, IFileSystem files)
	{
		var (file, error) = entry.Read (Bytes, SourcePath, files, FileType ?? typeof (object));
		Assert.IsNotNull (file, $"{Name} does not read on {entry}: {error}");
		return file;
	}

	/// <summary>
	/// A path read of the file, given <paramref name="edit"/>, saved to another path: what the contracts compare a save
	/// with. The bytes are null when the save failed.
	/// </summary>
	public (FileWriteResult Result, byte[]? Bytes) SaveElsewhere (Action<IMediaFile> edit, List<string>? outputProblems = null)
	{
		var (file, files) = Open (ReadEntry.PathRead);
		using (file) {
			edit (file);
			var result = SaveEntry.PathOther.Save (file, SourcePath, files, outputProblems: outputProblems)!.Value;
			return (result, result.IsSuccess ? files.ReadAllBytes (SaveEntry.PathOther.Destination (SourcePath)) : null);
		}
	}

	/// <summary>A fresh path read of <paramref name="bytes"/>, given <paramref name="edits"/> in order, saved to another path.</summary>
	public static (FileWriteResult Result, byte[]? Bytes) Fresh (byte[] bytes, string extension, IEnumerable<Edit> edits, List<string>? outputProblems = null) =>
		new ContractFixture ("fresh", extension, () => bytes).SaveElsewhere (file => {
			foreach (var edit in edits)
				edit.Apply (file);
		}, outputProblems);

	/// <summary>
	/// Asks <paramref name="question"/> of a read of the file from its bytes, for building rows: false when the file
	/// does not read. The read is disposed after.
	/// </summary>
	public bool Peek (Func<IMediaFile, bool> question)
	{
		if (MediaFile.ReadFromData (Bytes, SourcePath) is not { IsSuccess: true, File: IMediaFile file })
			return false;
		using (file)
			return question (file);
	}

	/// <inheritdoc/>
	public override string ToString () => Name;
}
