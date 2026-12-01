using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Project commands.</summary>
public static class ProjectCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.ListProjects)
        {
            VerbTargets = new(["list", "show", "display", "view"], ["project", "projects"], Priority: 90),
        },
        new(IntentType.UseProject)
        {
            VerbTargets = new(["use", "select", "switch", "open", "activate"], ["project"], Priority: 100),
            RecognisedByGuard = true,
        },
        new(IntentType.CurrentProject)
        {
            VerbTargets = new(["current", "active", "selected"], ["project"], Priority: 100),
        },
        new(IntentType.CreateProject)
        {
            VerbTargets = new(
                ["create", "new", "generate"],
                ["project", "console project", "webapi project", "class library", "worker service", "blazor project", "wpf project"],
                Priority: 100),
            RecognisedByGuard = true,
            VerbatimExtraction = true,
        },
        new(IntentType.ShowProject)
        {
            LiteralPhrases = ["show project"],
        },
    ];
}
