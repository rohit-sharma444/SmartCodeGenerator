using System.Reflection;
using System.Text;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Service;
using CodeGenerator.Tests.Helper;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// Pins the command-recognition data as it is before it moves into one command registry
/// (docs/superpowers/specs/2026-12-01-command-registry-design.md). Each table is rendered as
/// sorted text and compared with a file in <c>CodeGenerator.Tests/Snapshots</c>; a move that
/// changes nothing leaves every file the same. Regenerate on purpose only:
/// <code>UPDATE_COMMAND_SNAPSHOTS=1 dotnet test CodeGenerator.Tests --filter "FullyQualifiedName~Snapshot"</code>
/// </summary>
[TestClass]
public sealed class CommandRecognitionSnapshotTests
{
    /// <summary>Every (verb, target) -> intent row of the mapper's table.</summary>
    [TestMethod]
    public void NlpCommandMapper_table_is_unchanged()
    {
        var field = typeof(NlpCommandMapper).GetField("Table", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(field, "NlpCommandMapper.Table was renamed; point this test at the new table.");
        var table = (Dictionary<(string Verb, string Target), IntentType>)field.GetValue(null)!;

        var lines = table
            .Select(row => $"{row.Key.Verb} | {row.Key.Target} -> {row.Value}")
            .Order(StringComparer.Ordinal);

        SnapshotFile.AssertMatches("nlp-mapper-table.txt",
            $"# NlpCommandMapper verb | target -> intent ({table.Count} rows)\n" + string.Join("\n", lines));
    }

    /// <summary>
    /// The built-in intent rules, in two forms. Their order drives no matching: the rules feed only
    /// the AI corpus (sorted by the harvester) and the intents.json file (Merge appends a missing
    /// rule in this order, and Find takes the first rule for an intent). So the sorted form, with
    /// every list sorted, is the one that must not change; the declared form pins the file's order.
    /// </summary>
    [TestMethod]
    public void IntentRepository_default_rules_are_unchanged()
    {
        var rules = DefaultRules();

        var sorted = new StringBuilder($"# IntentRepository built-in rules, sorted ({rules.Count} rules)\n");
        foreach (var rule in rules.OrderBy(r => r.Intent.ToString(), StringComparer.Ordinal).ThenBy(r => r.Priority))
            sorted.Append(Render(rule, sortLists: true));

        SnapshotFile.AssertMatches("intent-rules.sorted.txt", sorted.ToString());
    }

    [TestMethod]
    public void IntentRepository_default_rules_keep_their_declared_order()
    {
        var rules = DefaultRules();

        var declared = new StringBuilder($"# IntentRepository built-in rules, declared order ({rules.Count} rules)\n");
        foreach (var rule in rules)
            declared.Append(Render(rule, sortLists: false));

        SnapshotFile.AssertMatches("intent-rules.declared.txt", declared.ToString());
    }

    /// <summary>Every exact phrase -> intent, and that matching is trimmed and ignores case.</summary>
    [TestMethod]
    public void LiteralCommandTable_is_unchanged()
    {
        var rows = LiteralCommandTable.Intents
            .SelectMany(intent => LiteralCommandTable.PhrasesFor(intent).Select(phrase => (phrase, intent)))
            .ToList();

        var lines = rows.Select(row =>
        {
            var loose = LiteralCommandTable.TryResolve($"  {row.phrase.ToUpperInvariant()} ", out var looseIntent)
                ? looseIntent.ToString()
                : "not resolved";
            return $"{row.phrase} -> {row.intent} (upper case, padded: {loose})";
        }).Order(StringComparer.Ordinal);

        SnapshotFile.AssertMatches("literal-command-table.txt",
            $"# LiteralCommandTable phrase -> intent ({rows.Count} phrases)\n" + string.Join("\n", lines));
    }

    /// <summary>
    /// The help catalog in declared order. docs/commands.md pins the same fields but sorted by
    /// category and command; the declared order is what tab completion, the suggester and the chat
    /// catalog walk, so it is pinned here.
    /// </summary>
    [TestMethod]
    public void CommandDictionary_entries_keep_their_declared_order()
    {
        var text = new StringBuilder($"# CommandDictionary.Commands, declared order ({CommandDictionary.Commands.Count} entries)\n");
        var index = 0;
        foreach (var info in CommandDictionary.Commands)
        {
            text.Append($"{++index:D3} [{info.Category}] {info.Command}\n");
            text.Append($"    description: {info.Description}\n");
            text.Append($"    example: {info.Example}\n");
        }

        SnapshotFile.AssertMatches("command-dictionary.txt", text.ToString());
    }

    /// <summary>
    /// For every IntentType: has a handler (IsSupported), is produced by a CommandFront guard, by
    /// the literal table, by the mapper, and is a class-target intent (the "Using the current
    /// class" note). The extractor's verbatim set is an inline expression, so it is pinned by
    /// behaviour in <see cref="CommandGuardOrderSnapshotTests"/> instead.
    /// </summary>
    [TestMethod]
    public void Intent_surface_is_unchanged()
    {
        var field = typeof(CommandHandlingService).GetField("ClassTargetIntents", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(field, "CommandHandlingService.ClassTargetIntents was renamed; point this test at the new set.");
        var classTarget = (IReadOnlySet<IntentType>)field.GetValue(null)!;

        var guarded = CommandFront.GuardedIntents.ToHashSet();
        var literal = LiteralCommandTable.Intents.ToHashSet();
        var mapped = NlpCommandMapper.MappedIntents.ToHashSet();

        static string Flag(bool on, string name) => on ? name : new string('.', name.Length);

        var lines = Enum.GetValues<IntentType>()
            .Select(intent => $"{intent,-26} "
                + string.Join(' ',
                    Flag(CommandHandlingService.IsSupported(intent), "handler"),
                    Flag(guarded.Contains(intent), "guard"),
                    Flag(literal.Contains(intent), "literal"),
                    Flag(mapped.Contains(intent), "mapper"),
                    Flag(classTarget.Contains(intent), "class-target")))
            .Order(StringComparer.Ordinal);

        SnapshotFile.AssertMatches("intent-surface.txt",
            $"# Per IntentType: handler (IsSupported) | CommandFront.GuardedIntents | LiteralCommandTable | "
            + $"NlpCommandMapper | ClassTargetIntents\n"
            + $"# guarded={guarded.Count} literal={literal.Count} mapped={mapped.Count} class-target={classTarget.Count}\n"
            + string.Join("\n", lines));
    }

    // The built-in rules alone: ReadFile with no file gives exactly GetDefaultRules().
    private static List<IntentRule> DefaultRules() =>
        IntentRepository.ReadFile(
            Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".json"), out _);

    private static string Render(IntentRule rule, bool sortLists)
    {
        IEnumerable<string> List(IEnumerable<string> items) =>
            sortLists ? items.Order(StringComparer.Ordinal) : items;

        return $"{rule.Intent} priority={rule.Priority} enabled={rule.IsEnabled}\n"
            + $"    actions: {string.Join(", ", List(rule.Actions))}\n"
            + $"    targets: {string.Join(", ", List(rule.Targets))}\n"
            + $"    keywords: {string.Join(", ", List(rule.Keywords))}\n";
    }
}
