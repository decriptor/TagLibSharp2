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
	static readonly string[] ThreePaths = ["one.mp3", "two.mp3", "three.mp3"];
	static readonly string[] FourPaths = ["a.mp3", "b.mp3", "c.mp3", "d.mp3"];
	static readonly string[] FourPathsLastToFirst = ["d.mp3", "c.mp3", "b.mp3", "a.mp3"];
	static readonly string[] FourPathsUpperCase = ["A.MP3", "B.MP3", "C.MP3", "D.MP3"];
	static readonly int[] OneToFour = [1, 2, 3, 4];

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

	// Cancellation part way: with one operation at a time, the operation that runs first cancels the token. Which path
	// that is, is the scheduler's choice, and an operation that was waiting for its turn may still be let through with
	// the cancelled token, so each operation records that it ran and no count of them is expected. Whatever ran, every
	// path has its result: a path that ran has what its operation did, and one that never ran is cancelled.
	// ProcessAsync_TokenCancelledBeforeTheCall_ReturnsEveryPathAsCancelled is the case where none runs, on every run.
	[TestMethod]
	[DataRow (false, DisplayName = "the cancelling operation returns its value")]
	[DataRow (true, DisplayName = "the cancelling operation throws the cancellation")]
	public async Task ProcessAsync_CancelledByTheFirstOperation_EveryPathHasItsResult (bool throws)
	{
		using var cts = new CancellationTokenSource ();
		var ran = new List<string> ();

		var results = await BatchProcessor.ProcessAsync (
			ThreePaths,
			(path, ct) => {
				lock (ran)
					ran.Add (path);
				cts.Cancel ();
				if (throws)
					ct.ThrowIfCancellationRequested ();
				return Task.FromResult (path.ToUpperInvariant ());
			},
			maxDegreeOfParallelism: 1,
			cancellationToken: cts.Token);

		Assert.IsNotEmpty (ran);
		CollectionAssert.AreEqual (ThreePaths, results.Select (r => r.Path).ToArray ());
		foreach (var result in results) {
			var finished = ran.Contains (result.Path) && !throws;
			Assert.AreEqual (finished, result.IsSuccess, result.Path);
			Assert.AreEqual (!finished, result.IsCancelled, result.Path);
			Assert.AreEqual (finished ? result.Path.ToUpperInvariant () : null, result.Value, result.Path);
			Assert.IsNull (result.Error, result.Path);
		}
	}

	// Cancelled before the call: the method returns, no operation runs, and every path is reported as cancelled.
	[TestMethod]
	public async Task ProcessAsync_TokenCancelledBeforeTheCall_ReturnsEveryPathAsCancelled ()
	{
		using var cts = new CancellationTokenSource ();
		cts.Cancel ();
		var ran = 0;
		var progress = new RecordingProgress ();

		var results = await BatchProcessor.ProcessAsync (
			ThreePaths,
			(path, ct) => {
				Interlocked.Increment (ref ran);
				return Task.FromResult (path);
			},
			progress: progress,
			cancellationToken: cts.Token);

		Assert.AreEqual (0, ran);
		Assert.AreEqual (0, progress.Count, "an operation that never ran reports no progress, as before");
		CollectionAssert.AreEqual (ThreePaths, results.Select (r => r.Path).ToArray ());
		CollectionAssert.AreEqual (ThreePaths.Select (BatchResult<string>.Cancelled).ToArray (), results.ToArray ());
		Assert.IsTrue (results.All (r => r.Value is null && r.Error is null));
	}

	// TransformTagsAsync runs on ProcessAsync, so it reports a file it never read the same way.
	[TestMethod]
	public async Task TransformTagsAsync_TokenCancelledBeforeTheCall_ReturnsEveryPathAsCancelled ()
	{
		using var cts = new CancellationTokenSource ();
		cts.Cancel ();
		var read = 0;

		var results = await BatchProcessor.TransformTagsAsync<object, Tag> (
			ThreePaths,
			(path, ct) => {
				Interlocked.Increment (ref read);
				return Task.FromResult<(object file, Tag tag)?> (null);
			},
			tag => tag.Title = "never",
			(file, path, ct) => Task.CompletedTask,
			cancellationToken: cts.Token);

		Assert.AreEqual (0, read);
		CollectionAssert.AreEqual (ThreePaths.Select (BatchResult<bool>.Cancelled).ToArray (), results.ToArray ());
		Assert.IsTrue (results.All (r => !r.Value && r.Error is null));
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

	// The same for the synchronous entry. No operation waits for another: Parallel.For may run two iterations at once
	// and need not, so each of sixteen operations only takes about a millisecond. Where a second thread joins while
	// they run, it starts further down the list, a later path finishes before an earlier one, and results kept in
	// the order they finish would fail here. Where none joins, the paths finish in path order, the run cannot tell
	// the two orders apart, and the output says so: ProcessAsync_OperationsFinishingLastToFirst_ResultsStayInPathOrder
	// tells them apart on every run.
	[TestMethod]
	public void Process_OperationsThatMayOverlap_ResultsStayInPathOrder ()
	{
		var paths = Enumerable.Range (0, 16).Select (i => $"{i:D2}.mp3").ToArray ();
		var progress = new OrderedProgress ();

		var results = BatchProcessor.Process (
			paths,
			path => {
				Thread.Sleep (1);
				return path.ToUpperInvariant ();
			},
			maxDegreeOfParallelism: 4,
			progress: progress);

		Assert.IsTrue (results.All (r => r.IsSuccess));
		CollectionAssert.AreEqual (paths, results.Select (r => r.Path).ToArray ());
		CollectionAssert.AreEqual (Enumerable.Range (0, 16).Select (i => $"{i:D2}.MP3").ToArray (), results.Select (r => r.Value).ToArray ());
		var finished = progress.Reports.OrderBy (r => r.Completed).Select (r => r.CurrentPath).ToArray ();
		CollectionAssert.AreEquivalent (paths, finished, "each path reported once");
		TestContext.WriteLine (finished.SequenceEqual (paths)
			? "The paths finished in path order, so this run did not tell path order from the order they finish in."
			: $"The paths finished in the order {string.Join (", ", finished)}, and the results are in path order.");
	}

	public TestContext TestContext { get; set; } = null!;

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
