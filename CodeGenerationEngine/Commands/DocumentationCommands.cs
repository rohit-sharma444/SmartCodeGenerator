using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Documentation commands.</summary>
public static class DocumentationCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        // "design document" is in the rule but not the mapper: the mapper row for
        // "generate design document" belongs to GenerateDesignDocument.
        new(IntentType.GenerateDocumentation)
        {
            VerbTargets = new(["generate"], ["documentation", "design document", "project report"], Priority: 90)
            {
                AiOnlyTargets = ["design document"],
            },
        },
        new(IntentType.GenerateDesignDocument)
        {
            VerbTargets = new(["generate"], ["design document", "architecture document", "technical document"], Priority: 90),
        },
    ];
}
