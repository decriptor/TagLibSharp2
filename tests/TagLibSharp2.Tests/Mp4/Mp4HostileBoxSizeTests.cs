// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Hostile box sizes in every box of a built MP4 (moov/trak/mdia/minf/stbl and udta/meta/ilst): no read or save
/// may throw, whatever a header declares.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
[TestCategory ("Security")]
public class Mp4HostileBoxSizeTests
{
	sealed class Builder
	{
		readonly List<byte> _bytes = [];

		public List<int> Headers { get; } = [];

		public byte[] ToArray () => _bytes.ToArray ();

		public void Box (string type, Action<Builder>? children = null, byte[]? payload = null)
		{
			var start = _bytes.Count;
			Headers.Add (start);
			_bytes.AddRange (new byte[4]);
			_bytes.AddRange (Encoding.Latin1.GetBytes (type));
			if (payload is not null)
				_bytes.AddRange (payload);
			children?.Invoke (this);
			BinaryPrimitives.WriteUInt32BigEndian (System.Runtime.InteropServices.CollectionsMarshal.AsSpan (_bytes).Slice (start), (uint)(_bytes.Count - start));
		}
	}

	static byte[] U32 (params uint[] values)
	{
		var bytes = new byte[values.Length * 4];
		for (var i = 0; i < values.Length; i++)
			BinaryPrimitives.WriteUInt32BigEndian (bytes.AsSpan (i * 4), values[i]);
		return bytes;
	}

	static (byte[] File, List<int> Headers) BuildFile ()
	{
		var b = new Builder ();
		b.Box ("ftyp", payload: [.. "M4A "u8, 0, 0, 0, 0, .. "M4A mp42isom"u8]);
		b.Box ("moov", moov => {
			moov.Box ("mvhd", payload: [.. U32 (0, 0, 0, 1000, 60000), .. new byte[80]]);
			moov.Box ("trak", trak => {
				trak.Box ("tkhd", payload: new byte[84]);
				trak.Box ("mdia", mdia => {
					mdia.Box ("mdhd", payload: [.. U32 (0, 0, 0, 44100, 2646000), 0x55, 0xC4, 0, 0]);
					mdia.Box ("hdlr", payload: [.. U32 (0, 0), .. "soun"u8, .. new byte[13]]);
					mdia.Box ("minf", minf => {
						minf.Box ("smhd", payload: new byte[8]);
						minf.Box ("stbl", stbl => {
							stbl.Box ("stsd", stsd => stsd.Box ("alac", alac => alac.Box ("alac", payload:
								[.. U32 (0, 4096), 0, 16, 40, 10, 14, 2, 0, 255, .. U32 (0, 0x177000, 44100)]),
								payload: [.. new byte[6], 0, 1, .. new byte[8], 0, 2, 0, 16, 0, 0, 0, 0, 0xAC, 0x44, 0, 0]),
								payload: U32 (0, 1));
							stbl.Box ("stsz", payload: U32 (0, 1000, 3, 100, 200, 300));
						});
					});
				});
			});
			moov.Box ("udta", udta => {
				udta.Box ("meta", meta => {
					meta.Box ("hdlr", payload: [.. U32 (0, 0), .. "mdir"u8, .. new byte[13]]);
					meta.Box ("ilst", ilst => {
						ilst.Box ("\u00a9nam", nam => {
							nam.Box ("data", payload: [.. U32 (1, 0), .. "Title"u8]);
						});
					});
				}, payload: U32 (0));
			});
		});
		b.Box ("mdat", payload: new byte[600]);
		return (b.ToArray (), b.Headers);
	}

	// Every declared size a header can hold, as (size field, 64-bit size when the field is 1).
	static IEnumerable<(uint Size, ulong Large)> HostileSizes (int boxLength, int parentLength) => [
		(0, 0), (1, 0), (2, 0), (3, 0), (4, 0), (5, 0), (6, 0), (7, 0),
		(0x7FFFFFFF, 0), (0x80000000, 0), (0xFFFFFFFF, 0),
		((uint)boxLength + 1, 0), ((uint)parentLength + 1, 0),
		(1, 0), (1, 1), (1, 15), (1, 16), (1, (ulong)boxLength), (1, (ulong)parentLength + 1),
		(1, 1UL << 32), (1, 1UL << 40), (1, 1UL << 63), (1, ulong.MaxValue)
	];

	static void ReadAndSave (byte[] data)
	{
		_ = Mp4AudioPropertiesParser.Parse (data);
		_ = Mp4File.Read (data);
		_ = MediaFile.ReadFromData (data, "x.m4a");
		using var stream = new MemoryStream (data);
		var result = MediaFile.Read (stream, "x.m4a");
		if (Mp4File.Read (data) is { IsSuccess: true, File: { } file })
			_ = file.Render (data);
		(result.File as IDisposable)?.Dispose ();
	}

	[TestMethod]
	public void BuiltFile_ReadsItsTagAndTrack ()
	{
		var (file, headers) = BuildFile ();

		var result = Mp4File.Read (file);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Title", result.File!.Tag!.Title);
		Assert.AreEqual ("ALAC", result.File.Properties.Codec);
		Assert.AreEqual (44100, result.File.Properties.SampleRate);
		Assert.IsGreaterThan (15, headers.Count);
	}

	// A guard that stops a box walk from advancing makes it loop for ever: the timeout fails that run.
	[TestMethod]
	[Timeout (60_000)]
	public void Hostile_EveryBoxSize_NeverThrows ()
	{
		var (file, headers) = BuildFile ();
		var failures = new List<string> ();
		var cases = 0;

		foreach (var at in headers) {
			foreach (var (size, large) in HostileSizes (file.Length - at, file.Length)) {
				var data = (byte[])file.Clone ();
				BinaryPrimitives.WriteUInt32BigEndian (data.AsSpan (at), size);
				if (size == 1)
					BinaryPrimitives.WriteUInt64BigEndian (data.AsSpan (at + 8), large);
				cases++;
				try {
					ReadAndSave (data);
				} catch (Exception ex) {
					failures.Add ($"box at {at} ({Encoding.Latin1.GetString (file, at + 4, 4)}) size {size:X} large {large:X}: {ex.GetType ().Name} {ex.Message}");
				}
			}
		}

		Assert.AreEqual (0, failures.Count, $"{failures.Count} of {cases} threw:\n{string.Join ("\n", failures.Take (12))}");
	}
}
