using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Factory;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using CodeGenerationEngine.Service;

namespace CodeGenerationEngine.Commands;

/// <summary>Project commands.</summary>
public static class ProjectCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.ListProjects)
        {
            Run = CommandDefinition.FromBool(ctx => ctx.Report(ProjectManager.ListProjects())),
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
            Run = CommandDefinition.FromBool(ctx => ProjectManager.UseProject(ctx.Command.ProjectName)),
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
            Run = CommandDefinition.FromBool(_ => ProjectManager.ShowCurrentProject()),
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
            Run = CommandDefinition.FromBool(HandleCreateProject),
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
            Run = CommandDefinition.FromBool(_ => ProjectManager.ShowCurrentProject()),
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

    // ----- Handlers -------------------------------------------------------

    private static bool HandleCreateProject(CommandExecutionContext ctx)
    {
        var command = ctx.Command;

        // No name used to make a project called NewProject, which nobody asked for - and a name the
        // parser could not read (a quoted one, once) made it too, without a word.
        if (string.IsNullOrWhiteSpace(command.ProjectName))
        {
            Output.Line(
                "A project name is required, e.g. create console project EmployeeManagement");
            return false;
        }

        string projectName = command.ProjectName;

        var projectReq = new ProjectRequest
        {
            ProjectName = projectName,
            // A relative folder is under the workspace, resolved once here: passed on as typed,
            // `dotnet new -o` ran inside it and nested it twice, and the registry kept a relative
            // path that counted as inside whatever the current directory was.
            OutputFolder = string.IsNullOrWhiteSpace(command.OutputFolder)
                ? Path.Combine(ctx.WorkspaceRoot, projectName)
                : Path.GetFullPath(Path.Combine(ctx.WorkspaceRoot, command.OutputFolder)),
            ProjectType = command.ProjectType ?? DotNetProjectType.Console,
            Framework = string.IsNullOrWhiteSpace(command.Framework) ? "net10.0" : command.Framework
        };

        // Said only when one is really created: an existing project printed "Creating project..."
        // and then "Existing project loaded".
        if (ExistingProjectFile(projectReq, ctx.WorkspaceRoot) == null)
            Output.Line(
                $"Creating project '{projectReq.ProjectName}' of type '{projectReq.ProjectType}' " +
                $"in '{projectReq.OutputFolder}' targeting '{projectReq.Framework}'...");

        var projResult = LoadOrCreateProject(projectReq, ctx.WorkspaceRoot);
        ProjectManager.Register(projResult);
        ctx.CurrentProject = projResult;
        ctx.SetLastCreatedProject?.Invoke(projResult); // persist for later saves
        Output.Line(projResult.Message);
        return true;
    }

    private static string? ExistingProjectFile(ProjectRequest request, string workspaceRoot) =>
        Directory.GetFiles(workspaceRoot, $"{request.ProjectName}.csproj", SearchOption.AllDirectories)
            .FirstOrDefault();

    // FIX #8: Correct path handling - store .csproj path and directory separately
    private static ProjectMetaData LoadOrCreateProject(ProjectRequest request, string workspaceRoot)
    {
        var existingProject = ExistingProjectFile(request, workspaceRoot);

        if (existingProject != null)
        {
            var projectDir = Path.GetDirectoryName(existingProject);
            return new ProjectMetaData
            {
                Success = true,
                ProjectPath = projectDir ?? Path.GetDirectoryName(workspaceRoot) ?? workspaceRoot,
                CsProjPath = existingProject,
                ProjectName = Path.GetFileNameWithoutExtension(existingProject),
                Message = $"Project '{Path.GetFileNameWithoutExtension(existingProject)}' already exists ({existingProject}); "
                    + "nothing was created, and it is now the current project."
            };
        }

        return DotNetProjectFactory.CreateProject(request);
    }
}
