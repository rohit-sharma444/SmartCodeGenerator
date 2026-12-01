using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Class commands.</summary>
public static class ClassCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateClass)
        {
            VerbTargets = new(["create", "add", "generate"], ["class"], Priority: 100),
            RecognisedByGuard = true,
        },
        // AI only: a CommandFront guard recognises inheritance; the mapper has no row for it.
        new(IntentType.ClassInherit)
        {
            VerbTargets = new(["inherit", "extend", "derive"], ["class"], Priority: 90) { AiOnly = true },
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.ShowClass)
        {
            VerbTargets = new(["show", "view", "display", "open"], ["class"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.ListClasses)
        {
            VerbTargets = new(["list", "show", "display"], ["classes"], Priority: 90),
        },
        // AI only: a CommandFront guard reads "list classes in <project>"; the mapper has no row.
        new(IntentType.ListClassesInProject)
        {
            VerbTargets = new(["list", "show", "display"], ["classes in"], Priority: 95) { AiOnly = true },
            RecognisedByGuard = true,
        },
        new(IntentType.DeleteClass)
        {
            VerbTargets = new(["delete", "remove"], ["class"], Priority: 100),
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.RestoreClass)
        {
            VerbTargets = new(["restore", "recover"], ["class"], Priority: 100),
            RecognisedByGuard = true,
        },
        new(IntentType.RestoreLastClass)
        {
            VerbTargets = new(["restore"], ["last class"], Priority: 100),
        },
        new(IntentType.ListDeletedClasses)
        {
            VerbTargets = new(["list", "show"], ["deleted classes"], Priority: 90),
        },
        new(IntentType.RenameClass)
        {
            VerbTargets = new(["rename"], ["class"], Priority: 100),
            RecognisedByGuard = true,
            TargetsClass = true,
        },
        new(IntentType.AddConstructor)
        {
            RecognisedByGuard = true,
        },
    ];
}
