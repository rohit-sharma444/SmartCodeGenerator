using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Service;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Bridge;

/// <summary>
/// Every intent a user can actually reach must have a command definition and a handler
/// (CommandRegistry.IsSupported). Recognition comes
/// from exactly three places — LiteralCommandTable, CommandFront's regex guards,
/// and NlpCommandMapper's table — and nothing checked that the definitions and
/// the handler table kept up with them. Deliberately NOT gated on IntentRepository: its rules do
/// not drive recognition, so gating there would demand handlers for intents no
/// user can type.
/// </summary>
[TestClass]
public sealed class ReachableIntentGateTests
{
    private static IEnumerable<IntentType> Reachable() =>
        LiteralCommandTable.Intents
            .Concat(CommandFront.GuardedIntents)
            .Concat(NlpCommandMapper.MappedIntents)
            .Distinct();

    [TestMethod]
    public void Every_reachable_intent_has_a_handler()
    {
        var missing = Reachable()
            .Where(i => !CommandHandlingService.IsSupported(i))
            .ToList();

        Assert.IsEmpty(missing,
            "Reachable intents with no handler would print 'not supported yet': "
            + string.Join(", ", missing));
    }

    // A reachable intent with no definition has no help, no preview and no place in the corpus.
    [TestMethod]
    public void Every_reachable_intent_has_a_definition()
    {
        var missing = Reachable()
            .Where(i => CommandRegistry.Find(i) is null)
            .ToList();

        Assert.IsEmpty(missing,
            "Reachable intents with no command definition: " + string.Join(", ", missing));
    }

    // The same two checks in the form the batch command and the AI corpus use.
    [TestMethod]
    public void Every_reachable_intent_is_supported_by_the_registry()
    {
        var missing = Reachable()
            .Where(i => !CommandRegistry.IsSupported(i))
            .ToList();

        Assert.IsEmpty(missing,
            "Reachable intents CommandRegistry.IsSupported refuses: " + string.Join(", ", missing));
    }

    // The built-in intent rules feed the AI corpus. A rule for an intent with no handler taught the
    // AI to offer a command that only prints "not supported yet".
    [TestMethod]
    public void Every_built_in_intent_rule_has_a_handler()
    {
        var defaults = CodeGenerationEngine.Core.IntentRepository.ReadFile(
            Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".json"), out _);

        Assert.IsNotEmpty(defaults);
        var missing = defaults.Select(r => r.Intent)
            .Where(i => !CommandRegistry.IsSupported(i))
            .ToList();

        Assert.IsEmpty(missing,
            "Built-in intent rules with no definition or no handler: " + string.Join(", ", missing));
    }

    // A source that returns an empty collection would make the gate above pass
    // vacuously, which is the one way this test can rot without failing.
    [TestMethod]
    public void Each_recognition_source_is_non_empty()
    {
        Assert.IsNotEmpty(LiteralCommandTable.Intents);
        Assert.IsNotEmpty(CommandFront.GuardedIntents);
        Assert.IsNotEmpty(NlpCommandMapper.MappedIntents);
    }

    [TestMethod]
    public void Reachable_set_contains_a_known_member_from_each_source()
    {
        CollectionAssert.Contains(LiteralCommandTable.Intents.ToList(), IntentType.Help);
        CollectionAssert.Contains(CommandFront.GuardedIntents.ToList(), IntentType.GenerateValidator);
        CollectionAssert.Contains(NlpCommandMapper.MappedIntents.ToList(), IntentType.CreateClass);
    }
}
