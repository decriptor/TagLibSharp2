// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
public class BatchProcessorTests
{
	static readonly string[] EmptyPaths = [];
	static readonly string[] SinglePath = ["file.mp3"];
	static readonly string[] FourPaths = ["a.mp3", "b.mp3", "c.mp3", "d.mp3"];
	static readonly string[] FourPathsLastToFirst = ["d.mp3", "c.mp3", "b.mp3", "a.mp3"];
	static readonly string[] FourPathsUpperCase = ["A.MP3", "B.MP3", "C.MP3", "D.MP3"];
	static readonly int[] OneToFour = [1, 2, 3, 4];
	static readonly string[] TwoPaths = ["first.mp3", "second.mp3"];

	[TestMethod]
	public async Task ProcessAsync_ProcessesAllFiles ()
	{
		var paths = new[] { "file1.mp3", "file2.mp3", "file3.mp3" };

		var results = await BatchProcessor.ProcessAsync (
			paths,
			(path, ct) => Task.FromResult (path.ToUpperInvariant ()));

		Assert.HasCount (3, results);
		Assert.IsTrue (results.All (r => r.IsSuccess));
		Assert.AreEqual ("FILE1.MP3", results[0].Value);
		Assert.AreEqual ("FILE2.MP3", results[1].Value);
		Assert.AreEqual ("FILE3.MP3", results[2].Value);
	}

	[TestMethod]
	public async Task ProcessAsync_HandlesExceptions ()
	{
		var paths = new[] { "good.mp3", "bad.mp3", "good2.mp3" };

		var results = await BatchProcessor.ProcessAsync (
			paths,
			(path, ct) => {
				if (path.Contains ("bad", StringComparison.Ordinal))
					throw new InvalidOperationException ("Test error");
				return Task.FromResult (path);
			});

		Assert.HasCount (3, results);
		Assert.IsTrue (results[0].IsSuccess);
		Assert.IsFalse (results[1].IsSuccess);
		Assert.IsNotNull (results[1].Error);
		Assert.IsInstanceOfType<InvalidOperationException> (results[1].Error);
		Assert.IsTrue (results[2].IsSuccess);
	}

	[TestMethod]
	public async Task ProcessAsync_ReportsProgressOncePerFile ()
	{
		// IProgress<T>.Report is called on the processing thread; Progress<T> would post it on, and the count would
		// depend on when the posts run. This one records each report as it is made.
		var paths = new[] { "file1.mp3", "file2.mp3", "file3.mp3" };
		var progress = new RecordingProgress ();

		var results = await BatchProcessor.ProcessAsync (
			paths,
			(path, ct) => Task.FromResult (path),
			progress: progress);

		Assert.HasCount (3, results);
		Assert.IsTrue (results.All (r => r.IsSuccess));
		Assert.AreEqual (paths.Length, progress.Count);
	}

	sealed class RecordingProgress : IProgress<BatchProgress>
	{
		int _count;

		public int Count => Volatile.Read (ref _count);

		public void Report (BatchProgress value) => Interlocked.Increment (ref _count);
	}

	// The result at an index is the one for the path at that index, whatever order the operations finish in. Here
	// they finish last to first: each waits for its own gate, and a gate is opened only once the operation let
	// through before it has reported its progress, which it does after its result is stored. With operations that
	// finish at once, as in the test above, results kept in the order they finish would pass too.
	[TestMethod]
	public async Task ProcessAsync_OperationsFinishingLastToFirst_ResultsStayInPathOrder ()
	{
		var paths = FourPaths;
		var gates = paths.ToDictionary (path => path, _ => new TaskCompletionSource (TaskCreationOptions.RunContinuationsAsynchronously));
		var progress = new OrderedProgress ();

		var processing = BatchProcessor.ProcessAsync (
			paths,
			async (path, ct) => {
				await gates[path].Task;
				return path.ToUpperInvariant ();
			},
			maxDegreeOfParallelism: paths.Length,
			progress: progress);
		foreach (var path in FourPathsLastToFirst) {
			gates[path].SetResult ();
			// A deadlock guard, not a measure: the wait ends as soon as the report is made.
			Assert.IsTrue (await progress.Reported.WaitAsync (TimeSpan.FromMinutes (1)), "no progress report for " + path);
		}

		var results = await processing;

		CollectionAssert.AreEqual (FourPathsLastToFirst, progress.Reports.Select (r => r.CurrentPath).ToArray (), "the operations finished last to first");
		CollectionAssert.AreEqual (OneToFour, progress.Reports.Select (r => r.Completed).ToArray ());
		CollectionAssert.AreEqual (paths, results.Select (r => r.Path).ToArray ());
		CollectionAssert.AreEqual (FourPathsUpperCase, results.Select (r => r.Value).ToArray ());
	}

	sealed class OrderedProgress : IProgress<BatchProgress>
	{
		public List<BatchProgress> Reports { get; } = [];

		public SemaphoreSlim Reported { get; } = new (0);

		public void Report (BatchProgress value)
		{
			lock (Reports)
				Reports.Add (value);
			Reported.Release ();
		}
	}

	[TestMethod]
	public async Task ProcessAsync_LimitsParallelism ()
	{
		var paths = Enumerable.Range (1, 10).Select (i => $"file{i}.mp3").ToList ();
		var maxConcurrent = 0;
		var currentConcurrent = 0;
		var lockObj = new object ();

		var results = await BatchProcessor.ProcessAsync (
			paths,
			async (path, ct) => {
				lock (lockObj) {
					currentConcurrent++;
					if (currentConcurrent > maxConcurrent)
						maxConcurrent = currentConcurrent;
				}
				await Task.Delay (10, ct);
				lock (lockObj) {
					currentConcurrent--;
				}
				return path;
			},
			maxDegreeOfParallelism: 2);

		Assert.HasCount (10, results);
		Assert.IsLessThanOrEqualTo (maxConcurrent, 2, $"Max concurrent was {maxConcurrent}");
	}

	[TestMethod]
	public void Process_ProcessesAllFiles ()
	{
		var paths = new[] { "file1.mp3", "file2.mp3", "file3.mp3" };

		var results = BatchProcessor.Process (
			paths,
			path => path.ToUpperInvariant ());

		Assert.HasCount (3, results);
		Assert.IsTrue (results.All (r => r.IsSuccess));
	}

	// The same for the synchronous entry: the first path's operation does not return until the second path's result
	// has been stored and reported, so the second finishes first, and the results are still in path order.
	[TestMethod]
	public void Process_SecondPathFinishingFirst_ResultsStayInPathOrder ()
	{
		using var secondReported = new ManualResetEventSlim ();
		var progress = new SignalOn ("second.mp3", secondReported);

		var results = BatchProcessor.Process (
			TwoPaths,
			path => {
				// A deadlock guard, not a measure: the wait ends as soon as the report is made.
				if (path == "first.mp3" && !secondReported.Wait (TimeSpan.FromMinutes (1)))
					throw new TimeoutException ("the second path was not processed while the first waited");
				return path.ToUpperInvariant ();
			},
			maxDegreeOfParallelism: 2,
			progress: progress);

		Assert.HasCount (2, results);
		Assert.IsNull (results[0].Error, results[0].Error?.Message);
		Assert.AreEqual ("first.mp3", results[0].Path);
		Assert.AreEqual ("FIRST.MP3", results[0].Value);
		Assert.AreEqual ("second.mp3", results[1].Path);
		Assert.AreEqual ("SECOND.MP3", results[1].Value);
	}

	sealed class SignalOn (string path, ManualResetEventSlim signal) : IProgress<BatchProgress>
	{
		public void Report (BatchProgress value)
		{
			if (value.CurrentPath == path)
				signal.Set ();
		}
	}

	[TestMethod]
	public void Process_HandlesExceptions ()
	{
		var paths = new[] { "good.mp3", "bad.mp3", "good2.mp3" };

		var results = BatchProcessor.Process (
			paths,
			path => {
				if (path.Contains ("bad", StringComparison.Ordinal))
					throw new InvalidOperationException ("Test error");
				return path;
			});

		Assert.HasCount (3, results);
		var failedResults = results.WhereFailed ().ToList ();
		Assert.HasCount (1, failedResults);
		Assert.AreEqual ("bad.mp3", failedResults[0].Path);
	}

	[TestMethod]
	public void BatchResult_SuccessHasValue ()
	{
		var result = BatchResult<string>.Success ("test.mp3", "result");

		Assert.IsTrue (result.IsSuccess);
		Assert.IsFalse (result.IsCancelled);
		Assert.AreEqual ("test.mp3", result.Path);
		Assert.AreEqual ("result", result.Value);
		Assert.IsNull (result.Error);
	}

	[TestMethod]
	public void BatchResult_FailureHasError ()
	{
		var error = new InvalidOperationException ("Test error");
		var result = BatchResult<string>.Failure ("test.mp3", error);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsFalse (result.IsCancelled);
		Assert.AreEqual ("test.mp3", result.Path);
		Assert.IsNull (result.Value);
		Assert.AreSame (error, result.Error);
	}

	[TestMethod]
	public void BatchResult_CancelledState ()
	{
		var result = BatchResult<string>.Cancelled ("test.mp3");

		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.IsCancelled);
		Assert.AreEqual ("test.mp3", result.Path);
		Assert.IsNull (result.Value);
		Assert.IsNull (result.Error);
	}

	[TestMethod]
	public void BatchProgress_CalculatesPercentage ()
	{
		var progress = new BatchProgress (5, 10, "file5.mp3");

		Assert.AreEqual (5, progress.Completed);
		Assert.AreEqual (10, progress.Total);
		Assert.AreEqual ("file5.mp3", progress.CurrentPath);
		Assert.AreEqual (50.0, progress.PercentComplete);
	}

	[TestMethod]
	public void BatchProgress_HandlesZeroTotal ()
	{
		var progress = new BatchProgress (0, 0, "");

		Assert.AreEqual (0.0, progress.PercentComplete);
	}

	[TestMethod]
	public void WhereSucceeded_FiltersCorrectly ()
	{
		var results = new[] {
			BatchResult<string>.Success ("a.mp3", "A"),
			BatchResult<string>.Failure ("b.mp3", new InvalidOperationException ()),
			BatchResult<string>.Success ("c.mp3", "C"),
			BatchResult<string>.Cancelled ("d.mp3")
		};

		var succeeded = results.WhereSucceeded ().ToList ();

		Assert.HasCount (2, succeeded);
		Assert.AreEqual ("a.mp3", succeeded[0].Path);
		Assert.AreEqual ("c.mp3", succeeded[1].Path);
	}

	[TestMethod]
	public void WhereFailed_FiltersCorrectly ()
	{
		var results = new[] {
			BatchResult<string>.Success ("a.mp3", "A"),
			BatchResult<string>.Failure ("b.mp3", new InvalidOperationException ()),
			BatchResult<string>.Cancelled ("c.mp3")
		};

		var failed = results.WhereFailed ().ToList ();

		Assert.HasCount (1, failed);
		Assert.AreEqual ("b.mp3", failed[0].Path);
	}

	[TestMethod]
	public void SuccessCount_CountsCorrectly ()
	{
		var results = new[] {
			BatchResult<string>.Success ("a.mp3", "A"),
			BatchResult<string>.Failure ("b.mp3", new InvalidOperationException ()),
			BatchResult<string>.Success ("c.mp3", "C")
		};

		Assert.AreEqual (2, results.SuccessCount ());
	}

	[TestMethod]
	public void FailureCount_CountsCorrectly ()
	{
		var results = new[] {
			BatchResult<string>.Success ("a.mp3", "A"),
			BatchResult<string>.Failure ("b.mp3", new InvalidOperationException ()),
			BatchResult<string>.Failure ("c.mp3", new InvalidOperationException ()),
			BatchResult<string>.Cancelled ("d.mp3")
		};

		Assert.AreEqual (2, results.FailureCount ());
	}

	[TestMethod]
	public async Task ProcessAsync_EmptyInput_ReturnsEmpty ()
	{
		var results = await BatchProcessor.ProcessAsync (
			EmptyPaths,
			(path, ct) => Task.FromResult (path));

		Assert.IsEmpty (results);
	}

	[TestMethod]
	public void Process_NullPaths_ThrowsArgumentNullException ()
	{
		Assert.ThrowsExactly<ArgumentNullException> (() =>
			BatchProcessor.Process<string> (null!, path => path));
	}

	[TestMethod]
	public void Process_NullOperation_ThrowsArgumentNullException ()
	{
		Assert.ThrowsExactly<ArgumentNullException> (() =>
			BatchProcessor.Process<string> (SinglePath, null!));
	}
}
