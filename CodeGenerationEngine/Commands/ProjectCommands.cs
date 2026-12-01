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
            Help =
            [
                new()
                {
                    HelpOrder = 40,
                    Category = "Projects",
                    Command = "list projects",
                    Description = "Lists all available projects.",
                    Example = "list projects"
                },
            ],
        },
        new(IntentType.UseProject)
        {
            Preview = CommandPreviews.Project,
            VerbTargets = new(["use", "select", "switch", "open", "activate"], ["project"], Priority: 100),
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 30,
                    Category = "Projects",
                    Command = "use project",
                    Description = "Switches the active project.",
                    Example = "use project EmployeeManagement"
                },
            ],
        },
        new(IntentType.CurrentProject)
        {
            VerbTargets = new(["current", "active", "selected"], ["project"], Priority: 100),
            Help =
            [
                new()
                {
                    HelpOrder = 20,
                    Category = "Projects",
                    Command = "current project",
                    Description = "Shows the currently selected project.",
                    Example = "current project"
                },
            ],
        },
        new(IntentType.CreateProject)
        {
            Preview = CommandPreviews.Project,
            VerbTargets = new(
                ["create", "new", "generate"],
                ["project", "console project", "webapi project", "class library", "worker service", "blazor project", "wpf project"],
                Priority: 100),
            RecognisedByGuard = true,
            VerbatimExtraction = true,
            Help =
            [
                new()
                {
                    HelpOrder = 10,
                    Category = "Projects",
                    Command = "create project",
                    Description = "Creates a new project: a console project on net10.0 unless you say otherwise. "
                                + "It needs a name - a bare 'create project' is refused. Add a type (console, "
                                + "classlib, webapi, blazor, blazorwasm, wpf, winforms, worker, mvc), a "
                                + "framework such as net8.0, and in '<folder>' to put it somewhere other than "
                                + "a folder of its own name in the workspace.",
                    Example = "create project EmployeeManagement"
                },
                new()
                {
                    HelpOrder = 60,
                    Category = "Projects",
                    Command = "create console project",
                    Description = "Creates a new console project.",
                    Example = "create console project EmployeeManagement"
                },
                new()
                {
                    HelpOrder = 70,
                    Category = "Projects",
                    Command = "create class library",
                    Description = "Creates a new class library.",
                    Example = "create class library EmployeeManagement"
                },
                new()
                {
                    HelpOrder = 80,
                    Category = "Projects",
                    Command = "create webapi project",
                    Description = "Creates a new Web API project.",
                    Example = "create webapi project EmployeeManagement"
                },
                new()
                {
                    HelpOrder = 90,
                    Category = "Projects",
                    Command = "create blazor project",
                    Description = "Creates a new Blazor project.",
                    Example = "create blazor project EmployeeManagement"
                },
                new()
                {
                    HelpOrder = 100,
                    Category = "Projects",
                    Command = "create worker service",
                    Description = "Creates a new Worker Service project.",
                    Example = "create worker service BackgroundJobs"
                },
                new()
                {
                    HelpOrder = 110,
                    Category = "Projects",
                    Command = "create wpf project",
                    Description = "Creates a new WPF project.",
                    Example = "create wpf project EmployeeManagement"
                },
            ],
        },
        new(IntentType.ShowProject)
        {
            LiteralPhrases = ["show project"],
            Help =
            [
                new()
                {
                    HelpOrder = 50,
                    Category = "Projects",
                    Command = "show project",
                    Description = "Shows the currently selected project (same as 'current project').",
                    Example = "show project"
                },
            ],
        },
    ];
}
