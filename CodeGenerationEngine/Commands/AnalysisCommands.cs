using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Factory;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using CodeGenerationEngine.Service;
using static CodeGenerationEngine.Commands.HandlerHelpers;

namespace CodeGenerationEngine.Commands;

/// <summary>Analysis commands.</summary>
public static class AnalysisCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.AnalyzeProject)
        {
            Run = CommandDefinition.FromBool(HandleAnalyzeProject),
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
            Run = CommandDefinition.FromBool(HandleAnalyzeClass),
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

    private static bool HandleAnalyzeClass(CommandExecutionContext ctx) =>
        Print(ctx, AnalyzeClassCommand.Execute(ctx.Command, ctx.WorkspaceRoot));

    private static bool HandleAnalyzeProject(CommandExecutionContext ctx) =>
        Print(ctx, AnalyzeProjectCommand.Execute(ctx.Command, ctx.WorkspaceRoot));
}
