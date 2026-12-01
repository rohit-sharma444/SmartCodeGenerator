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
            Help =
            [
                // All three phrasings reach the same handler and write DesignDocument.md.
                new()
                {
                    HelpOrder = 690,
                    Category = "Documentation",
                    Command = "generate project report",
                    Description = "Generates a design document for the current project.",
                    Example = "generate project report"
                },
                new()
                {
                    HelpOrder = 710,
                    Category = "Documentation",
                    Command = "generate documentation",
                    Description = "Generates a design document for the current project.",
                    Example = "generate documentation"
                },
            ],
        },
        new(IntentType.GenerateDesignDocument)
        {
            VerbTargets = new(["generate"], ["design document", "architecture document", "technical document"], Priority: 90),
            Help =
            [
                new()
                {
                    HelpOrder = 700,
                    Category = "Documentation",
                    Command = "generate design document",
                    Description = "Generates a design document for the current project.",
                    Example = "generate design document"
                },
            ],
        },
    ];
}
