using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;
using System.Text.Json;

namespace CodeGenerationEngine.Core;

/// <summary>
/// 
/// </summary>
public static class ProjectManager
{
    private static readonly List<ProjectMetaData> _projects = [];

    private static string _workspaceRoot = string.Empty;

    public static ProjectMetaData? CurrentProject { get; set; }

    private static readonly string RegistryFile =
    Path.Combine(AppContext.BaseDirectory, "ProjectManager.dat");

    /// <summary>Where the registry is kept, beside the exe — for undo, which restores it.</summary>
    public static string RegistryPath => RegistryFile;

    public static void Register(ProjectMetaData project)
    {
        if (project == null || !project.Success)
            return;

        var existing = _projects.FirstOrDefault(x =>
            string.Equals(x.ProjectPath, project.ProjectPath,
                StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            existing.ProjectName = project.ProjectName;
            existing.ProjectPath = project.ProjectPath;
            existing.CsProjPath = project.CsProjPath;
            existing.Message = project.Message;
            existing.Success = project.Success;

            if (CurrentProject?.ProjectPath == existing.ProjectPath)
                CurrentProject = existing;

            // The same rule as a new project below: the first one registered with nothing
            // selected becomes the selection. Without it a project the registry file already
            // knew was never selected, so every start after the first selected nothing.
            CurrentProject ??= existing;
            return;
        }
        _projects.Add(project);
        CurrentProject ??= project;
    }

    public static IReadOnlyList<ProjectMetaData> Projects => _projects;

    public static bool Select(string projectName)
    {
        var project = _projects.FirstOrDefault(x =>
            string.Equals(x.ProjectName, projectName,
            StringComparison.OrdinalIgnoreCase));

        if (project == null)
            return false;

        CurrentProject = project;
        return true;
    }

    public static bool Select(int index)
    {
        if (index < 1 || index > _projects.Count)
            return false;

        CurrentProject = _projects[index - 1];
        return true;
    }

    public static void SaveProjects()
    {
        try
        {
            var json = JsonSerializer.Serialize(
                _projects,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                });

            File.WriteAllText(RegistryFile, json);
        }
        catch (Exception ex)
        {
            Output.Error($"Failed to save registry: {ex.Message}");
        }
    }

    public static void LoadProject()
    {
        try
        {
            if (!File.Exists(RegistryFile))
                return;

            var json = File.ReadAllText(RegistryFile);

            var projects = JsonSerializer.Deserialize<List<ProjectMetaData>>(json);

            if (projects == null)
                return;

            _projects.Clear();
            _projects.AddRange(projects);

            // Intentionally do NOT auto-select a current project here. Restoring
            // a stale selection from a previous session silently redirects saves
            // into an unexpected project. Selection must be an explicit user act.
        }
        catch (Exception ex)
        {
            Output.Error($"Failed to load registry: {ex.Message}");
        }
    }

    /// <summary>
    /// Drops the currently selected project when it lives outside the given
    /// workspace. A selection persisted from a previous session must not carry
    /// over and redirect saves out of the workspace the user is now working in.
    /// </summary>
    /// <summary>
    /// Drops registered projects that live outside the given workspace. The
    /// registry file (ProjectManager.dat) is global, so without this a project
    /// created in one workspace leaks into every other workspace's 'list
    /// projects' / 'use project' and can redirect file operations to a stale
    /// path.
    /// </summary>
    /// <summary>
    /// Reads the registry file back after an undo or a rollback rewrote it, leaving the list
    /// startup would show for this workspace: its registered projects, and the projects on disk.
    /// </summary>
    /// <remarks>
    /// Startup registers every <c>.csproj</c> under the workspace without saving the file, so
    /// reading the file alone loses them — with no file at all, every one. The selection is left
    /// alone: whoever reloads puts back the one it means to keep.
    /// </remarks>
    public static void ReloadWithin(string workspaceRoot)
    {
        if (File.Exists(RegistryFile))
            LoadProject();
        else
            _projects.Clear();

        RetainOnlyWithin(workspaceRoot);

        var current = CurrentProject;
        try
        {
            if (Directory.Exists(workspaceRoot))
                foreach (var csproj in Directory.GetFiles(workspaceRoot, "*.csproj", SearchOption.AllDirectories))
                    Register(new ProjectMetaData
                    {
                        Success = true,
                        ProjectPath = Path.GetDirectoryName(csproj) ?? workspaceRoot,
                        CsProjPath = csproj,
                        ProjectName = Path.GetFileNameWithoutExtension(csproj),
                        Message = "Loaded"
                    });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The registered ones are still there; a folder that cannot be read only hides its own.
        }
        finally
        {
            CurrentProject = current;
        }
    }

    public static void RetainOnlyWithin(string workspaceRoot)
    {
        // A relative path is inside whatever the current directory is, so it is in no workspace.
        _projects.RemoveAll(p =>
            !(Rooted(p.ProjectPath) && PathHelper.IsWithin(p.ProjectPath, workspaceRoot)) &&
            !(Rooted(p.CsProjPath) && PathHelper.IsWithin(p.CsProjPath, workspaceRoot)));

        ClearCurrentProjectIfOutside(workspaceRoot);
    }

    private static bool Rooted(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);

    public static void ClearCurrentProjectIfOutside(string workspaceRoot)
    {
        if (CurrentProject == null)
            return;

        if (!PathHelper.IsWithin(CurrentProject.ProjectPath, workspaceRoot) &&
            !PathHelper.IsWithin(CurrentProject.CsProjPath, workspaceRoot))
        {
            CurrentProject = null;
        }
    }

    public static CommandOutcome ListProjects()
    {
        if (!Projects.Any())
        {
            Output.Line("No projects found.");
            return CommandOutcome.NothingFound;
        }

        Output.Line("Available Projects:");
        Output.Line();

        for (int i = 0; i < Projects.Count; i++)
        {
            var project = Projects[i];

            if(string.IsNullOrWhiteSpace(project.ProjectName))
                continue;

            string projectName = !string.IsNullOrWhiteSpace(project.ProjectName)
                    ? project.ProjectName : Path.GetFileName(project.ProjectPath);

            Output.Line($"{projectName}");
        }
        return CommandOutcome.Succeeded;
    }

    public static IReadOnlyList<ProjectMetaData> GetProjects()
    {
        return [.. _projects
        .Where(p =>
                (!string.IsNullOrWhiteSpace(p.ProjectPath) &&
                (Directory.Exists(p.ProjectPath) ||
                 File.Exists(p.ProjectPath)))            ||
                (!string.IsNullOrWhiteSpace(p.CsProjPath) &&
                 File.Exists(p.CsProjPath)))
        .OrderBy(p => p.ProjectName)];
    }

    public static bool UseProject(string projectRef)
    {
        var value = (projectRef ?? string.Empty).Trim();
        bool success;

        if (int.TryParse(value, out var index))
            success = ProjectManager.Select(index);
        else
            success = ProjectManager.Select(value);

        if (!success)
        {
            Output.Warning("Project not found.");
            return false;
        }

        Output.Success($"Current project: " +
            $"{Path.GetFileNameWithoutExtension(ProjectManager.CurrentProject!.ProjectPath)}");

        return true;
    }

    public static bool ShowCurrentProject()
    {
        if (ProjectManager.CurrentProject == null)
        {
            Output.Warning("No project selected.");
            return false;
        }

        Output.Line(Path.GetFileNameWithoutExtension(ProjectManager.CurrentProject.ProjectPath));
        return true;
    }

    public static CommandOutcome ListClasses(string? workspaceRoot = null)
    {
        var project = ProjectManager.CurrentProject;

        // When a project is selected, list its classes. Otherwise fall back to
        // the whole workspace so "list classes" is still useful without first
        // running "use project X".
        string folder;
        string scopeLabel;

        if (project != null)
        {
            folder = ProjectFolderOf(project);
            scopeLabel = Path.GetFileNameWithoutExtension(project.ProjectPath);
        }
        else if (!string.IsNullOrWhiteSpace(workspaceRoot) && Directory.Exists(workspaceRoot))
        {
            folder = workspaceRoot;
            scopeLabel = "workspace";
        }
        else
        {
            Output.Warning("No project selected. Use 'use project <name>' first.");
            return CommandOutcome.Failed;
        }

        var classNames = ClassNamesIn(folder);

        if (classNames.Count == 0)
        {
            Output.Line("No classes found.");
            return CommandOutcome.NothingFound;
        }

        Output.Line();
        Output.Line($"Classes in {scopeLabel}");

        Output.Line("--------------------------------");

        foreach (var name in classNames)
        {
            Output.Line(name);
        }

        Output.Line();
        return CommandOutcome.Succeeded;
    }

    // Distinct, alphabetically ordered class (file) names under a folder,
    // excluding build output and deleted-class backups. Same-named files across
    // projects collapse to a single entry so the listing has no duplicates.
    //
    // Public because the chat page's project tree draws the same list this
    // command prints. Two enumerations of "the classes in a project" that could
    // disagree with each other would be worse than one that is merely awkward
    // to reach.
    //
    // A partial file named after its class - Customer.Validation.cs beside Customer.cs - is part of
    // that class, not a class called "Customer.Validation". It is listed only when there is no
    // Customer.cs, because then its own name is the only one the class can be reached by.
    public static IReadOnlyList<string> ClassNamesIn(string folder)
    {
        var names = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(x =>
                !x.Contains("\\bin\\") && !x.Contains("\\obj\\") &&
                !x.Contains("DeletedClasses", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var whole = names.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return names
            .Where(n => n.IndexOf('.') is var dot && (dot <= 0 || !whole.Contains(n[..dot])))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ProjectPath is normally the project directory, but persisted/registered
    // entries occasionally hold the .csproj file path - handle both.
    public static string ProjectFolderOf(ProjectMetaData project)
        => File.Exists(project.ProjectPath)
            ? Path.GetDirectoryName(project.ProjectPath)!
            : project.ProjectPath;

    // The classes of one project, as data. Nothing is printed: this is what
    // ListClassesForProject prints from, and what the chat page's tree draws,
    // so the two cannot fall out of step. An unreadable or missing project
    // folder yields nothing rather than throwing - a registry entry can outlive
    // the folder it names, and a tree is not the place to discover that.
    public static IReadOnlyList<string> ClassesOf(ProjectMetaData project)
    {
        var folder = ProjectFolderOf(project);

        return string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)
            ? []
            : ClassNamesIn(folder);
    }

    public static CommandOutcome ListClassesInProject(string projectName)
    {
        projectName = (projectName ?? string.Empty).Trim();

        var project = ProjectManager.Projects.FirstOrDefault(x =>
                      Path.GetFileNameWithoutExtension(
                      x.ProjectPath).Equals(projectName,
                      StringComparison.OrdinalIgnoreCase));

        if (project == null)
        {
            Output.Line($"Project '{projectName}' not found.");
            return CommandOutcome.Failed;
        }

        return ListClassesForProject(project);
    }

    private static CommandOutcome ListClassesForProject(ProjectMetaData project)
    {
        var projectFolder = ProjectFolderOf(project);

        if (string.IsNullOrWhiteSpace(projectFolder) || !Directory.Exists(projectFolder))
            return CommandOutcome.Failed;

        var classNames = ClassesOf(project);

        Output.Line();
        Output.Line($"Classes in {Path.GetFileNameWithoutExtension(project.ProjectPath)}");

        Output.Line("--------------------------------");

        foreach (var name in classNames)
        {
            Output.Line(name);
        }

        Output.Line();
        return classNames.Count == 0 ? CommandOutcome.NothingFound : CommandOutcome.Succeeded;
    }

    public static void InitializeExistingProjects()
    {
        try
        {
            _workspaceRoot = ResolveWorkspaceRoot();

            var projects = Directory.GetFiles(_workspaceRoot, "*.csproj",
                SearchOption.AllDirectories);

            foreach (var project in projects)
            {
                var projectDir = Path.GetDirectoryName(project);
                ProjectManager.Register(new ProjectMetaData
                {
                    Success = true,
                    ProjectPath = projectDir ?? Path.GetDirectoryName(_workspaceRoot) ?? _workspaceRoot,
                    CsProjPath = project,
                    ProjectName = Path.GetFileNameWithoutExtension(project),
                    Message = "Loaded"
                });
            }

            if (ProjectManager.CurrentProject != null)
            {
                Output.Line($"Current Project: " +
                    $"{Path.GetFileNameWithoutExtension(ProjectManager.CurrentProject.ProjectPath)}");
            }
        }
        catch (Exception ex)
        {
            Output.Warning($"Warning: Failed to initialize existing projects: {ex.Message}");
        }
    }

    private static string ResolveWorkspaceRoot()
    {
        var projectPath = Environment.GetEnvironmentVariable("PROJECTPATH");

        if (!string.IsNullOrWhiteSpace(projectPath))
        {
            try
            {
                return Path.GetFullPath(projectPath);
            }
            catch (Exception ex)
            {
                Output.Warning($"Warning: Invalid PROJECTPATH '{projectPath}': {ex.Message}");
            }
        }

        return Path.GetFullPath(Directory.GetCurrentDirectory());
    }

}