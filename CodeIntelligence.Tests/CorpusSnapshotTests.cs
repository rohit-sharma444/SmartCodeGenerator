using System.Security.Cryptography;
using System.Text;
using CodeGenerationEngine.Core;
using CodeIntelligence.Corpus;
using Xunit;

namespace CodeIntelligence.Tests;

/// <summary>
/// Pins the AI corpus exactly as the index sees it. AiLayer.EnsureIndexMatchesCorpus rebuilds the
/// index when the SET of <c>ContentHash</c> values (SHA-256 of <c>"{Text}|{Intent}"</c>) from
/// <see cref="CorpusHarvester.Harvest()"/> differs from the stored set; source kind and reference do
/// not take part. So this file holds the hash of that set and every (intent, text) pair behind it:
/// if a command-registry move leaves the file the same, no install re-embeds its corpus.
/// Regenerate on purpose only:
/// <code>UPDATE_COMMAND_SNAPSHOTS=1 dotnet test CodeIntelligence.Tests --filter "FullyQualifiedName~Snapshot"</code>
/// </summary>
/// <remarks>
/// Harvested from the built-in rules alone (IntentRepository.ReadFile with no file, as on a fresh
/// install), not from the intents.json beside the test binary, which other tests may change.
/// </remarks>
public sealed class CorpusSnapshotTests
{
    private const string UpdateVariable = "UPDATE_COMMAND_SNAPSHOTS";

    [Fact]
    public void Harvested_corpus_is_unchanged()
    {
        var rules = IntentRepository.ReadFile(
            Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".json"), out _);
        var corpus = CorpusHarvester.Harvest(rules);

        var setHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join("\n", corpus.Select(d => d.ContentHash).Distinct().Order(StringComparer.Ordinal)))));

        var text = new StringBuilder();
        text.Append("# CorpusHarvester.Harvest(built-in rules): the (intent, text) pairs the AI index is built from\n");
        text.Append($"# documents={corpus.Count} content-hash-set={setHash}\n");
        foreach (var line in corpus.Select(d => $"{d.Intent} | {d.Text}").Order(StringComparer.Ordinal))
            text.Append(line).Append('\n');

        AssertMatches(Path.Combine(RepoRoot(), "CodeIntelligence.Tests", "Snapshots", "corpus.txt"), text.ToString());
    }

    // Line endings reduced to LF on both sides, so a CRLF checkout cannot make this red.
    private static void AssertMatches(string path, string actual)
    {
        var rendered = Normalize(actual) + "\n";
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, rendered);
            return;
        }

        var regenerate = $"Regenerate with: {UpdateVariable}=1 dotnet test --filter \"FullyQualifiedName~Snapshot\"";
        Assert.True(File.Exists(path), $"Missing snapshot {path}. {regenerate}");

        var expected = Normalize(File.ReadAllText(path)).Split('\n');
        var got = Normalize(actual).Split('\n');
        var i = 0;
        while (i < expected.Length && i < got.Length && expected[i] == got[i])
            i++;

        if (i < expected.Length || i < got.Length)
            Assert.Fail($"{Path.GetFileName(path)} changed. First difference at line {i + 1} "
                + $"(expected {expected.Length} lines, got {got.Length}):\n"
                + $"  expected: {(i < expected.Length ? expected[i] : "<end of file>")}\n"
                + $"  actual:   {(i < got.Length ? got[i] : "<end of file>")}\n{regenerate}");
    }

    private static string Normalize(string s) => s.Replace("\r\n", "\n").Replace("\r", "\n").TrimEnd('\n');

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
