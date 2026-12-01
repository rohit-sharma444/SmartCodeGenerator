using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;
using static CodeGenerationEngine.Commands.HandlerHelpers;

namespace CodeGenerationEngine.Commands;

/// <summary>Analysis commands.</summary>
public static class AnalysisCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.AnalyzeProject)
        {
            Run = HandleAnalyzeProject,
            Preview = CommandPreviews.Project,
            VerbTargets = new(["analyze"], ["project"], Priority: 90),
            Help =
            [
                new()
                {
                    HelpOrder = 660,
                    Category = "Analysis",
                    Command = "analyze project",
                    Description = "Analyzes the current project.",
                    Example = "analyze project"
                },
            ],
        },
        new(IntentType.AnalyzeClass)
        {
            Run = HandleAnalyzeClass,
            Preview = CommandPreviews.Class,
            VerbTargets = new(["analyze"], ["class"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 670,
                    Category = "Analysis",
                    Command = "analyze class <class name>",
                    Description = "Analyzes a specific class.",
                    Example = "analyze class Employee"
                },
            ],
        },
    ];

    // ----- Handlers -------------------------------------------------------

    private static CommandOutcome HandleAnalyzeClass(CommandExecutionContext ctx) =>
        Print(AnalyzeClassCommand.Execute(ctx.Command, ctx.WorkspaceRoot));

    private static CommandOutcome HandleAnalyzeProject(CommandExecutionContext ctx) =>
        Print(AnalyzeProjectCommand.Execute(ctx.Command, ctx.WorkspaceRoot));
}
