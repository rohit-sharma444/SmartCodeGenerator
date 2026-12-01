namespace CodeGenerator.Tests.Helper;

/// <summary>
/// Compares a rendered text against a checked-in file under <c>CodeGenerator.Tests/Snapshots</c>.
/// Regenerate every snapshot with:
/// <code>UPDATE_COMMAND_SNAPSHOTS=1 dotnet test CodeGenerator.Tests --filter "FullyQualifiedName~Snapshot"</code>
/// </summary>
/// <remarks>
/// The files are written with LF and compared with every line ending reduced to LF, so a CRLF
/// checkout (git's <c>text=auto</c> on Windows) cannot make a test red. A failure names the first
/// line that differs, not the whole text.
/// </remarks>
internal static class SnapshotFile
{
    public const string UpdateVariable = "UPDATE_COMMAND_SNAPSHOTS";

    public static void AssertMatches(string name, string actual) =>
        AssertMatches(Path.Combine(RepoRoot(), "CodeGenerator.Tests", "Snapshots", name), actual, UpdateVariable);

    internal static void AssertMatches(string path, string actual, string updateVariable)
    {
        var rendered = Normalize(actual) + "\n";

        if (Environment.GetEnvironmentVariable(updateVariable) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, rendered);
            return;
        }

        var regenerate = $"Regenerate with: {updateVariable}=1 dotnet test --filter \"FullyQualifiedName~Snapshot\"";
        Assert.IsTrue(File.Exists(path), $"Missing snapshot {path}. {regenerate}");

        var message = FirstDifference(Normalize(File.ReadAllText(path)), Normalize(actual));
        if (message is not null)
            Assert.Fail($"{Path.GetFileName(path)} changed. {message}\n{regenerate}");
    }

    /// <summary>The first line that differs, or null when the two texts are the same.</summary>
    internal static string? FirstDifference(string expected, string actual)
    {
        if (expected == actual)
            return null;

        var e = expected.Split('\n');
        var a = actual.Split('\n');
        var i = 0;
        while (i < e.Length && i < a.Length && e[i] == a[i])
            i++;

        var expectedLine = i < e.Length ? e[i] : "<end of file>";
        var actualLine = i < a.Length ? a[i] : "<end of file>";
        return $"First difference at line {i + 1} (expected {e.Length} lines, got {a.Length}):\n"
            + $"  expected: {expectedLine}\n"
            + $"  actual:   {actualLine}";
    }

    private static string Normalize(string s) => EmittedLines.Normalized(s).TrimEnd('\n');

    /// <summary>The repository root: the directory above the test binary that holds
    /// <c>Directory.Build.props</c>.</summary>
    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props")))
            dir = dir.Parent;

        Assert.IsNotNull(dir, "Could not locate the repo root (no Directory.Build.props above the test binary).");
        return dir!.FullName;
    }
}
