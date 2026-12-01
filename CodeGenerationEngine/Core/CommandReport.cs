using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;

namespace CodeGenerationEngine.Core;

/// <summary>
/// What a command that answers in text produced: the text to print, and how the command turned
/// out. Printing the text alone left the handler no way to tell a report from a refusal, so it
/// returned success either way.
/// </summary>
/// <remarks>
/// A factory for <see cref="CommandResult"/>: <see cref="ToResult"/> is the same answer as blocks.
/// </remarks>
public readonly record struct CommandReport(CommandOutcome Outcome, string Text)
{
    /// <summary>Whether the command did not fail. Nothing found is not a failure.</summary>
    public bool Ok => Outcome != CommandOutcome.Failed;

    public static CommandReport Done(string text) => new(CommandOutcome.Succeeded, text);

    public static CommandReport NothingFound(string text) => new(CommandOutcome.NothingFound, text);

    public static CommandReport Failed(string text) => new(CommandOutcome.Failed, text);

    /// <summary>
    /// The report as a result: its text in the role it is printed in - a warning when the command
    /// failed, plain otherwise.
    /// </summary>
    public CommandResult ToResult() =>
        new(Outcome, [new MessageBlock(Ok ? OutputRole.Plain : OutputRole.Warning, Text)]);
}
