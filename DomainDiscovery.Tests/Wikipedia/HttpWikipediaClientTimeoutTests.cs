using System.Diagnostics;
using DomainDiscovery.Wikipedia;
using Xunit;

namespace DomainDiscovery.Tests.Wikipedia;

public class HttpWikipediaClientTimeoutTests
{
    /// <summary>Never responds, so only a timeout can end the request.</summary>
    /// <remarks>
    /// ConfigureAwait(false), as HttpClient's own handlers do: without it the cancelled await
    /// resumed on xUnit's context, which has one worker per CPU. The test thread is blocked in the
    /// client's GetResult, so on a 4-CPU CI runner the 250 ms timeout waited until another test
    /// freed a worker, and FetchExtract took 22 s.
    /// </remarks>
    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            throw new UnreachableException();
        }
    }

    /// <summary>A context whose posts run only after 5 s, as xUnit's does when every worker is
    /// running another test.</summary>
    private sealed class BusyContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
            => new Thread(() => { Thread.Sleep(5000); d(state); }) { IsBackground = true }.Start();
    }

    private static string NewCacheDir()
        => Path.Combine(Path.GetTempPath(), "dd-timeout-test-" + Guid.NewGuid());

    [Fact]
    public void DefaultTimeout_IsShortEnoughToNotStrandTheCli()
    {
        // HttpClient's own default is 100s, and Discover issues several requests
        // back to back, so an unset timeout can freeze `build app:` for minutes.
        Assert.True(HttpWikipediaClient.DefaultTimeout <= TimeSpan.FromSeconds(30));
        Assert.True(HttpWikipediaClient.DefaultTimeout > TimeSpan.Zero);
    }

    [Fact]
    public void Search_RequestNeverCompletes_GivesUpAtTheTimeoutAndReturnsEmpty()
    {
        var dir = NewCacheDir();
        var client = new HttpWikipediaClient(
            dir, new HttpClient(new HangingHandler()), TimeSpan.FromMilliseconds(250));

        try
        {
            var stopwatch = Stopwatch.StartNew();
            var hits = client.Search("Book");
            stopwatch.Stop();

            Assert.Empty(hits);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10),
                $"Search blocked for {stopwatch.Elapsed}; the timeout was not applied.");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void FetchExtract_RequestNeverCompletes_GivesUpAtTheTimeoutAndReturnsEmpty()
    {
        var dir = NewCacheDir();
        var client = new HttpWikipediaClient(
            dir, new HttpClient(new HangingHandler()), TimeSpan.FromMilliseconds(250));

        try
        {
            var stopwatch = Stopwatch.StartNew();
            var extract = client.FetchExtract("Book");
            stopwatch.Stop();

            Assert.Equal(string.Empty, extract);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10),
                $"FetchExtract blocked for {stopwatch.Elapsed}; the timeout was not applied.");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void TimedOutRequest_IsNotCached_SoALaterRunCanSucceed()
    {
        var dir = NewCacheDir();
        var client = new HttpWikipediaClient(
            dir, new HttpClient(new HangingHandler()), TimeSpan.FromMilliseconds(250));

        try
        {
            client.Search("Book");

            // A cached empty body would pin the failure to disk forever.
            var cached = Directory.Exists(dir) ? Directory.GetFiles(dir) : Array.Empty<string>();
            Assert.Empty(cached);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Timeout_DoesNotWaitForABusyCallerContext()
    {
        var dir = NewCacheDir();
        var client = new HttpWikipediaClient(
            dir, new HttpClient(new HangingHandler()), TimeSpan.FromMilliseconds(250));
        var original = SynchronizationContext.Current;

        try
        {
            SynchronizationContext.SetSynchronizationContext(new BusyContext());
            var stopwatch = Stopwatch.StartNew();
            var extract = client.FetchExtract("Book");
            stopwatch.Stop();

            // The bound is the assertion: a request that resumes on the context takes 5 s or more.
            Assert.Equal(string.Empty, extract);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3),
                $"FetchExtract took {stopwatch.Elapsed}; the timeout waited for the caller's context.");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(original);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
