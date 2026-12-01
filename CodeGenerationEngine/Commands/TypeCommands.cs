using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Interface and enum commands.</summary>
public static class TypeCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateInterface)
        {
            VerbTargets = new(["create", "generate"], ["interface"], Priority: 100),
            RecognisedByGuard = true,
        },
        new(IntentType.CreateEnum)
        {
            RecognisedByGuard = true,
        },
        new(IntentType.AddEnumValue)
        {
            RecognisedByGuard = true,
        },
        new(IntentType.RemoveEnumValue)
        {
            RecognisedByGuard = true,
        },
    ];
}
