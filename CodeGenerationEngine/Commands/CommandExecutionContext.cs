using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;

namespace CodeGenerationEngine.Commands;

/// <summary>
/// Immutable bundle of everything a single command needs to execute.
/// Replaces the previous mutable static <c>_workspaceRoot</c> field so
/// the handler is free of hidden, non-thread-safe state. CommandHandlingService makes one per
/// command and passes it to the command definition's <see cref="CommandDefinition.Run"/>.
/// </summary>
public sealed class CommandExecutionContext
{
    public required string RawInput { get; init; }
    public required ParsedCommand Command { get; init; }
    public required string WorkspaceRoot { get; init; }
    public required IReadOnlyList<PropertyRule> ConfiguredRules { get; init; }

    // Project state is mutated through these so the caller's `ref`
    // parameter and persistence callback stay in sync.
    public required ProjectMetaData? CurrentProject { get; set; }
    public required Action<ProjectMetaData?> SetLastCreatedProject { get; init; }

    /// <summary>
    /// Set by a handler whose answer is empty but valid - <c>No properties found</c> and the
    /// like. The handler still returns true: the command did not fail.
    /// </summary>
    public bool FoundNothing { get; private set; }

    /// <summary>Marks the answer as nothing found, and returns true (not a failure).</summary>
    public bool NothingFound()
    {
        FoundNothing = true;
        return true;
    }

    /// <summary>
    /// For a handler that already has an outcome: records nothing found, and returns whether
    /// the command did not fail.
    /// </summary>
    public bool Report(CommandOutcome outcome)
    {
        if (outcome == CommandOutcome.NothingFound)
            FoundNothing = true;
        return outcome != CommandOutcome.Failed;
    }
}
