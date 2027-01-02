// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// Async tests for MediaFile

using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Async")]
public class MediaFileAsyncTests
{
	[TestMethod]
	public async Task OpenAsync_ValidFlac_ReturnsFlacFile ()
	{
		// Arrange - create a temp file with minimal FLAC data
		var data = TestBuilders.Flac.CreateMinimal ();
		var tempPath = Path.GetTempFileName ();
		try {
			await File.WriteAllBytesAsync (tempPath, data);

			// Act
			var result = await MediaFile.ReadAsync (tempPath);

			// Assert
			Assert.IsTrue (result.IsSuccess);
			Assert.AreEqual (MediaFormat.Flac, result.Format);
			Assert.IsNotNull (result.File);
		} finally {
			File.Delete (tempPath);
		}
	}

	[TestMethod]
	public async Task OpenAsync_FileNotFound_ReturnsFailure ()
	{
		// Arrange - non-existent file
		var path = Path.Combine (Path.GetTempPath (), $"nonexistent_{Guid.NewGuid ()}.flac");

		// Act
		var result = await MediaFile.ReadAsync (path);

		// Assert
		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
		// The failure says what went wrong and names the path that was asked for.
		Assert.AreEqual ("File not found: " + path, result.Error);
	}

	[TestMethod]
	public async Task OpenAsync_NullPath_ThrowsArgumentNullException ()
	{
		// Act & Assert
		await Assert.ThrowsExactlyAsync<ArgumentNullException> (
			() => MediaFile.ReadAsync ((string)null!));
	}

	[TestMethod]
	public async Task OpenAsync_CancellationToken_IsPropagated ()
	{
		// Arrange - write some data so file read is attempted
		var data = TestBuilders.Flac.CreateMinimal ();
		var tempPath = Path.GetTempFileName ();
		try {
			await File.WriteAllBytesAsync (tempPath, data);
			var cts = new CancellationTokenSource ();
			cts.Cancel ();

			// Act - the token is cancelled before the call, so the read cannot finish first
			var result = await MediaFile.ReadAsync (tempPath, cancellationToken: cts.Token);

			// Assert - a path read reports a cancellation as a failure result, as it reports a missing file. It
			// neither throws nor returns the file it was told not to read.
			Assert.IsFalse (result.IsSuccess);
			Assert.IsNull (result.File);
			Assert.AreEqual ("Operation was cancelled", result.Error);
		} finally {
			File.Delete (tempPath);
		}
	}

	[TestMethod]
	public void Open_NullPath_ThrowsArgumentNullException ()
	{
		// Act & Assert
		Assert.ThrowsExactly<ArgumentNullException> (
			() => MediaFile.Read ((string)null!));
	}

	[TestMethod]
	public void Open_FileNotFound_ReturnsFailure ()
	{
		// Arrange
		var path = Path.Combine (Path.GetTempPath (), $"nonexistent_{Guid.NewGuid ()}.flac");

		// Act
		var result = MediaFile.Read (path);

		// Assert
		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
		// The failure says what went wrong and names the path that was asked for.
		Assert.AreEqual ("File not found: " + path, result.Error);
	}
}
