using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// intents.json and learned.json once stored <see cref="IntentType"/> as its number. New intents
/// were then inserted in the middle of the enum, so every number after them now names a different
/// intent. Both files are written by name now, and a file holding numbers is not trusted.
/// </summary>
[TestClass]
public sealed class IntentFileFormatTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _folder = Path.Combine(Path.GetTempPath(), "intent-format-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    [TestMethod]
    public void IntentRules_AreWrittenByName_AndReadBack()
    {
        var file = Path.Combine(_folder, "intents.json");
        IntentRepository.WriteFile(file,
            [new IntentRule { Intent = IntentType.CreateEnum, Priority = 7, Actions = ["make"], Targets = ["enum"] }]);

        var json = File.ReadAllText(file);
        StringAssert.Contains(json, "\"CreateEnum\"");

        var rules = IntentRepository.ReadFile(file, out var rebuilt);

        Assert.IsFalse(rebuilt);
        var rule = rules.Single(r => r.Intent == IntentType.CreateEnum);
        CollectionAssert.Contains(rule.Actions, "make");
    }

    [TestMethod]
    public void IntentRules_NumericFile_IsReplacedByDefaults_NotMerged_AndKeptAsBak()
    {
        var file = Path.Combine(_folder, "intents.json");
        // 43 was CreateService before CreateEnum and friends were inserted; today it is something
        // else. The odd keyword must not survive into any rule.
        const string numeric = """
            [ { "Intent": 43, "Priority": 1, "Actions": ["zzqqaction"], "Targets": ["zzqqtarget"], "Keywords": [] } ]
            """;
        File.WriteAllText(file, numeric);

        var rules = IntentRepository.ReadFile(file, out var rebuilt);

        Assert.IsTrue(rebuilt);
        Assert.IsFalse(rules.Any(r => r.Actions.Contains("zzqqaction") || r.Targets.Contains("zzqqtarget")),
            "a numeric file was merged instead of replaced");
        Assert.IsTrue(rules.Any(r => r.Intent == IntentType.CreateClass), "the defaults were not loaded");
        Assert.AreEqual(numeric, File.ReadAllText(file + ".bak"));
    }

    [TestMethod]
    public void IntentRules_SecondRebuild_KeepsTheFirstBackup()
    {
        var file = Path.Combine(_folder, "intents.json");
        File.WriteAllText(file + ".bak", "zzqq first backup");
        File.WriteAllText(file, """[ { "Intent": 43 } ]""");

        IntentRepository.ReadFile(file, out var rebuilt);

        Assert.IsTrue(rebuilt);
        Assert.AreEqual("zzqq first backup", File.ReadAllText(file + ".bak"));
        Assert.AreEqual(2, Directory.GetFiles(_folder, "intents.json*.bak").Length,
            "the second untrusted file was not kept beside the first backup");
    }

    [TestMethod]
    public void IntentRules_UnknownName_IsSkipped_NotACrash()
    {
        var file = Path.Combine(_folder, "intents.json");
        File.WriteAllText(file, """
            [
              { "Intent": "NoSuchIntentAnyMore", "Priority": 1, "Actions": ["zzqqgone"], "Targets": [] },
              { "Intent": "ListClasses", "Priority": 1, "Actions": ["zzqqkept"], "Targets": [] }
            ]
            """);

        var rules = IntentRepository.ReadFile(file, out var rebuilt);

        Assert.IsFalse(rebuilt);
        Assert.IsFalse(rules.Any(r => r.Actions.Contains("zzqqgone")));
        Assert.Contains("zzqqkept", rules.Single(r => r.Intent == IntentType.ListClasses).Actions);
    }

    [TestMethod]
    public void Learned_IsWrittenByName_AndReadBack()
    {
        var file = Path.Combine(_folder, "learned.json");
        var memory = new LearnedIntentMemory();
        memory.Reinforce("show my widgets", IntentType.AddConstructor);
        memory.Save(file);

        StringAssert.Contains(File.ReadAllText(file), "\"AddConstructor\"");

        var loaded = new LearnedIntentMemory();
        loaded.Load(file);
        Assert.AreEqual(IntentType.AddConstructor, loaded.Entries.Single().Intent);
    }

    [TestMethod]
    public void Learned_NumericEntries_AreDropped_NamedOnesKept()
    {
        var file = Path.Combine(_folder, "learned.json");
        File.WriteAllText(file, """
            [
              { "Signature": "zzqq numeric", "Intent": 15, "SuccessCount": 3, "FailureCount": 0, "LastUsedUtc": "2026-11-01T00:00:00Z" },
              { "Signature": "zzqq named", "Intent": "ListMethods", "SuccessCount": 3, "FailureCount": 0, "LastUsedUtc": "2026-11-01T00:00:00Z" },
              { "Signature": "zzqq gone", "Intent": "NoSuchIntentAnyMore", "SuccessCount": 3, "FailureCount": 0, "LastUsedUtc": "2026-11-01T00:00:00Z" }
            ]
            """);

        var memory = new LearnedIntentMemory();
        memory.Load(file);

        var entry = memory.Entries.Single();
        Assert.AreEqual("zzqq named", entry.Signature);
        Assert.AreEqual(IntentType.ListMethods, entry.Intent);
    }
}
