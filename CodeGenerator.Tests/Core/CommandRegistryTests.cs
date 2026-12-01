using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// The command registry's own rules. The snapshot tests pin what recognition builds from it; these
/// catch a definition that is wrong in itself, so a new command fails here with a clear message.
/// </summary>
[TestClass]
public sealed class CommandRegistryTests
{
    [TestMethod]
    public void No_intent_has_two_definitions()
    {
        var duplicates = CommandRegistry.All
            .GroupBy(d => d.Intent)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key.ToString())
            .ToList();

        Assert.IsEmpty(duplicates, "Defined more than once: " + string.Join(", ", duplicates));
    }

    [TestMethod]
    public void Every_definition_has_a_recognition_source()
    {
        var unrecognised = CommandRegistry.All
            .Where(d => !d.Hidden && d.LiteralPhrases.Count == 0 && d.VerbTargets is null && !d.RecognisedByGuard)
            .Select(d => d.Intent.ToString())
            .ToList();

        Assert.IsEmpty(unrecognised,
            "No literal phrase, no verb list and no guard: " + string.Join(", ", unrecognised));
    }

    /// <summary>GuardedIntents is computed from the guards' Produces, so this proves the definitions match the real guards.</summary>
    [TestMethod]
    public void RecognisedByGuard_matches_CommandFront_GuardedIntents()
    {
        var flagged = CommandRegistry.All.Where(d => d.RecognisedByGuard).Select(d => d.Intent).ToHashSet();
        var guarded = CommandFront.GuardedIntents.ToHashSet();

        var notGuarded = flagged.Except(guarded).Select(i => i.ToString()).ToList();
        var notFlagged = guarded.Except(flagged).Select(i => i.ToString()).ToList();

        Assert.IsEmpty(notGuarded, "RecognisedByGuard, but no guard produces it: " + string.Join(", ", notGuarded));
        Assert.IsEmpty(notFlagged, "A guard produces it, but RecognisedByGuard is not set: " + string.Join(", ", notFlagged));
    }

    [TestMethod]
    public void No_literal_phrase_is_declared_twice()
    {
        var duplicates = CommandRegistry.LiteralPhrases
            .GroupBy(row => row.Phrase.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        Assert.IsEmpty(duplicates, "Literal phrase declared twice: " + string.Join(", ", duplicates));
    }

    /// <summary>
    /// LiteralCommandTable.TryResolve trims and lower-cases the input, so a phrase declared with a
    /// capital or a stray space would never match.
    /// </summary>
    [TestMethod]
    public void Literal_phrases_are_lower_case_and_trimmed()
    {
        var bad = CommandRegistry.LiteralPhrases
            .Where(row => row.Phrase.Length == 0 || row.Phrase != row.Phrase.Trim().ToLowerInvariant())
            .Select(row => $"{row.Intent}: \"{row.Phrase}\"")
            .ToList();

        Assert.IsEmpty(bad, "Literal phrases must be lower case and trimmed: " + string.Join(", ", bad));
    }

    /// <summary>The mapper keeps the last row for a pair, so a pair two commands claim is a silent loss.</summary>
    [TestMethod]
    public void No_mapper_pair_belongs_to_two_intents()
    {
        var clashes = CommandRegistry.VerbTargetTable
            .GroupBy(row => (row.Verb, row.Target))
            .Where(g => g.Select(row => row.Intent).Distinct().Count() > 1)
            .Select(g => $"{g.Key.Verb} {g.Key.Target} -> {string.Join("/", g.Select(row => row.Intent).Distinct())}")
            .ToList();

        Assert.IsEmpty(clashes, "Mark one side AI only (AiOnly or AiOnlyTargets): " + string.Join("; ", clashes));
    }

    [TestMethod]
    public void Verb_lists_are_well_formed()
    {
        var problems = new List<string>();
        foreach (var definition in CommandRegistry.All)
        {
            var verbs = definition.VerbTargets;
            if (verbs is null)
            {
                if (definition.Keywords.Count > 0)
                    problems.Add($"{definition.Intent}: keywords without a verb list");
                continue;
            }

            if (verbs.Verbs.Count == 0 || verbs.Targets.Count == 0)
                problems.Add($"{definition.Intent}: a verb list needs a verb and a target");

            var strays = verbs.AiOnlyTargets.Except(verbs.Targets, StringComparer.OrdinalIgnoreCase).ToList();
            if (strays.Count > 0)
                problems.Add($"{definition.Intent}: AI-only targets not in Targets: {string.Join(", ", strays)}");

            var words = verbs.Verbs.Concat(verbs.Targets);
            if (words.Any(word => word != word.Trim().ToLowerInvariant() || word.Length == 0))
                problems.Add($"{definition.Intent}: verbs and targets must be lower case and trimmed (mapper keys)");
        }

        Assert.IsEmpty(problems, string.Join("\n", problems));
    }

    /// <summary>Help is the command catalog users read: a command they can type must be in it.</summary>
    [TestMethod]
    public void Every_shown_definition_has_help()
    {
        var missing = CommandRegistry.All
            .Where(d => !d.Hidden && d.Help.Count == 0)
            .Select(d => d.Intent.ToString())
            .ToList();

        Assert.IsEmpty(missing, "No help entry (add one, or mark Hidden with a reason): " + string.Join(", ", missing));
    }

    /// <summary>HelpEntries sorts by HelpOrder, so two entries with one key have no defined order.</summary>
    [TestMethod]
    public void Every_help_entry_has_its_own_order_key()
    {
        var all = CommandRegistry.All.SelectMany(d => d.Help).Concat(HostCommands.Help).ToList();

        var unset = all.Where(entry => entry.HelpOrder <= 0).Select(entry => entry.Command).ToList();
        var shared = all.GroupBy(entry => entry.HelpOrder)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(" / ", g.Select(entry => entry.Command))}")
            .ToList();

        Assert.IsEmpty(unset, "HelpOrder not set: " + string.Join(", ", unset));
        Assert.IsEmpty(shared, "HelpOrder used twice: " + string.Join("; ", shared));
        Assert.HasCount(all.Count, CommandRegistry.HelpEntries);
    }

    [TestMethod]
    public void Default_rules_are_new_objects_on_each_call()
    {
        var first = CommandRegistry.DefaultIntentRules();
        var second = CommandRegistry.DefaultIntentRules();

        Assert.HasCount(first.Count, second);
        Assert.IsFalse(ReferenceEquals(first[0], second[0]));
        Assert.IsFalse(ReferenceEquals(first[0].Actions, second[0].Actions));
        Assert.AreEqual(IntentType.Help, first[0].Intent);
    }
    // The main gate: the startup check finds nothing in the shipped definitions.
    [TestMethod]
    public void Validate_finds_no_problem()
    {
        var problems = CommandRegistry.Validate(CommandFront.GuardedIntents);

        Assert.IsEmpty(problems, string.Join("\n", problems));
    }

    // Each check finds its own problem, so the gate above cannot pass because a check is dead.
    [TestMethod]
    public void Validate_finds_each_kind_of_problem()
    {
        CommandInfo help = new() { HelpOrder = 1, Category = "Test", Command = "test", Description = "Test." };
        Func<CommandExecutionContext, CommandOutcome> run = _ => CommandOutcome.Succeeded;
        CommandDefinition[] definitions =
        [
            new(IntentType.CreateClass) { Run = run, LiteralPhrases = ["a"], Help = [help] },
            new(IntentType.CreateClass) { Run = run, LiteralPhrases = ["b"], Help = [help] },
            new(IntentType.ShowClass) { Run = run, LiteralPhrases = ["c"] },
            new(IntentType.ListClasses) { Run = run, Help = [help] },
            new(IntentType.ListClasses) { Run = run, Hidden = true },
            new(IntentType.DeleteClass) { Run = run, RecognisedByGuard = true, Help = [help] },
            new(IntentType.RenameClass) { Run = run, LiteralPhrases = ["d"], Help = [help] },
            new(IntentType.CreateService) { LiteralPhrases = ["e"], Help = [help] },
            new(IntentType.Unknown) { Run = run, Hidden = true },
        ];

        var problems = CommandRegistry.Validate(
            definitions,
            guardedIntents: [IntentType.RenameClass]);

        string[] expected =
        [
            "CreateClass has 2 command definitions; it must have one.",
            "ListClasses has 2 command definitions; it must have one.",
            "ShowClass has no help entry. Add one, or mark the definition Hidden.",
            "ListClasses has no recognition source: no literal phrase, no mapper row and no CommandFront guard.",
            "DeleteClass is marked RecognisedByGuard, but no CommandFront guard produces it.",
            "CreateService has a command definition but no Run (handler), so it would print 'not supported yet'.",
            "Unknown has a command definition; Unknown is not a command.",
            "A CommandFront guard produces RenameClass, but its definition is not marked RecognisedByGuard.",
        ];
        CollectionAssert.AreEquivalent(expected, problems.ToList(), string.Join("\n", problems));
    }

    // A Hidden definition needs neither help nor a recognition source.
    [TestMethod]
    public void Validate_lets_a_hidden_definition_have_no_help_and_no_recognition_source()
    {
        var problems = CommandRegistry.Validate(
            [new(IntentType.ShowClass) { Run = _ => CommandOutcome.Succeeded, Hidden = true }], guardedIntents: null);

        Assert.IsEmpty(problems, string.Join("\n", problems));
    }

    // A definition's Run gives its handler's outcome as it is: the handler says Failed,
    // NothingFound or Succeeded itself, with no flag on the context to read afterwards.
    [TestMethod]
    public void A_definitions_Run_returns_the_handlers_outcome()
    {
        var workspace = Path.Combine(Path.GetTempPath(), "registry-run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        try
        {
            CommandOutcome Run(IntentType intent, ParsedCommand command) =>
                CommandRegistry.Find(intent)!.Run!(new CommandExecutionContext
                {
                    RawInput = "test",
                    Command = command,
                    WorkspaceRoot = workspace,
                    ConfiguredRules = [],
                    CurrentProject = null,
                    SetLastCreatedProject = _ => { },
                });

            // No project name: refused, nothing created.
            var failed = Run(IntentType.CreateProject, new ParsedCommand { Intent = IntentType.CreateProject });
            // An empty workspace has no deleted classes: an empty but valid answer.
            var nothing = Run(IntentType.ListDeletedClasses, new ParsedCommand { Intent = IntentType.ListDeletedClasses });
            var succeeded = Run(IntentType.Help, new ParsedCommand { Intent = IntentType.Help });

            Assert.AreEqual(CommandOutcome.Failed, failed);
            Assert.AreEqual(CommandOutcome.NothingFound, nothing);
            Assert.AreEqual(CommandOutcome.Succeeded, succeeded);
            Assert.IsEmpty(Directory.GetFileSystemEntries(workspace));
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    // Every definition runs: the handler table is built from them.
    [TestMethod]
    public void Every_definition_is_supported_by_the_handler_table()
    {
        var unsupported = CommandRegistry.All
            .Where(d => d.Run is null || !CodeGenerationEngine.Service.CommandHandlingService.IsSupported(d.Intent))
            .Select(d => d.Intent.ToString())
            .ToList();

        Assert.IsEmpty(unsupported, "No Run, or not in the handler table: " + string.Join(", ", unsupported));
    }
}
