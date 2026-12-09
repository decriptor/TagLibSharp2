// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Matroska;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A read error on the source during a path save returns a failure result and throws nothing (#270). For every
/// format, every save that reads the source (to the source path, in place, sync and async, and to another path) and
/// every way to read the file first (<c>MediaFile.Read</c> by path, and the format's own path read), a first run counts
/// the file operations and a run per operation fails it with an <see cref="IOException"/> and then with an
/// <see cref="UnauthorizedAccessException"/>. A save that fails leaves every file as it was; a save that succeeds
/// despite the fault wrote what the unfaulted save wrote.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class SourceReadFaultSaveTests
{
	static readonly string[] Saves = ["path", "path-async", "path-other", "inplace", "inplace-async"];
	static readonly string[] Reads = ["path", "format-path", "format-async-path"];

	static readonly Dictionary<string, Func<byte[]>> Extra = new () {
		[".wav"] = () => TestBuilders.Wav.CreateMinimal (soundBytes: 1024),
		[".aif"] = Aiff,
		[".m4a"] = () => TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac),
		[".png"] = () => ImageTestBuilder.Png (ImageTestBuilder.Text ("Comment", "Old"), ImageTestBuilder.PngChunk ("prVt", SpanSaveKit.Sound (256))),
		[".jpg"] = () => Nesting.Concat (
			[0xFF, 0xD8],
			ImageTestBuilder.JpegSegment (0xFE, "Old"u8.ToArray ()),
			ImageTestBuilder.JpegSegment (0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]),
			ImageTestBuilder.JpegSegment (0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
			SpanSaveKit.Sound (512).Select (b => b == 0xFF ? (byte)0x11 : b).ToArray (),
			[0xFF, 0xD9]),
		[".mkv"] = () => MatroskaFileTests.Matroska (MatroskaFileTests.Master (0x18538067,
			MatroskaFileTests.Master (0x1549A966, MatroskaFileTests.Element (0x4489, TestBuilders.Matroska.FloatData4 (1000f))),
			MatroskaFileTests.Master (0x1F43B675, MatroskaFileTests.Element (0xA3, SpanSaveKit.Sound (256))))),
	};

	static byte[] Aiff ()
	{
		var aiff = TestBuilders.Aiff.CreateMinimal (soundBytes: 1024);
		BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (aiff.AsSpan ().IndexOf ("COMM"u8) + 10), 256);
		return aiff;
	}

	public static IEnumerable<object[]> Rows () =>
		SpanSaveKit.Fixtures.Keys.Concat (Extra.Keys).SelectMany (fixture =>
			Saves.Select (save => new object[] { fixture, save }));

	static byte[] Build (string fixture) => Extra.TryGetValue (fixture, out var build) ? build () : SpanSaveKit.Fixtures[fixture].Build ();

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void ASourceReadFault_FailsTheSaveAndThrowsNothing (string fixture, string save)
	{
		var extension = Path.GetExtension (fixture);
		var bytes = Build (fixture);
		var problems = new List<string> ();
		foreach (var read in Reads) {
			if (!CanRead (fixture, read))
				continue;
			var (operations, reference) = Run (fixture, extension, bytes, read, save, null, null);
			foreach (var error in new Exception[] { new IOException ("injected fault"), new UnauthorizedAccessException ("injected denial") }) {
				for (var fault = 0; fault < operations; fault++) {
					var (_, run) = Run (fixture, extension, bytes, read, save, fault, error);
					if (run.Thrown is not null)
						problems.Add ($"{read}, {error.GetType ().Name} at {fault}: threw {run.Thrown.GetType ().Name}: {run.Thrown.Message}");
					else if (run.Failed && run.FilesChanged)
						problems.Add ($"{read}, {error.GetType ().Name} at {fault}: failed ({run.Error}) and changed the files");
					else if (!run.Failed && reference.Written is not null && !run.Written!.AsSpan ().SequenceEqual (reference.Written))
						problems.Add ($"{read}, {error.GetType ().Name} at {fault}: saved despite the fault, writing other bytes");
				}
			}
		}

		Assert.AreEqual (0, problems.Count, $"{fixture} on {save}:\n" + string.Join ("\n", problems.Take (12)));
	}

	static bool CanRead (string fixture, string read) =>
		read == "path" || SpanSaveKit.Fixtures.ContainsKey (fixture);

	sealed record Outcome (int Operations, Exception? Thrown, bool Failed, string? Error, bool FilesChanged, byte[]? Written);

	static (int Operations, Outcome Run) Run (string fixture, string extension, byte[] bytes, string read, string save, int? fault, Exception? error)
	{
		var source = "/in" + extension;
		var other = "/out" + extension;
		var plain = new MockFileSystem ();
		using var file = SpanSaveKit.Fixtures.ContainsKey (fixture) || read == "path"
			? Open (fixture, read, bytes, plain)
			: throw new InvalidOperationException (fixture);
		if (file.Tag is not null)
			file.Tag.Title = "Edited";

		var files = new SourceFaultFileSystem (error ?? new IOException ("unused"));
		files.AddFile (source, [.. bytes]);
		var destination = save.StartsWith ("path-other", StringComparison.Ordinal) ? other : source;
		var before = Snapshot (files);
		files.Arm (fault);

		FileWriteResult? result = null;
		Exception? thrown = null;
		try {
			dynamic typed = file;
			result = save switch {
				"path" => typed.SaveToFile (source, (IFileSystem)files),
				"path-other" => typed.SaveToFile (other, (IFileSystem)files),
				"path-async" => typed.SaveToFileAsync (source, (IFileSystem)files, CancellationToken.None).GetAwaiter ().GetResult (),
				"inplace" => typed.SaveToFile ((IFileSystem)files),
				_ => typed.SaveToFileAsync ((IFileSystem)files, CancellationToken.None).GetAwaiter ().GetResult (),
			};
		} catch (Exception ex) when (ex is not UnitTestAssertException) {
			thrown = ex;
		}

		var operations = files.Operations;
		files.Arm (null);
		var failed = result is { IsSuccess: false };
		return (operations, new Outcome (
			operations,
			thrown,
			failed,
			result?.Error,
			failed && !Snapshot (files).SequenceEqual (before),
			result is { IsSuccess: true } ? files.Files.GetValueOrDefault (destination, []) : null));
	}

	static IMediaFile Open (string fixture, string read, byte[] bytes, MockFileSystem files)
	{
		if (SpanSaveKit.Fixtures.ContainsKey (fixture))
			return SpanSaveKit.Open (fixture, read, bytes, files);

		var name = "/in" + Path.GetExtension (fixture);
		files.AddFile (name, bytes);
		var result = MediaFile.Read (name, files);
		Assert.IsTrue (result.IsSuccess, fixture + ": " + result.Error);
		return (IMediaFile)result.File!;
	}

	static string[] Snapshot (SourceFaultFileSystem files) =>
		[.. files.Files.OrderBy (entry => entry.Key, StringComparer.Ordinal)
			.Select (entry => entry.Key + "=" + Convert.ToHexString (entry.Value))];

	/// <summary>A <see cref="MockFileSystem"/> that fails the operation at <see cref="FailAt"/> with the exception it was given.</summary>
	sealed class SourceFaultFileSystem : IFileSystem
	{
		readonly MockFileSystem _inner = new ();

		/// <summary>The index of the operation to fail, or null to fail none.</summary>
		public int? FailAt { get; set; }

		readonly Exception _error;

		public SourceFaultFileSystem (Exception error) => _error = error;

		/// <summary>How many operations ran since the count was last reset.</summary>
		public int Operations { get; private set; }

		/// <summary>Whether the fault was raised.</summary>
		public bool Faulted { get; private set; }

		/// <summary>Starts a new count and clears <see cref="Faulted"/>; <paramref name="failAt"/> picks the operation to fail.</summary>
		public void Arm (int? failAt)
		{
			FailAt = failAt;
			Operations = 0;
			Faulted = false;
		}

		public void AddFile (string path, byte[] data) => _inner.AddFile (path, data);

		/// <summary>Every file and its bytes.</summary>
		public IReadOnlyDictionary<string, byte[]> Files => _inner.GetAllFiles ();

		public bool FileExists (string path) => _inner.FileExists (path);
		public Stream OpenRead (string path) => new Counted (Step (() => _inner.OpenRead (path)), this);
		public Stream OpenReadWrite (string path) => new Counted (Step (() => _inner.OpenReadWrite (path)), this);
		public Stream Create (string path) => new Counted (Step (() => _inner.Create (path)), this);
		public byte[] ReadAllBytes (string path) => Step (() => _inner.ReadAllBytes (path));
		public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default) => Step (() => _inner.ReadAllBytesAsync (path, cancellationToken));

		public void WriteAllBytes (string path, ReadOnlySpan<byte> data)
		{
			Step ();
			_inner.WriteAllBytes (path, data);
		}

		public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
			Step (() => _inner.WriteAllBytesAsync (path, data, cancellationToken));

		public void Delete (string path) => Step (() => { _inner.Delete (path); return 0; });
		public void Move (string sourcePath, string destinationPath) => Step (() => { _inner.Move (sourcePath, destinationPath); return 0; });
		public string? GetDirectoryName (string path) => _inner.GetDirectoryName (path);
		public string GetFileName (string path) => _inner.GetFileName (path);
		public string CombinePath (string path1, string path2) => _inner.CombinePath (path1, path2);

		void Step ()
		{
			if (Operations++ == FailAt) {
				Faulted = true;
				throw _error;
			}
		}

		T Step<T> (Func<T> operation)
		{
			Step ();
			return operation ();
		}

		sealed class Counted (Stream inner, SourceFaultFileSystem owner) : Stream
		{
			public override bool CanRead => inner.CanRead;
			public override bool CanSeek => inner.CanSeek;
			public override bool CanWrite => inner.CanWrite;
			public override long Length => inner.Length;
			public override long Position { get => inner.Position; set => inner.Position = value; }
			public override void Flush () => owner.Step (() => { inner.Flush (); return 0; });
			public override int Read (byte[] buffer, int offset, int count) => owner.Step (() => inner.Read (buffer, offset, count));
			public override long Seek (long offset, SeekOrigin origin) => inner.Seek (offset, origin);
			public override void SetLength (long value) => inner.SetLength (value);
			public override void Write (byte[] buffer, int offset, int count) => owner.Step (() => { inner.Write (buffer, offset, count); return 0; });

			protected override void Dispose (bool disposing)
			{
				if (disposing)
					inner.Dispose ();
				base.Dispose (disposing);
			}
		}
	}
}
