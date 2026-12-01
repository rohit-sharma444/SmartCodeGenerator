using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Validation commands.</summary>
public static class ValidationCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        // AI only: the literal phrases recognise it; the mapper has no "validate project" row.
        new(IntentType.ValidateProject)
        {
            LiteralPhrases = ["validate project", "check project", "compile project"],
            VerbTargets = new(["validate"], ["project"], Priority: 90) { AiOnly = true },
        },
        new(IntentType.AddValidation)
        {
            LiteralPhrases = ["add validation"],
            RecognisedByGuard = true,
            TargetsClass = true,
            VerbatimExtraction = true,
        },
        new(IntentType.ShowValidation)
        {
            LiteralPhrases = ["show validation", "list validation", "view validation"],
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.RemoveValidation)
        {
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.AddBusinessValidation)
        {
            LiteralPhrases = ["add business validation"],
            RecognisedByGuard = true,
            TargetsClass = true,
            VerbatimExtraction = true,
        },
        new(IntentType.ShowBusinessValidation)
        {
            LiteralPhrases = ["show business validation", "list business validation", "view business validation"],
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.RemoveBusinessValidation)
        {
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.GenerateValidator)
        {
            RecognisedByGuard = true,
            TargetsClass = true,
        },
    ];
}
