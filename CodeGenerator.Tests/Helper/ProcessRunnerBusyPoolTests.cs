using CodeGenerationEngine.Helper;

namespace CodeGenerator.Tests.Helper;

/// <summary>
/// A child's output is read even when every thread-pool thread is busy, as they are when a build or
/// a web request blocks them. Reads that needed a pool thread lost the output of a child that had
/// succeeded.
/// </summary>
[TestClass]
[DoNotParallelize]
public class ProcessRunnerBusyPoolTests
{
    [TestMethod]
    public void Run_returns_the_output()
        => WithABusyPool(() =>
        {
            var result = ProcessRunner.Run("cmd.exe", "/c echo out& echo err 1>&2");

            Assert.AreEqual("out", result.StandardOutput.Trim());
            Assert.AreEqual("err", result.StandardError.Trim());
        });

    [TestMethod]
    public void RunStreaming_hands_the_lines_over_before_a_timeout()
        => WithABusyPool(() =>
        {
            var lines = new List<string>();

            var result = ProcessRunner.RunStreaming(
                "cmd.exe", "/c echo one& echo two& ping -n 60 127.0.0.1 > nul", lines.Add,
                timeout: TimeSpan.FromSeconds(2));

            Assert.IsTrue(result.TimedOut);
            CollectionAssert.AreEqual(new[] { "one", "two" }, lines.Select(l => l.Trim()).ToArray());
        });

    private static void WithABusyPool(Action body)
    {
        ThreadPool.GetMinThreads(out var workers, out _);

        // Far more than the pool adds while the body runs: it grows by about one thread a second.
        using var release = new ManualResetEventSlim();
        var blocked = Enumerable.Range(0, workers + 200).Select(_ => Task.Run(() => release.Wait())).ToArray();

        try
        {
            body();
        }
        finally
        {
            release.Set();
            Task.WaitAll(blocked);
        }
    }
}
