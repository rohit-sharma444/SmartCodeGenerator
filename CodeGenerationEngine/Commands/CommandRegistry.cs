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
}
