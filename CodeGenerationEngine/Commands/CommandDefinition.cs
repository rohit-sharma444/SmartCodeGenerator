using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;

namespace CodeGenerationEngine.Commands;

/// <summary>
/// The verbs and targets of one command. They feed two consumers: the NlpCommandMapper table
/// (every verb x target pair is a row) and the IntentRepository built-in rule (one rule that holds
/// the verbs as actions and the targets as targets, used only by the AI corpus).
/// </summary>
/// <param name="Verbs">The verbs, in the order the built-in rule keeps them.</param>
/// <param name="Targets">The targets, in the order the built-in rule keeps them.</param>
/// <param name="Priority">The built-in rule's priority. The mapper does not use it.</param>
public sealed record VerbTargets(IReadOnlyList<string> Verbs, IReadOnlyList<string> Targets, int Priority)
{
    /// <summary>
    /// AI only: the pairs become a built-in rule but no mapper row. Used where a CommandFront guard
    /// or the literal table recognises the command, and a mapper row would take phrases the guard
    /// reads differently.
    /// </summary>
    public bool AiOnly { get; init; }

    /// <summary>
    /// Targets the built-in rule holds but the mapper does not, because another command's mapper
    /// row owns that phrase. Each must also be in <see cref="Targets"/>.
    /// </summary>
    public IReadOnlyList<string> AiOnlyTargets { get; init; } = [];

    /// <summary>The targets that become mapper rows.</summary>
    public IEnumerable<string> MapperTargets =>
        AiOnly ? [] : Targets.Where(target => !AiOnlyTargets.Contains(target, StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// Everything about one command that recognition reads, in one place
/// (docs/superpowers/specs/2026-12-01-command-registry-design.md). Declared in the group files
/// beside this one and collected by <see cref="CommandRegistry"/>.
/// </summary>
public sealed record CommandDefinition(IntentType Intent)
{
    /// <summary>
    /// Runs the command. CommandHandlingService builds its handler table from this; a definition
    /// without it fails <see cref="CommandRegistry.Validate(IReadOnlyCollection{IntentType}?)"/>.
    /// </summary>
    public Func<CommandExecutionContext, CommandResult>? Run { get; init; }

    /// <summary>
    /// Migration adapter: a handler that says only whether it did not fail, read as
    /// CommandHandlingService.Run has always read it - false is <see cref="CommandOutcome.Failed"/>,
    /// true after <see cref="CommandExecutionContext.NothingFound"/> (or a nothing-found
    /// <see cref="CommandExecutionContext.Report"/>) is <see cref="CommandOutcome.NothingFound"/>,
    /// and any other true is <see cref="CommandOutcome.Succeeded"/>. The blocks are empty.
    /// </summary>
    public static Func<CommandExecutionContext, CommandResult> FromBool(Func<CommandExecutionContext, bool> handler) =>
        context =>
        {
            var outcome = !handler(context) ? CommandOutcome.Failed
                : context.FoundNothing ? CommandOutcome.NothingFound
                : CommandOutcome.Succeeded;
            return new CommandResult(outcome, []);
        };

    /// <summary>Exact phrases (trimmed, any case) that resolve to this intent before the NLP path.</summary>
    public IReadOnlyList<string> LiteralPhrases { get; init; } = [];

    /// <summary>The verb list for the mapper and the built-in rule, or null when there is none.</summary>
    public VerbTargets? VerbTargets { get; init; }

    /// <summary>Extra phrases for the built-in rule. Needs <see cref="VerbTargets"/>.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>Acts on one class: the "Using the current class" note is shown for it.</summary>
    public bool TargetsClass { get; init; }

    /// <summary>The extractor reads the sentence as typed (trimmed, spaces collapsed), not normalised.</summary>
    public bool VerbatimExtraction { get; init; }

    /// <summary>A CommandFront guard produces this intent.</summary>
    public bool RecognisedByGuard { get; init; }

    /// <summary>
    /// The help entries for this command, usually one. Some commands have more, such as one per
    /// form of the command. Each entry has a <see cref="CommandInfo.HelpOrder"/>.
    /// </summary>
    public IReadOnlyList<CommandInfo> Help { get; init; } = [];

    /// <summary>Not shown in help: the only kind of definition allowed to have no help entry.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// The text the batch review list shows after the intent's name, such as the class name, or
    /// null when the intent's name alone says enough. An empty text also shows the name alone.
    /// </summary>
    public Func<ParsedCommand, string>? Preview { get; init; }
}
