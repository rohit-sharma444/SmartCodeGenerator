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
        },
        new(IntentType.ResetLearning)
        {
            LiteralPhrases = ["reset learning", "clear learning", "forget learning"],
        },
    ];
}
