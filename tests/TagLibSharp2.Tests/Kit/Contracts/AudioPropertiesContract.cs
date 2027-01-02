// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// A tag edit does not change what a file says about its audio: its duration, bitrate, sample rate, bits per sample,
/// channel count and codec read the same before and after the edit is saved. Each built fixture with a tag takes a long
/// title, two pictures and a Clear, saved on a save entry that rotates with the edit; both sides are path reads.
/// </summary>
[TestClass]
[TestCategory ("Contract")]
public sealed class AudioPropertiesContract
{
	/// <summary>The edits: one that grows the tag, one that adds picture bytes, one that empties it.</summary>
	public static readonly string[] Edits = ["title-long", "pictures-two", "clear"];

	public static IEnumerable<object[]> Rows ()
	{
		var place = 0;
		foreach (var fixture in FormatRegistry.Built.Where (fixture => fixture.FileType is not null && fixture.Peek (file => file.Tag is not null))) {
			var saves = SaveEntry.All.Where (save => save.IsOn (fixture.FileType!)).ToList ();
			foreach (var edit in Edits)
				yield return [fixture.Name, edit, saves[place++ % saves.Count].Name];
		}
	}

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	public void TagEdit_LeavesTheAudioPropertiesAsTheyWere (string fixtureName, string editName, string saveName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		using (file) {
			var before = Describe (file.AudioProperties);
			Edit.Named (fixture.FileType!, editName).Apply (file);

			var problems = new List<string> ();
			var result = save.Save (file, fixture.SourcePath, files, outputProblems: problems);
			if (result is not { IsSuccess: true })
				problems.Add ("the save failed: " + result?.Error);
			else if (MediaFile.Read (save.Destination (fixture.SourcePath), files) is { IsSuccess: true, File: IMediaFile reread }) {
				using (reread) {
					var after = Describe (reread.AudioProperties);
					problems.AddRange (before.Keys.Where (key => before[key] != after[key]).Select (key => $"{key}: {before[key]} before the edit, {after[key]} after"));
				}
			} else
				problems.Add ("the saved file does not read back");
			ContractRows.AssertNone (problems, $"{fixtureName}, {editName} saved on {saveName}");
		}
	}

	/// <summary>
	/// What a built fixture says about its audio before any edit: the duration, sample rate and channel count that
	/// follow from the sample count and the fields its builder wrote, computed by hand from each format's specification.
	/// So the values <see cref="TagEdit_LeavesTheAudioPropertiesAsTheyWere"/> finds unchanged are the right ones to begin
	/// with. The rows are the fixtures whose builders write sound that agrees with their headers; where ffprobe 9.1
	/// reads the fixture, the row gives the duration it shows.
	/// </summary>
	[TestMethod]
	// RIFF WAVE PCM: 4096 data bytes in blocks of 4 (two channels of 16 bits) are 1024 frames. ffprobe: 0.023220 s.
	[DataRow ("wav", 1024L, 44100, 2)]
	[DataRow ("wav.info", 1024L, 44100, 2)]
	[DataRow ("wav.id3v23", 1024L, 44100, 2)]
	// A compressed WAVE's fact chunk holds the length in samples: 60417, and 20 MPEG frames of 1152.
	// ffprobe: 1.370000 s and 0.522449 s.
	[DataRow ("wav.fact", 60417L, 44100, 1)]
	[DataRow ("wav.fact.nobyterate", 23040L, 44100, 2)]
	// AIFF-C ima4: COMM's numSampleFrames counts 64 packets, and a packet of 34 bytes a channel holds 64 frames (a
	// two-byte header and 32 bytes of 4-bit samples). ffprobe: 0.092880 s.
	[DataRow ("aifc.ima4", 4096L, 44100, 2)]
	// ADTS (ISO/IEC 13818-7 §6.2): 8 frames of one raw data block, 1024 samples each; sampling frequency index 4 is
	// 44100 Hz; channel configuration 2.
	[DataRow ("aac", 8192L, 44100, 2)]
	[DataRow ("aac.bare", 8192L, 44100, 2)]
	[DataRow ("aac.ape", 8192L, 44100, 2)]
	// Vorbis I §A.2: the last page's granule position, 4096, is the number of samples the stream holds.
	[DataRow ("ogg", 4096L, 44100, 2)]
	[DataRow ("ogg.empty", 4096L, 44100, 2)]
	// RFC 7845 §4.4: a stream plays its last granule position less the pre-skip, 312, at 48 kHz. opus ends at 480480;
	// the page appended to opus.empty and to each link of opus.chained is 4096 on from 480000.
	[DataRow ("opus", 480168L, 48000, 2)]
	[DataRow ("opus.empty", 483784L, 48000, 2)]
	[DataRow ("opus.chained", 967568L, 48000, 2)]
	// DSDIFF 1.5, the DSD sound data chunk: 4096 bytes for two channels of one bit a sample are 16384 samples a
	// channel, at the FS chunk's 2822400 Hz. ffprobe on dff.bare: 0.005805 s.
	[DataRow ("dff", 16384L, 2822400, 2)]
	[DataRow ("dff.bare", 16384L, 2822400, 2)]
	// ISO/IEC 14496-12 §8.6.1.2: stts gives 4 samples of 1024 ticks, and mdhd's timescale is 44100. ffprobe: 0.092880 s.
	[DataRow ("m4a.faststart", 4096L, 44100, 2)]
	public void BuiltFixture_ReportsTheAudioItsBuilderWrote (string fixtureName, long samples, int sampleRate, int channels)
	{
		var (file, _) = FormatRegistry.Named (fixtureName).Open (ReadEntry.PathRead);
		using (file) {
			var properties = file.AudioProperties;
			Assert.IsNotNull (properties, $"{fixtureName} reports no audio properties");

			Assert.AreEqual (sampleRate, properties.SampleRate, "the sample rate");
			Assert.AreEqual (channels, properties.Channels, "the channel count");
			// A TimeSpan counts ticks of 100 ns: the duration is the exact quotient to within one.
			var exact = (decimal)samples * TimeSpan.TicksPerSecond / sampleRate;
			Assert.IsLessThan (1m, Math.Abs (properties.Duration.Ticks - exact), $"{samples} samples at {sampleRate} Hz; the duration is {properties.Duration.Ticks} ticks");
		}
	}

	static Dictionary<string, string> Describe (IMediaProperties? properties) => new (StringComparer.Ordinal) {
		["Duration"] = properties?.Duration.ToString () ?? "none",
		["Bitrate"] = properties?.Bitrate.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none",
		["SampleRate"] = properties?.SampleRate.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none",
		["BitsPerSample"] = properties?.BitsPerSample.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none",
		["Channels"] = properties?.Channels.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none",
		["Codec"] = properties?.Codec ?? "none",
	};
}
