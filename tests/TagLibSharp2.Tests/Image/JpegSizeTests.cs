// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Image.ImageAssert;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>JPEG width, height and bit depth from the start-of-frame segment, or the DNL segment after the first scan.</summary>
[TestClass]
[TestCategory ("Unit")]
public class JpegSizeTests
{
	// ITU-T T.81 §B.2.5: the DNL segment "shall immediately follow the first scan".
	static readonly byte[] ZeroHeightSof = [0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x00, 0x00, 0x08, 0x01, 0x01, 0x11, 0x00];
	static readonly byte[] Sos = [0xFF, 0xDA, 0x00, 0x08, 0x01, 0x01, 0x00, 0x00, 0x3F, 0x00];
	static readonly byte[] Dnl = [0xFF, 0xDC, 0x00, 0x04, 0x00, 0x05];

	public static IEnumerable<object[]> DnlLayouts ()
	{
		yield return ["spec layout", Nesting.Concat (ZeroHeightSof, Sos, [0x12, 0x34], Dnl, [0xFF, 0xD9]), 5];
		yield return ["stuffed 0xFF in the scan", Nesting.Concat (ZeroHeightSof, Sos, [0xFF, 0x00, 0xFF, 0x00, 0x7F], Dnl, [0xFF, 0xD9]), 5];
		yield return ["restart markers in the scan", Nesting.Concat (ZeroHeightSof, Sos, [0x01, 0xFF, 0xD0, 0x02, 0xFF, 0xD7, 0x03], Dnl, [0xFF, 0xD9]), 5];
		yield return ["fill bytes before DNL", Nesting.Concat (ZeroHeightSof, Sos, [0x01, 0xFF, 0xFF, 0xFF], Dnl, [0xFF, 0xD9]), 5];
		yield return ["empty scan", Nesting.Concat (ZeroHeightSof, Sos, Dnl), 5];
		yield return ["no EOI", Nesting.Concat (ZeroHeightSof, Sos, [0x01], Dnl), 5];
		yield return ["DNL before the scan", Nesting.Concat (ZeroHeightSof, Dnl, Sos, [0x01], [0xFF, 0xD9]), 0];
		yield return ["no DNL", Nesting.Concat (ZeroHeightSof, Sos, [0x01, 0x02], [0xFF, 0xD9]), 0];
		yield return ["another marker before DNL", Nesting.Concat (ZeroHeightSof, Sos, [0x01], [0xFF, 0xC4, 0x00, 0x02], Dnl, [0xFF, 0xD9]), 0];
		yield return ["DNL of zero lines", Nesting.Concat (ZeroHeightSof, Sos, [0x01], [0xFF, 0xDC, 0x00, 0x04, 0x00, 0x00]), 0];
		yield return ["DNL with a wrong length", Nesting.Concat (ZeroHeightSof, Sos, [0x01], [0xFF, 0xDC, 0x00, 0x05, 0x00, 0x05, 0x00]), 0];
		yield return ["DNL cut short", Nesting.Concat (ZeroHeightSof, Sos, [0x01], [0xFF, 0xDC, 0x00, 0x04, 0x00]), 0];
		yield return ["scan ends in 0xFF", Nesting.Concat (ZeroHeightSof, Sos, [0x01, 0xFF]), 0];
		yield return ["scan header cut short", Nesting.Concat (ZeroHeightSof, [0xFF, 0xDA, 0x00, 0x08, 0x01]), 0];
	}

	[TestMethod]
	[DynamicData (nameof (DnlLayouts))]
	public void Jpeg_ZeroSofHeight_ReadsTheDnlAfterTheFirstScan (string layout, byte[] data, int height)
	{
		var opened = MediaFile.ReadFromData (data, "a.jpg");
		if (height == 0) {
			Assert.IsFalse (opened.IsSuccess, layout);
			return;
		}

		Assert.IsTrue (opened.IsSuccess, $"{layout}: {opened.Error}");
		var image = (IMediaFile)opened.File!;
		Assert.AreEqual (8, image.ImageProperties!.Value.Width, layout);
		Assert.AreEqual (height, image.ImageProperties.Value.Height, layout);
	}

	[TestMethod]
	public void Jpeg_DnlScan_DoesNotAllocatePerScanByte ()
	{
		static byte[] Build (int n) => Nesting.Concat (ZeroHeightSof, Sos, Enumerable.Repeat (new byte[] { 0xFF, 0x00, 0x11 }, n).SelectMany (b => b).ToArray (), Dnl);
		var data = Build (200_000);
		MediaFileResult? opened = null;
		var allocated = Bounds.LeastAllocated (() => opened = MediaFile.ReadFromData (data, "a.jpg"));
		Assert.IsTrue (opened!.IsSuccess, opened.Error);
		Assert.IsTrue (allocated < 16 * 1024, $"a 600 KB scan allocated {allocated} bytes");
	}

	[TestMethod]
	public void Read_Jpeg_ReportsSofSize ()
	{
		// APP0 before SOF, so the size is not in the first 32 bytes.
		var data = JpegWithApp0AndSof (width: 320, height: 240, app0Length: 40);
		AssertImage (data, "photo.jpg", MediaFormat.Jpeg, 320, 240, "JPEG");
		Assert.AreEqual (8, ImageOf (data, "photo.jpg").ImageProperties!.Value.ColorDepth);
	}

	[TestMethod]
	public void Read_Jpeg_ColorDepthIsPrecisionTimesComponents ()
	{
		var data = JpegWithApp0AndSof (width: 10, height: 4, app0Length: 0, components: 3);
		AssertImage (data, "photo.jpg", MediaFormat.Jpeg, 10, 4, "JPEG");
		Assert.AreEqual (24, ImageOf (data, "photo.jpg").ImageProperties!.Value.ColorDepth);
	}

}
