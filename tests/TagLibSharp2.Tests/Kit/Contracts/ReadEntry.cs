// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Reflection;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// One way to read a file: <see cref="MediaFile"/>'s path, stream, non-seekable stream and data reads, sync and async,
/// with and without <see cref="MediaReadOptions.SkipPictures"/>, and the format's own <c>ReadFromFile</c> and
/// <c>ReadFromFileAsync</c>, found on its type by signature.
/// </summary>
public sealed class ReadEntry
{
	static readonly MediaReadOptions Skip = new () { SkipPictures = true };
	static readonly ConcurrentDictionary<(Type, string), MethodInfo?> FormatReads = new ();

	readonly Func<byte[], string, IFileSystem, Type, (IMediaFile? File, string? Error)> _read;

	ReadEntry (string name, bool hasSource, bool skipsPictures, Func<byte[], string, IFileSystem, Type, (IMediaFile?, string?)> read)
	{
		Name = name;
		HasSource = hasSource;
		SkipsPictures = skipsPictures;
		_read = read;
	}

	/// <summary>The entry's name, as rows and known failures give it.</summary>
	public string Name { get; }

	/// <summary>Whether the object knows the file it was read from, so it can save over it.</summary>
	public bool HasSource { get; }

	/// <summary>Whether the read leaves the pictures out, after which every save fails.</summary>
	public bool SkipsPictures { get; }

	public static ReadEntry PathRead { get; } = new ("path", true, false, (_, path, files, _) => Of (MediaFile.Read (path, files)));
	public static ReadEntry AsyncPath { get; } = new ("async-path", true, false, (_, path, files, _) => Of (MediaFile.ReadAsync (path, files).GetAwaiter ().GetResult ()));
	public static ReadEntry Stream { get; } = new ("stream", false, false, (bytes, path, _, _) => Of (MediaFile.Read (new MemoryStream (bytes, writable: false), path)));
	public static ReadEntry AsyncStream { get; } = new ("async-stream", false, false, (bytes, path, _, _) => Of (MediaFile.ReadAsync (new MemoryStream (bytes, writable: false), path).GetAwaiter ().GetResult ()));
	public static ReadEntry NoSeek { get; } = new ("noseek", false, false, (bytes, path, _, _) => Of (MediaFile.Read (new NonSeekableStream (bytes), path)));
	public static ReadEntry Data { get; } = new ("data", false, false, (bytes, path, _, _) => Of (MediaFile.ReadFromData (bytes, path)));
	public static ReadEntry FormatPath { get; } = new ("format-path", true, false, (_, path, files, type) => OwnRead (type, "ReadFromFile", path, files));
	public static ReadEntry FormatAsyncPath { get; } = new ("format-async-path", true, false, (_, path, files, type) => OwnRead (type, "ReadFromFileAsync", path, files));
	public static ReadEntry SkipPath { get; } = new ("skip-path", true, true, (_, path, files, _) => Of (MediaFile.Read (path, Skip, files)));
	public static ReadEntry SkipStream { get; } = new ("skip-stream", false, true, (bytes, path, _, _) => Of (MediaFile.Read (new MemoryStream (bytes, writable: false), Skip, path)));
	public static ReadEntry SkipData { get; } = new ("skip-data", false, true, (bytes, path, _, _) => Of (MediaFile.ReadFromData (bytes, Skip, path)));
	public static ReadEntry SkipAsyncPath { get; } = new ("skip-async-path", true, true, (_, path, files, _) => Of (MediaFile.ReadAsync (path, Skip, files).GetAwaiter ().GetResult ()));

	/// <summary>Every read entry, in a fixed order.</summary>
	public static IReadOnlyList<ReadEntry> All { get; } = [
		PathRead, AsyncPath, Stream, AsyncStream, NoSeek, Data, FormatPath, FormatAsyncPath,
		SkipPath, SkipStream, SkipData, SkipAsyncPath];

	/// <summary>The entry named <paramref name="name"/>.</summary>
	public static ReadEntry Named (string name) => All.Single (entry => entry.Name == name);

	/// <summary>
	/// Reads the file at <paramref name="path"/> in <paramref name="files"/>, whose bytes are <paramref name="bytes"/>.
	/// <paramref name="fileType"/> is the format's type, for the format's own reads. The file is null when the read
	/// failed, or when the format has no own read of this kind; the error says which.
	/// </summary>
	public (IMediaFile? File, string? Error) Read (byte[] bytes, string path, IFileSystem files, Type fileType) =>
		_read (bytes, path, files, fileType);

	/// <inheritdoc/>
	public override string ToString () => Name;

	static (IMediaFile?, string?) Of (MediaFileResult result) => result.IsSuccess ? ((IMediaFile)result.File!, null) : (null, result.Error);

	// ReadFromFile (path, fileSystem, ...) and ReadFromFileAsync (path, fileSystem, ..., cancellationToken): any further
	// parameter is optional and takes its default. The result has IsSuccess, Error and File.
	static (IMediaFile?, string?) OwnRead (Type type, string name, string path, IFileSystem files)
	{
		var method = FormatReads.GetOrAdd ((type, name), key => key.Item1.GetMethods (BindingFlags.Public | BindingFlags.Static)
			.FirstOrDefault (m => m.Name == key.Item2 && m.GetParameters () is [{ ParameterType: var p0 }, { ParameterType: var p1 }, ..] parameters
				&& p0 == typeof (string) && p1 == typeof (IFileSystem) && parameters.Skip (2).All (p => p.IsOptional)));
		if (method is null)
			return (null, $"{type.Name} has no {name} (string, IFileSystem)");
		var arguments = method.GetParameters ().Select ((p, i) => i switch { 0 => path, 1 => files, _ => p.DefaultValue is DBNull ? null : p.DefaultValue }).ToArray ();
		var result = Invoke (method, null, arguments);
		if (result is Task task) {
			task.GetAwaiter ().GetResult ();
			result = task.GetType ().GetProperty ("Result")!.GetValue (task);
		}
		var resultType = result!.GetType ();
		var ok = (bool)resultType.GetProperty ("IsSuccess")!.GetValue (result)!;
		return ok ? ((IMediaFile)resultType.GetProperty ("File")!.GetValue (result)!, null) : (null, (string?)resultType.GetProperty ("Error")!.GetValue (result));
	}

	internal static object? Invoke (MethodInfo method, object? target, object?[] arguments)
	{
		try {
			return method.Invoke (target, arguments);
		} catch (TargetInvocationException ex) when (ex.InnerException is not null) {
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture (ex.InnerException).Throw ();
			throw;
		}
	}
}
