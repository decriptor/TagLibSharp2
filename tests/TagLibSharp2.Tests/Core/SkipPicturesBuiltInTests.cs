// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// Skip reads of files built in the test, so CI covers every format without the sample corpus.
/// </summary>
[TestClass]
public sealed class SkipPicturesBuiltInTests
{
	public static IEnumerable<object[]> Rows ()
	{
		foreach (var fixture in SkipPicturesFixtures.All.Keys) {
			foreach (var entry in SkipPicturesFixtures.Entries)
				yield return new object[] { fixture, entry };
		}
	}

	/// <summary>
	/// Every save overload of a skip read refuses with <see cref="PictureSkip.SaveRefused"/> and writes nothing. That
	/// the read itself is the full read without pictures is <see cref="SkipPicturesPropertyTests"/>.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void SkipRead_RefusesEverySave (string fixture, string entry)
	{
		var (ext, bytes) = SkipPicturesFixtures.All[fixture];
		var skip = SkipPicturesFixtures.Read (bytes, fixture + ext, entry, skip: true);
		Assert.IsTrue (skip.IsSuccess, fixture + " " + entry + " " + skip.Error);
		Assert.AreEqual (0, skip.Tag?.Pictures.Length ?? 0, fixture + " " + entry);
		Assert.IsFalse (((IMediaFile)skip.File!).PicturesLoaded, fixture);
		AssertSavesRefuse (skip.File!, bytes, ext);
	}

	static readonly string[] NonSeekableFixtures = ["wav", "dsf", "dff", "wavpack", "musepack", "ape", "aa", "vorbis", "opus", "ogg-flac", "flac"];

	public static IEnumerable<object[]> NonSeekableRows () => NonSeekableFixtures.Select (fixture => new object[] { fixture });

	/// <summary>
	/// The readers' own branch for a stream that cannot seek reads it whole, then drops the pictures: MediaFile
	/// buffers such a stream first, so only a direct call reaches it.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (NonSeekableRows))]
	public void NonSeekableBranch_DropsThePictures (string fixture)
	{
		var (_, bytes) = SkipPicturesFixtures.All[fixture];
		var options = new MediaReadOptions { SkipPictures = true };
		var stream = new Kit.NonSeekableStream (bytes);
		IMediaFile? file = fixture switch {
			"wav" => TagLibSharp2.Riff.WavFile.Read (stream, null, null, options).File,
			"dsf" => TagLibSharp2.Dsf.DsfFile.Read (stream, null, null, options).File,
			"dff" => TagLibSharp2.Dff.DffFile.Read (stream, null, null, options).File,
			"wavpack" => TagLibSharp2.WavPack.WavPackFile.Read (stream, null, null, options).File,
			"musepack" => TagLibSharp2.Musepack.MusepackFile.Read (stream, null, null, options).File,
			"ape" => MonkeysAudioFile.Read (stream, null, null, options).File,
			"aa" => TagLibSharp2.Audible.AudibleFile.Read (stream, null, null, options).File,
			"vorbis" => TagLibSharp2.Ogg.OggVorbisFile.Read (stream, null, null, false, options).File,
			"opus" => TagLibSharp2.Ogg.OggOpusFile.Read (stream, null, null, false, options).File,
			"ogg-flac" => TagLibSharp2.Ogg.OggFlacFile.Read (stream, null, null, options).File,
			_ => FlacFile.Read (stream, options).File
		};

		Assert.IsNotNull (file, fixture);
		Assert.AreEqual (0, file.Tag?.Pictures.Length ?? 0, fixture);
		Assert.IsFalse (file.PicturesLoaded, fixture);
		// Only the pictures are dropped. A read that lost the whole tag would have none either, so the title the
		// fixture was built with is still read: "Hostile", and the Audible builder's own default title.
		Assert.AreEqual (fixture == "aa" ? "A Test Book (Unabridged)" : "Hostile", file.Tag?.Title, fixture);
	}

	static void AssertSavesRefuse (object file, byte[] original, string ext)
	{
		var outcomes = SaveOutcomes (file, original, ext);
		Assert.IsNotEmpty (outcomes, file.GetType ().Name);
		foreach (var (method, outcome) in outcomes)
			Assert.AreEqual ("failed: " + PictureSkip.SaveRefused + ", wrote nothing", outcome, method);
	}

	/// <summary>
	/// A save of a disposed file throws <see cref="ObjectDisposedException"/> wherever a disposed full read throws
	/// it: the disposed check comes before the skip read's refusal.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (FixtureRows))]
	public void DisposedSkipRead_SavesThrowAsADisposedFullRead (string fixture)
	{
		var (ext, bytes) = SkipPicturesFixtures.All[fixture];
		var full = SkipPicturesFixtures.Read (bytes, fixture + ext, "data", skip: false);
		var skip = SkipPicturesFixtures.Read (bytes, fixture + ext, "data", skip: true);
		Assert.IsTrue (full.IsSuccess && skip.IsSuccess, fixture);
		if (full.File is not IDisposable fullFile || skip.File is not IDisposable skipFile) {
			Assert.Inconclusive (fixture + " is not disposable");
			return;
		}

		fullFile.Dispose ();
		skipFile.Dispose ();
		var fullOutcomes = SaveOutcomes (full.File, bytes, ext);
		var skipOutcomes = SaveOutcomes (skip.File, bytes, ext);

		foreach (var (method, outcome) in fullOutcomes) {
			if (outcome == "threw ObjectDisposedException")
				Assert.AreEqual (outcome, skipOutcomes[method], method);
		}
	}

	public static IEnumerable<object[]> FixtureRows () => SkipPicturesFixtures.All.Keys.Select (fixture => new object[] { fixture });

	// What each public save overload does with a fresh target: "failed: <error>, wrote nothing", "saved", or
	// "threw <type>", keyed by the overload's parameter list.
	static Dictionary<string, string> SaveOutcomes (object file, byte[] original, string ext)
	{
		var methods = file.GetType ().GetMethods (BindingFlags.Public | BindingFlags.Instance)
			.Where (method => method.Name is "SaveToFile" or "SaveToFileAsync")
			.ToList ();
		var outcomes = new Dictionary<string, string> ();
		var dir = Path.Combine (Path.GetTempPath (), "tls-skip-" + Guid.NewGuid ().ToString ("N"));
		Directory.CreateDirectory (dir);
		try {
			var source = Path.Combine (dir, "in" + ext);
			File.WriteAllBytes (source, original);
			foreach (var method in methods) {
				var parameters = method.GetParameters ();
				var name = method.Name + " (" + string.Join (", ", parameters.Select (parameter => parameter.ParameterType.Name)) + ")";
				var target = Path.Combine (dir, "out" + ext);
				if (File.Exists (target))
					File.Delete (target);
				try {
					FileWriteResult result;
					if (parameters.Any (parameter => parameter.ParameterType == typeof (ReadOnlySpan<byte>))) {
						result = method.CreateDelegate<SaveSpan> (file) (target, original, null);
					} else {
						var values = parameters.Select (parameter => Value (parameter.ParameterType, target, original)).ToArray ();
						var returned = method.Invoke (file, values);
						result = returned is Task<FileWriteResult> task ? task.GetAwaiter ().GetResult () : (FileWriteResult)returned!;
					}

					outcomes[name] = result.IsSuccess ? "saved" : "failed: " + result.Error + (File.Exists (target) ? ", wrote a file" : ", wrote nothing");
				} catch (TargetInvocationException ex) when (ex.InnerException is not null) {
					outcomes[name] = "threw " + ex.InnerException.GetType ().Name;
				} catch (ObjectDisposedException ex) {
					outcomes[name] = "threw " + ex.GetType ().Name;
				}
			}

			CollectionAssert.AreEqual (original, File.ReadAllBytes (source));
		} finally {
			Directory.Delete (dir, true);
		}

		return outcomes;
	}

	static object? Value (Type type, string path, byte[] original)
	{
		if (type == typeof (string))
			return path;
		if (type == typeof (ReadOnlyMemory<byte>))
			return new ReadOnlyMemory<byte> (original);
		if (type == typeof (CancellationToken))
			return CancellationToken.None;
		return null;
	}

	delegate FileWriteResult SaveSpan (string path, ReadOnlySpan<byte> originalData, IFileSystem? fileSystem);
}
