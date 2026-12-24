using CodeGenerationEngine.Helper;

namespace CodeGenerator.Tests.Helper;

/// <summary>
/// The streaming overload. It exists so a three-minute `dotnet build` can report progress
/// instead of appearing at the end all at once; <c>Run</c> reads to the end and cannot.
/// </summary>
[TestClass]
public class ProcessRunnerStreamingTests
{
    [TestMethod]
    public void Hands_each_line_over_as_it_arrives()
    {
        var lines = new List<string>();

        var result = ProcessRunner.RunStreaming(
            "cmd.exe", "/c echo one& echo two& echo three", lines.Add);

        Assert.AreEqual(0, result.ExitCode);
        Assert.HasCount(3, lines);
        Assert.AreEqual("one", lines[0].Trim());
        Assert.AreEqual("three", lines[2].Trim());
    }

    // Callers that already have the whole output must keep working, so the streamed lines are
    // also accumulated into the result exactly as Run would have.
    [TestMethod]
    public void Still_returns_the_whole_output_in_the_result()
    {
        var result = ProcessRunner.RunStreaming("cmd.exe", "/c echo hello", _ => { });

        StringAssert.Contains(result.StandardOutput, "hello");
    }

    [TestMethod]
    public void Reports_a_non_zero_exit_code()
    {
        var result = ProcessRunner.RunStreaming("cmd.exe", "/c exit 3", _ => { });

        Assert.AreEqual(3, result.ExitCode);
    }

    [TestMethod]
    public void Writes_standard_input_and_closes_it()
    {
        var lines = new List<string>();

        var result = ProcessRunner.RunStreaming("findstr.exe", "\"^\"", lines.Add, standardInput: "alpha\r\nbeta\r\n");

        Assert.AreEqual(0, result.ExitCode);
        CollectionAssert.AreEqual(new[] { "alpha", "beta" }, lines.Select(l => l.Trim()).ToArray());
    }

    [TestMethod]
    public void Sets_the_childs_environment()
    {
        var lines = new List<string>();

        ProcessRunner.RunStreaming("cmd.exe", "/c echo %SCG_SCRIPT_TEST%", lines.Add,
            environment: new Dictionary<string, string> { ["SCG_SCRIPT_TEST"] = "from the parent" });

        Assert.AreEqual("from the parent", lines.Single().Trim());
    }

    // On a timeout it killed the child and returned at once, without draining the readers: the
    // lines still in the pipe were lost when the process was disposed, or reached onLine after
    // the call had returned, where a chat script's collector, closed by then, dropped them.
    [TestMethod]
    public void After_a_timeout_the_lines_already_written_are_handed_over_before_it_returns()
    {
        var lines = new List<string>();
        var returned = false;
        var late = 0;
        var timeout = TimeSpan.FromSeconds(6);

        // The consumer holds its first line until a second after the timeout, so the other lines
        // are still in the pipe when the child is killed. Not a sleep per line: under the load of
        // the full suite a timed consumer and the child's own writes raced.
        using var release = new ManualResetEventSlim();

        // A thread, not a Timer: a timer fires on the pool, which the full suite can keep busy.
        new Thread(() =>
        {
            Thread.Sleep(timeout + TimeSpan.FromSeconds(1));
            release.Set();
        }) { IsBackground = true }.Start();

        // 200 short lines fit in the pipe at once; then the child waits until it is killed. Typed
        // from a file, not echoed one by one: a busy machine killed it before it had written them all.
        using var written = new TempFile(string.Concat(Enumerable.Range(1, 200).Select(i => $"line {i}\r\n")));
        var result = ProcessRunner.RunStreaming(
            "cmd.exe", $"/c type \"{written.Path}\" & ping -n 60 127.0.0.1 > nul",
            line =>
            {
                release.Wait();
                lock (lines)
                {
                    if (Volatile.Read(ref returned)) late++;
                    lines.Add(line);
                }
            },
            timeout: timeout);
        Volatile.Write(ref returned, true);
        Thread.Sleep(500);

        Assert.IsTrue(result.TimedOut);
        lock (lines)
        {
            Assert.AreEqual(0, late, $"{late} lines arrived after it returned");
            Assert.AreEqual("line 200", lines.LastOrDefault()?.Trim(), $"only {lines.Count} of 200 lines were handed over");
            Assert.HasCount(200, lines);
            StringAssert.Contains(result.StandardOutput, "line 200");
        }
    }

    private sealed class TempFile : IDisposable
    {
        public TempFile(string text) => File.WriteAllText(Path, text);

        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), $"scg-lines-{Guid.NewGuid():N}.txt");

        public void Dispose() => File.Delete(Path);
    }
}
