using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Models;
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
            .Where(d => d.LiteralPhrases.Count == 0 && d.VerbTargets is null && !d.RecognisedByGuard)
            .Select(d => d.Intent.ToString())
            .ToList();

        Assert.IsEmpty(unrecognised,
            "No literal phrase, no verb list and no guard: " + string.Join(", ", unrecognised));
    }

    /// <summary>Until CommandFront computes GuardedIntents from its guards, the two lists must agree.</summary>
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
}
