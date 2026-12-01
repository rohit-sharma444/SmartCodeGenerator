using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Property commands.</summary>
public static class PropertyCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateProperty)
        {
            VerbTargets = new(["add", "create"], ["property"], Priority: 100),
            RecognisedByGuard = true,
            TargetsClass = true,
            VerbatimExtraction = true,
        },
        new(IntentType.ListProperties)
        {
            VerbTargets = new(["list", "show"], ["properties"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.DeleteProperty)
        {
            VerbTargets = new(["delete", "remove"], ["property"], Priority: 100),
            TargetsClass = true,
            VerbatimExtraction = true,
        },
        // AI only: a CommandFront guard reads "rename property <old> to <new>"; the mapper has no row.
        new(IntentType.RenameProperty)
        {
            VerbTargets = new(["rename"], ["property"], Priority: 100) { AiOnly = true },
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.ChangePropertyType)
        {
            RecognisedByGuard = true,
            TargetsClass = true,
        },
    ];
}
