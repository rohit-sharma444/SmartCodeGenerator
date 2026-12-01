using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Learning commands.</summary>
public static class LearningCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.ShowLearning)
        {
            LiteralPhrases = ["show learning", "list learning", "view learning"],
            Help =
            [
                new()
                {
                    HelpOrder = 720,
                    Category = "Learning",
                    Command = "show learning",
                    Description = "Lists learned command signatures and their confidence, then the phrasings to review: "
                                + "each line that was not understood, paired with the next command that worked. "
                                + "Writes that list to .codegen/phrase-candidates.tsv. Aliases: list learning, view learning.",
                    Example = "show learning"
                },
            ],
        },
        new(IntentType.ResetLearning)
        {
            LiteralPhrases = ["reset learning", "clear learning", "forget learning"],
            Help =
            [
                new()
                {
                    HelpOrder = 730,
                    Category = "Learning",
                    Command = "reset learning",
                    Description = "Clears the learned command memory and the phrasings kept for review. "
                                + "Aliases: clear learning, forget learning.",
                    Example = "reset learning"
                },
            ],
        },
    ];
}
