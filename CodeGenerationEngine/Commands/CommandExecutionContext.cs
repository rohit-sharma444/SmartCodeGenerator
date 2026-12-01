using CodeGenerationEngine.Models;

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
}
