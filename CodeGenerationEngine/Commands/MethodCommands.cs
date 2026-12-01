using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Method commands.</summary>
public static class MethodCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateMethod)
        {
            VerbTargets = new(["add", "create", "generate"], ["method"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.ListMethods)
        {
            VerbTargets = new(["list", "show"], ["methods"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.DeleteMethod)
        {
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.RenameMethod)
        {
            RecognisedByGuard = true,
            TargetsClass = true,
        },
    ];
}
