using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Commands that belong to no group.</summary>
public static class GeneralCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        // The rule is AI only: "help" is a literal phrase, and a mapper row needs two words.
        new(IntentType.Help)
        {
            LiteralPhrases = ["help"],
            VerbTargets = new(["help"], ["help"], Priority: 100) { AiOnly = true },
        },
    ];
}
