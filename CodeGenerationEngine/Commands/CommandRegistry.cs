using CodeGenerationEngine.Models;
using CodeGenerationEngine.Service;

namespace CodeGenerationEngine.Commands;

/// <summary>
/// Every command definition, and the tables recognition builds from them: the literal table, the
/// NlpCommandMapper verb table, the IntentRepository built-in rules, the class-target intents and
/// the extractor's verbatim intents.
/// </summary>
/// <remarks>
/// The order of <see cref="All"/> is the order of the built-in rules, which intents.json keeps
/// (a missing rule is appended in this order). Keep the groups in this order.
/// </remarks>
public static class CommandRegistry
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        .. GeneralCommands.All,
        .. ProjectCommands.All,
        .. ClassCommands.All,
        .. PropertyCommands.All,
        .. MethodCommands.All,
        .. TypeCommands.All,
        .. AnalysisCommands.All,
        .. ValidationCommands.All,
        .. DocumentationCommands.All,
        .. LearningCommands.All,
    ];

    /// <summary>
    /// Every help entry: the definitions' and <see cref="HostCommands"/>', sorted by
    /// <see cref="CommandInfo.HelpOrder"/>. The keys are explicit so the order does not depend on
    /// which file or group an entry is declared in. CommandDictionary.Commands is a view of this.
    /// </summary>
    public static IReadOnlyList<CommandInfo> HelpEntries { get; } =
        [.. All.SelectMany(d => d.Help).Concat(HostCommands.Help).OrderBy(entry => entry.HelpOrder)];

    public static CommandDefinition? Find(IntentType intent) =>
        All.FirstOrDefault(definition => definition.Intent == intent);

    /// <summary>
    /// Whether <paramref name="intent"/> has a definition and a handler, so it can run. The batch
    /// command and the AI corpus offer only these intents.
    /// </summary>
    public static bool IsSupported(IntentType intent) =>
        Find(intent) is not null && CommandHandlingService.IsSupported(intent);

    /// <summary>Every exact phrase with its intent, in declared order.</summary>
    public static IReadOnlyList<(string Phrase, IntentType Intent)> LiteralPhrases { get; } =
        [.. All.SelectMany(d => d.LiteralPhrases.Select(phrase => (phrase, d.Intent)))];

    /// <summary>Every (verb, target) mapper row with its intent: AI-only pairs left out.</summary>
    public static IReadOnlyList<(string Verb, string Target, IntentType Intent)> VerbTargetTable { get; } =
        [.. All.Where(d => d.VerbTargets is not null)
            .SelectMany(d => d.VerbTargets!.Verbs.SelectMany(verb =>
                d.VerbTargets.MapperTargets.Select(target => (verb, target, d.Intent))))];

    /// <summary>
    /// The IntentRepository built-in rules, one per definition with verbs, in declared order. New
    /// objects on each call: the repository merges into them.
    /// </summary>
    public static List<IntentRule> DefaultIntentRules() =>
    [
        .. All.Where(d => d.VerbTargets is not null).Select(d => new IntentRule
        {
            Intent = d.Intent,
            Priority = d.VerbTargets!.Priority,
            Actions = [.. d.VerbTargets.Verbs],
            Targets = [.. d.VerbTargets.Targets],
            Keywords = [.. d.Keywords],
        })
    ];

    /// <summary>The intents that act on one class.</summary>
    public static IReadOnlySet<IntentType> ClassTargetIntents { get; } =
        All.Where(d => d.TargetsClass).Select(d => d.Intent).ToHashSet();

    /// <summary>The intents whose entities the extractor reads from the sentence as typed.</summary>
    public static IReadOnlySet<IntentType> VerbatimIntents { get; } =
        All.Where(d => d.VerbatimExtraction).Select(d => d.Intent).ToHashSet();

    /// <summary>
    /// The problems in the definitions, one sentence each; empty when there are none. The CLI
    /// prints each one at startup and goes on, and a test fails on any.
    /// </summary>
    /// <param name="guardedIntents">
    /// The intents the CommandFront guards produce. The guards live in NaturalLanguageBridge,
    /// which references this assembly, so the caller passes them. Null skips the guard checks.
    /// </param>
    public static IReadOnlyList<string> Validate(IReadOnlyCollection<IntentType>? guardedIntents = null) =>
        Validate(All, guardedIntents, CommandHandlingService.IsSupported);

    /// <summary>
    /// The checks behind <see cref="Validate(IReadOnlyCollection{IntentType}?)"/>, on any list of
    /// definitions, so a test can show each check finds its problem:
    /// <list type="bullet">
    /// <item>no intent has two definitions, and no definition is for Unknown;</item>
    /// <item>each definition's intent has a handler;</item>
    /// <item>each definition not marked Hidden has a help entry and a recognition source (a
    /// literal phrase, a mapper row or a CommandFront guard);</item>
    /// <item>each RecognisedByGuard intent is one a guard produces, and each intent a guard
    /// produces is marked RecognisedByGuard.</item>
    /// </list>
    /// </summary>
    internal static IReadOnlyList<string> Validate(
        IReadOnlyList<CommandDefinition> definitions,
        IReadOnlyCollection<IntentType>? guardedIntents,
        Func<IntentType, bool> hasHandler)
    {
        var problems = new List<string>();

        foreach (var duplicate in definitions.GroupBy(d => d.Intent).Where(g => g.Count() > 1))
            problems.Add($"{duplicate.Key} has {duplicate.Count()} command definitions; it must have one.");

        foreach (var definition in definitions)
        {
            var intent = definition.Intent;

            if (intent == IntentType.Unknown)
                problems.Add("Unknown has a command definition; Unknown is not a command.");

            if (!hasHandler(intent))
                problems.Add($"{intent} has a command definition but no handler, so it would print 'not supported yet'.");

            if (!definition.Hidden && definition.Help.Count == 0)
                problems.Add($"{intent} has no help entry. Add one, or mark the definition Hidden.");

            var recognised = definition.LiteralPhrases.Count > 0
                || definition.VerbTargets?.MapperTargets.Any() == true
                || definition.RecognisedByGuard;
            if (!definition.Hidden && !recognised)
                problems.Add($"{intent} has no recognition source: no literal phrase, no mapper row and no CommandFront guard.");

            if (guardedIntents is not null && definition.RecognisedByGuard && !guardedIntents.Contains(intent))
                problems.Add($"{intent} is marked RecognisedByGuard, but no CommandFront guard produces it.");
        }

        if (guardedIntents is not null)
        {
            foreach (var intent in guardedIntents.Distinct())
            {
                if (definitions.FirstOrDefault(d => d.Intent == intent) is { RecognisedByGuard: false })
                    problems.Add($"A CommandFront guard produces {intent}, but its definition is not marked RecognisedByGuard.");
            }
        }

        return problems;
    }
}
