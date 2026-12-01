using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Analysis commands.</summary>
public static class AnalysisCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.AnalyzeProject)
        {
            VerbTargets = new(["analyze"], ["project"], Priority: 90),
        },
        new(IntentType.AnalyzeClass)
        {
            VerbTargets = new(["analyze"], ["class"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
        },
    ];
}
