// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Reflection;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// One way a file object saves: over its source, to its source's path, to another path, or from the source's bytes,
/// each sync or async. The method is found on the file's type by its signature, once per type, so a format that gains
/// an overload joins every contract that walks <see cref="All"/> with no edit here.
/// </summary>
public sealed class SaveEntry
{
	/// <summary>The path a save to another path writes, beside the source <see cref="ContractFixture.SourcePath"/>.</summary>
	public const string OtherPath = "/other";

	readonly Func<Type, Saver?> _bind;
	readonly ConcurrentDictionary<Type, Saver?> _bound = new ();

	SaveEntry (string name, SaveTarget target, Func<Type, Saver?> bind, bool fromSourceBytes = false)
	{
		Name = name;
		Target = target;
		FromSourceBytes = fromSourceBytes;
		_bind = bind;
	}

	/// <summary>The saves a file is the subject of: what each writes, and from what.</summary>
	public delegate FileWriteResult Saver (object file, string path, byte[] source, IFileSystem files);

	/// <summary>The entry's name, as rows and known failures give it.</summary>
	public string Name { get; }

	/// <summary>Where the entry writes.</summary>
	public SaveTarget Target { get; }

	/// <summary>Whether the entry is passed the bytes of the source as it is on disk now.</summary>
	public bool FromSourceBytes { get; }

	/// <summary><c>SaveToFile (fileSystem)</c>: over the file it was read from.</summary>
	public static SaveEntry InPlace { get; } = new ("inplace", SaveTarget.Source, Instance ("SaveToFile", typeof (IFileSystem)));

	/// <summary><c>SaveToFileAsync (fileSystem, cancellationToken)</c>.</summary>
	public static SaveEntry InPlaceAsync { get; } = new ("inplace-async", SaveTarget.Source, Instance ("SaveToFileAsync", typeof (IFileSystem), typeof (CancellationToken)));

	/// <summary><c>SaveToFile (path, fileSystem)</c> to the source's path.</summary>
	public static SaveEntry Path { get; } = new ("path", SaveTarget.SourcePath, Instance ("SaveToFile", typeof (string), typeof (IFileSystem)));

	/// <summary><c>SaveToFileAsync (path, fileSystem, cancellationToken)</c> to the source's path.</summary>
	public static SaveEntry PathAsync { get; } = new ("path-async", SaveTarget.SourcePath, Instance ("SaveToFileAsync", typeof (string), typeof (IFileSystem), typeof (CancellationToken)));

	/// <summary><c>SaveToFile (path, fileSystem)</c> to <see cref="OtherPath"/>, leaving the source as it was.</summary>
	public static SaveEntry PathOther { get; } = new ("path-other", SaveTarget.OtherPath, Instance ("SaveToFile", typeof (string), typeof (IFileSystem)));

	/// <summary><c>SaveToFile (path, span, fileSystem)</c> from the source's bytes, to the source's path.</summary>
	public static SaveEntry Span { get; } = new ("span", SaveTarget.SourcePath, SpanSaver, fromSourceBytes: true);

	/// <summary><c>SaveToFileAsync (path, memory, fileSystem, cancellationToken)</c> from the source's bytes.</summary>
	public static SaveEntry SpanAsync { get; } = new ("span-async", SaveTarget.SourcePath, Instance ("SaveToFileAsync", typeof (string), typeof (ReadOnlyMemory<byte>), typeof (IFileSystem), typeof (CancellationToken)), fromSourceBytes: true);

	/// <summary>Every save entry, in a fixed order.</summary>
	public static IReadOnlyList<SaveEntry> All { get; } = [InPlace, InPlaceAsync, Path, PathAsync, PathOther, Span, SpanAsync];

	/// <summary>The entry named <paramref name="name"/>.</summary>
	public static SaveEntry Named (string name) => All.Single (entry => entry.Name == name);

	/// <summary>Whether <paramref name="fileType"/> has this entry's method.</summary>
	public bool IsOn (Type fileType) => Bind (fileType) is not null;

	/// <summary>The path this entry writes for a file whose source is <paramref name="sourcePath"/>.</summary>
	public string Destination (string sourcePath) => Target == SaveTarget.OtherPath ? OtherPath + System.IO.Path.GetExtension (sourcePath) : sourcePath;

	/// <summary>
	/// Saves <paramref name="file"/> on this entry. <paramref name="sourcePath"/> is the path it was read from, and
	/// <paramref name="files"/> holds it; a span entry passes the bytes there now, read before
	/// <paramref name="beforeSave"/> runs and the save starts. Null when the type has no such method. A successful save's
	/// file is checked (<see cref="SavedOutput.Check"/>): a malformed file or a lost payload throws
	/// <see cref="SavedOutputException"/>.
	/// </summary>
	public FileWriteResult? Save (object file, string sourcePath, IFileSystem files, Action? beforeSave = null, List<string>? outputProblems = null, bool checkOutput = true)
	{
		var saver = Bind (file.GetType ());
		if (saver is null)
			return null;
		var before = SavedOutput.Peek (files, sourcePath);
		var source = FromSourceBytes ? files.ReadAllBytes (sourcePath) : [];
		beforeSave?.Invoke ();
		var result = saver (file, Destination (sourcePath), source, files);
		// Every file a contract save writes is held to its container fields and to the source's payload. A caller that
		// is going on to its own checks takes the problems and continues; everyone else hears them at once.
		if (checkOutput && result.IsSuccess && before is not null && SavedOutput.Peek (files, Destination (sourcePath)) is { } written) {
			try {
				SavedOutput.Check (before, written);
			} catch (SavedOutputException ex) {
				if (outputProblems is null)
					throw;
				outputProblems.AddRange (SavedOutput.Lines (ex.Message));
			}
		}
		return result;
	}

	/// <inheritdoc/>
	public override string ToString () => Name;

	Saver? Bind (Type fileType) => _bound.GetOrAdd (fileType, _bind);

	static Func<Type, Saver?> Instance (string name, params Type[] signature) => type => {
		var method = type.GetMethod (name, BindingFlags.Public | BindingFlags.Instance, signature);
		if (method is null || method.ReturnType != typeof (FileWriteResult) && method.ReturnType != typeof (Task<FileWriteResult>))
			return null;
		return (file, path, source, files) => {
			var arguments = signature.Select (parameter =>
				parameter == typeof (IFileSystem) ? files
				: parameter == typeof (string) ? path
				: parameter == typeof (ReadOnlyMemory<byte>) ? new ReadOnlyMemory<byte> (source)
				: (object)CancellationToken.None).ToArray ();
			var result = ReadEntry.Invoke (method, file, arguments);
			return result is Task<FileWriteResult> task ? task.GetAwaiter ().GetResult () : (FileWriteResult)result!;
		};
	};

	// A ReadOnlySpan<byte> cannot be boxed for MethodInfo.Invoke, so the span save is bound as a typed open delegate.
	static Saver? SpanSaver (Type type)
	{
		var method = type.GetMethod ("SaveToFile", BindingFlags.Public | BindingFlags.Instance, [typeof (string), typeof (ReadOnlySpan<byte>), typeof (IFileSystem)]);
		if (method is null)
			return null;
		return (Saver)typeof (SaveEntry).GetMethod (nameof (TypedSpanSaver), BindingFlags.NonPublic | BindingFlags.Static)!
			.MakeGenericMethod (type).Invoke (null, [method])!;
	}

	static Saver TypedSpanSaver<T> (MethodInfo method)
	{
		var save = method.CreateDelegate<SpanSave<T>> ();
		return (file, path, source, files) => save ((T)file, path, source, files);
	}

	delegate FileWriteResult SpanSave<in T> (T file, string path, ReadOnlySpan<byte> source, IFileSystem? files);
}

/// <summary>Where a <see cref="SaveEntry"/> writes.</summary>
public enum SaveTarget
{
	/// <summary>Over the file the object was read from, which only a read from a path has.</summary>
	Source,

	/// <summary>To the path the object was read from, named by the caller.</summary>
	SourcePath,

	/// <summary>To another path, leaving the source as it was.</summary>
	OtherPath,
}
