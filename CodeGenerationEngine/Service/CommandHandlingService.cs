using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Factory;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;

namespace CodeGenerationEngine.Service;

/// <summary>
/// Centralized command handler for handling user input commands, generating code, and managing projects.
/// </summary>
public static class CommandHandlingService
{
    /// <summary>
    /// Immutable bundle of everything a single command needs to execute.
    /// Replaces the previous mutable static <c>_workspaceRoot</c> field so
    /// the handler is free of hidden, non-thread-safe state.
    /// </summary>
    private sealed class CommandExecutionContext
    {
        public required string RawInput { get; init; }
        public required ParsedCommand Command { get; init; }
        public required string WorkspaceRoot { get; init; }
        public required IReadOnlyList<PropertyRule> ConfiguredRules { get; init; }

        // Project state is mutated through these so the caller's `ref`
        // parameter and persistence callback stay in sync.
        public required ProjectMetaData? CurrentProject { get; set; }
        public required Action<ProjectMetaData?> SetLastCreatedProject { get; init; }

        /// <summary>
        /// Set by a handler whose answer is empty but valid - <c>No properties found</c> and the
        /// like. The handler still returns true: the command did not fail.
        /// </summary>
        public bool FoundNothing { get; private set; }

        /// <summary>Marks the answer as nothing found, and returns true (not a failure).</summary>
        public bool NothingFound()
        {
            FoundNothing = true;
            return true;
        }

        /// <summary>
        /// For a handler that already has an outcome: records nothing found, and returns whether
        /// the command did not fail.
        /// </summary>
        public bool Report(CommandOutcome outcome)
        {
            if (outcome == CommandOutcome.NothingFound)
                FoundNothing = true;
            return outcome != CommandOutcome.Failed;
        }
    }

    /// <summary>
    /// Executes an already-parsed command and says whether it did not fail - nothing found counts
    /// as not failing (<see cref="CommandResult.Ok"/>). See <see cref="Run"/>.
    /// </summary>
    public static bool Execute(
        ParsedCommand command,
        ref ProjectMetaData? currentProject,
        List<PropertyRule> configuredRules,
        string workspaceRoot,
        Action<ProjectMetaData?> setLastCreatedProject)
        => Run(command, ref currentProject, configuredRules, workspaceRoot, setLastCreatedProject).Ok;

    /// <summary>
    /// Executes an already-parsed command. This is the seam: the bridge is the
    /// producer of <see cref="ParsedCommand"/>; CodeGenerationEngine only executes.
    /// </summary>
    /// <remarks>
    /// The output still goes to the console as it is written; the result's blocks are empty until
    /// the hosts render from them.
    /// </remarks>
    public static CommandResult Run(
        ParsedCommand command,
        ref ProjectMetaData? currentProject,
        List<PropertyRule> configuredRules,
        string workspaceRoot,
        Action<ProjectMetaData?> setLastCreatedProject)
    {
        var context = new CommandExecutionContext
        {
            RawInput = command.OriginalSentence,
            Command = command,
            WorkspaceRoot = workspaceRoot,
            ConfiguredRules = configuredRules,
            CurrentProject = currentProject,
            SetLastCreatedProject = setLastCreatedProject
        };

        // The line did not name the class; say which one the command acts on, before any
        // "not found" that would otherwise name a class the user never typed on this line.
        if (command.ClassFromSession && !string.IsNullOrWhiteSpace(command.ClassName)
            && ClassTargetIntents.Contains(command.Intent))
            Output.Detail($"Using the current class '{command.ClassName}'.");

        var outcome = !Dispatch(context) ? CommandOutcome.Failed
            : context.FoundNothing ? CommandOutcome.NothingFound
            : CommandOutcome.Succeeded;

        // Feed the outcome back to the learning layer.
        LearningCoordinator.RecordOutcome(command.OriginalSentence, command.Intent, outcome, command);

        // Propagate any project change made by a handler back to the caller.
        currentProject = context.CurrentProject;
        return new CommandResult(outcome, []);
    }

    /// <summary>
    /// The intents that act on one class. The parser fills the session's class into every command
    /// that names none, create project included, so the note is kept to these.
    /// </summary>
    private static readonly HashSet<IntentType> ClassTargetIntents =
    [
        IntentType.CreateProperty, IntentType.DeleteProperty, IntentType.RenameProperty,
        IntentType.ChangePropertyType, IntentType.ListProperties,
        IntentType.CreateMethod, IntentType.DeleteMethod, IntentType.RenameMethod, IntentType.ListMethods,
        IntentType.ShowClass, IntentType.AnalyzeClass, IntentType.DeleteClass, IntentType.RenameClass,
        IntentType.ClassInherit,
        IntentType.AddValidation, IntentType.ShowValidation, IntentType.RemoveValidation,
        IntentType.AddBusinessValidation, IntentType.ShowBusinessValidation,
        IntentType.RemoveBusinessValidation, IntentType.GenerateValidator,
    ];

    /// <summary>
    /// Maps each intent to its handler. A dictionary keeps registration flat and
    /// makes the supported-intent surface obvious, instead of a 200-line switch.
    /// </summary>
    private static readonly IReadOnlyDictionary<IntentType, Func<CommandExecutionContext, bool>> Handlers =
        new Dictionary<IntentType, Func<CommandExecutionContext, bool>>
        {
            [IntentType.Unknown] = HandleUnknown,
            [IntentType.GenerateDocumentation] = HandleGenerateDocument,
            [IntentType.GenerateDesignDocument] = HandleGenerateDocument,
            [IntentType.AnalyzeClass] = HandleAnalyzeClass,
            [IntentType.AnalyzeProject] = HandleAnalyzeProject,
            [IntentType.ListClasses] = ctx => ctx.Report(ProjectManager.ListClasses(ctx.WorkspaceRoot)),
            [IntentType.ShowLearning] = ctx => ctx.Report(HandleShowLearning()),
            [IntentType.ResetLearning] = _ => HandleResetLearning(),
            [IntentType.ListClassesInProject] = ctx => ctx.Report(ProjectManager.ListClassesInProject(ctx.Command.ProjectName)),
            [IntentType.Help] = HandleHelp,
            [IntentType.ShowProject] = _ => ProjectManager.ShowCurrentProject(),
            [IntentType.CurrentProject] = _ => ProjectManager.ShowCurrentProject(),
            [IntentType.CreateProject] = HandleCreateProject,
            [IntentType.UseProject] = ctx => ProjectManager.UseProject(ctx.Command.ProjectName),
            [IntentType.ListProjects] = ctx => ctx.Report(ProjectManager.ListProjects()),
            [IntentType.CreateClass] = HandleCreateClass,
            [IntentType.ShowClass] = HandleShowClass,
            [IntentType.RenameClass] = HandleRenameClass,
            [IntentType.DeleteClass] = HandleDeleteClass,
            [IntentType.RestoreClass] = HandleRestoreClass,
            [IntentType.RestoreLastClass] = HandleRestoreLastClass,
            [IntentType.ClassInherit] = HandleClassInherit,
            [IntentType.ListDeletedClasses] = HandleListDeletedClasses,
            [IntentType.CreateMethod] = HandleCreateMethod,
            [IntentType.ListMethods] = HandleListMethods,
            [IntentType.DeleteMethod] = HandleDeleteMethod,
            [IntentType.RenameMethod] = HandleRenameMethod,
            [IntentType.AddValidation] = HandleAddValidation,
            [IntentType.ShowValidation] = HandleShowValidation,
            [IntentType.RemoveValidation] = ctx => RemoveRules(ctx, ValidationCategory.Data, "validation"),
            [IntentType.RemoveBusinessValidation] = ctx => RemoveRules(ctx, ValidationCategory.Business, "business validation"),
            [IntentType.AddBusinessValidation] = HandleAddBusinessValidation,
            [IntentType.ShowBusinessValidation] = HandleShowBusinessValidation,
            [IntentType.GenerateValidator] = HandleGenerateValidator,
            [IntentType.CreateInterface] = HandleCreateInterface,
            [IntentType.CreateEnum] = HandleCreateEnum,
            [IntentType.AddEnumValue] = HandleAddEnumValue,
            [IntentType.RemoveEnumValue] = HandleRemoveEnumValue,
            [IntentType.AddConstructor] = HandleAddConstructor,
            [IntentType.ListProperties] = HandleListProperties,
            [IntentType.CreateProperty] = HandleCreateProperty,
            [IntentType.DeleteProperty] = HandleDeleteProperty,
            [IntentType.RenameProperty] = HandleRenameProperty,
            [IntentType.ChangePropertyType] = HandleChangePropertyType,
            [IntentType.ValidateProject] = HandleValidateProject,
            [IntentType.CompileProject] = HandleValidateProject
        };

    /// <summary>
    /// Whether <paramref name="intent"/> has a handler and can therefore actually
    /// run. Callers that preview commands before executing them — the batch
    /// command — use this to avoid offering an intent that would only print
    /// "not supported yet".
    /// </summary>
    public static bool IsSupported(IntentType intent) => Handlers.ContainsKey(intent);

    private static bool Dispatch(CommandExecutionContext context)
    {
        if (Handlers.TryGetValue(context.Command.Intent, out var handler))
            return handler(context);

        Output.Line($"Intent '{context.Command.Intent}' is not supported yet.");

        // Nothing ran, so this is a failure. Reporting success here would let the
        // batch command count an unexecuted action as applied and skip its rollback.
        return false;
    }

    // ----- Handlers -------------------------------------------------------

    private static bool HandleUnknown(CommandExecutionContext ctx)
    {
        // Report failure but stay silent: the CLI front-end owns the single
        // user-facing "Command not recognized / did you mean" message for
        // unrecognized input, keyed on PipelineOutcome.Recognized. Printing here
        // too produced two messages for the same unknown command.
        return false;
    }

    // Shared by GenerateDocumentation and GenerateDesignDocument (identical behavior).
    private static bool HandleGenerateDocument(CommandExecutionContext ctx) =>
        Print(ctx, DesignDocumentGenerator.Generate(ctx.Command, ctx.WorkspaceRoot));

    private static bool HandleAnalyzeClass(CommandExecutionContext ctx) =>
        Print(ctx, AnalyzeClassCommand.Execute(ctx.Command, ctx.WorkspaceRoot));

    private static bool HandleAnalyzeProject(CommandExecutionContext ctx) =>
        Print(ctx, AnalyzeProjectCommand.Execute(ctx.Command, ctx.WorkspaceRoot));

    // A failure is a failure to the caller too: a batch rolls back on it and learning does not
    // reinforce the reading that produced it.
    private static bool Print(CommandExecutionContext ctx, CommandReport report)
    {
        if (report.Ok)
            Output.Line(report.Text);
        else
            Output.Warning(report.Text);
        return ctx.Report(report.Outcome);
    }

    /// <summary>
    /// The overview, not the full catalog.
    /// </summary>
    /// <remarks>
    /// The CLI intercepts a typed <c>help</c> before the pipeline reaches here, so this path is
    /// what an intent-recognized phrasing ("show me the commands") lands on. It shows the same
    /// thing typing <c>help</c> does — a user who asked the same question two ways should not get
    /// two different answers. <c>help all</c> is the way to the complete list.
    /// </remarks>
    private static bool HandleHelp(CommandExecutionContext ctx)
    {
        Output.Line(CommandDictionary.GetOverview());
        return true;
    }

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

    private static bool HandleCreateClass(CommandExecutionContext ctx)
    {
        var command = ctx.Command;

        if (!ClassValidator.IsValidClassName(command.ClassName))
        {
            Output.Error("Error: Could not determine a valid class name from input.");
            return false;
        }

        // A kind and modifier C# does not allow together, or a base the kind cannot have: refused
        // before anything is generated, so nothing is written.
        if ((KindRefusal(command) ?? RecordBaseRefusal(ctx)) is { } kindError)
        {
            Output.Error(kindError);
            return false;
        }

        var classDef = new ClassDefinition
        {
            Name = command.ClassName ?? string.Empty,
            Properties = command.Properties?.ToList() ?? new List<PropertyDefinition>(),
            Methods = command.Methods?.ToList() ?? new List<MethodDefinition>()
        };

        // A type that is not built in must bind in the project, as add property takes it; refused
        // here, before anything is written, when it does not.
        if (ProjectTypeRefusal(ctx, out var projectTyped, out var initials) is { } typeError)
        {
            Output.Error(typeError);
            return false;
        }

        var classErrors = ClassValidator.Validate(classDef, projectTyped);
        if (classErrors.Count > 0)
        {
            foreach (var err in classErrors)
                Output.Line(err);

            // No class was generated, so the command failed.
            return false;
        }

        if (ExistingTypeFile(ctx) is { } existing)
        {
            // It used to say "Saved generated class" and write over the file, losing every property
            // and method in it. "create class" makes a new class; changing one has its own commands.
            var name = EntityExtractor.DeclaredName(existing, classDef.Name);

            // Declared in a file of another name (a record OrderLine in Order.cs): delete class
            // works on a class's own file, so it is no way to start this one again.
            var ownFile = Path.GetFileNameWithoutExtension(existing).Equals(name, StringComparison.OrdinalIgnoreCase);

            // An enum takes values, not properties or methods: add property was then refused.
            var isEnum = EnumValueService.MemberEditRefusalFor(ctx.WorkspaceRoot, name) is not null;

            Output.Error(ownFile && !isEnum
                ? $"Class '{name}' already exists: {existing}"
                : $"'{name}' already exists: it is declared in {existing}");
            Output.Line(
                "  It was left as it is: creating it again would replace its "
                + (isEnum ? "values." : "properties and methods.")
                + Environment.NewLine
                + (isEnum
                    ? $"  It is an enum; to change it, use add value <name> to {name}"
                    : $"  To change it, use add property <name> <type> to {name} or add method <name> to {name}")
                + (ownFile
                    ? ";" + Environment.NewLine + $"  to start it again, delete class {name} first."
                    : "."));
            return false;
        }

        // GenerateClass writes a property's Initializer as given, so the default as typed is
        // replaced here by the checked C# expression - or the command is refused, nothing written.
        if (PropertyRefusal(ctx) is { } propertyError)
        {
            Output.Error(propertyError);
            return false;
        }

        // The initial value add property gives such a property in a project with nullable on
        // (null! for a class, none for an enum or a struct), so it is not CS8618. A struct's
        // properties take none (CS8983).
        if (command.Kind != DeclaredKind.Struct)
        {
            foreach (var (property, initial) in initials)
                property.Initializer ??= initial;
        }

        var saved = GenerateAndSave(ctx);

        // After the class is on disk, and only if it got there: a note about what was left out of
        // a class that was never written would be the second confusing thing in a row.
        if (saved)
        {
            ReportIgnoredProperties(command);
            ReportIgnoredWords(command);
        }

        return saved;
    }

    /// <summary>
    /// Why a property in a create class list cannot be written - modifiers C# does not allow
    /// together, a default on a struct property, or a default that is not a value of the type -
    /// or null. Each default that fits is made the C# expression GenerateClass writes.
    /// </summary>
    private static string? PropertyRefusal(CommandExecutionContext ctx)
    {
        var command = ctx.Command;
        var staticType = command.Modifier == TypeModifier.Static;
        string? projectFolder = null;
        var located = false;

        foreach (var property in command.Properties)
        {
            var modifiers = property.Modifiers | (staticType ? PropertyModifiers.Static : PropertyModifiers.None);
            if (PropertyModifierRules.Refusal(modifiers, property.Name) is { } refusal)
                return refusal;

            if (property.Initializer is null)
                continue;

            // C# 11 refuses an initializer in a struct that declares no constructor (CS8983).
            if (command.Kind == DeclaredKind.Struct)
                return DefaultValues.StructRefusal(command.ClassName);

            if (!located)
            {
                var target = ProjectLocator.Resolve(command, ctx.CurrentProject, ctx.WorkspaceRoot);
                projectFolder = string.IsNullOrWhiteSpace(target.ProjectFile) ? null : Path.GetDirectoryName(target.ProjectFile);
                located = true;
            }

            var type = Core.CodeGenerationEngine.ResolvePropertyType(property);
            if (!DefaultValues.TryExpression(type, property.Initializer, projectFolder, out var expression, out var error))
                return DefaultValues.ValueRefusal(error!, property.Name);

            property.Initializer = expression;
        }

        return null;
    }

    /// <summary>
    /// Why a property in a create class or create interface list cannot be written because of its
    /// type, or null. A type <see cref="TypeValidator"/> does not know is parsed and bound in the
    /// target project as add property binds it (<see cref="TypeResolution.Resolves(string, string, Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax, Microsoft.CodeAnalysis.CSharp.Syntax.TypeSyntax, out string, out Microsoft.CodeAnalysis.ITypeSymbol?)"/>):
    /// a class or enum of the project in any of its folders, a .NET type such as DateTimeOffset or
    /// <c>Dictionary&lt;string, int&gt;</c>, with any <c>?</c>, <c>[]</c> or <c>List&lt;&gt;</c>.
    /// </summary>
    /// <param name="ctx">The command and where it runs.</param>
    /// <param name="projectTyped">The properties whose type was bound so.</param>
    /// <param name="initials">The initial value add property gives each of them in a project with
    /// nullable annotations on (<see cref="PropertyInitializers.SafeFor"/> of the bound type).</param>
    private static string? ProjectTypeRefusal(CommandExecutionContext ctx,
        out HashSet<PropertyDefinition> projectTyped, out List<(PropertyDefinition Property, string Initial)> initials)
    {
        projectTyped = [];
        initials = [];

        // A missing type is inferred from the name, and a built-in one is checked as before. Each
        // other type is parsed as add property parses it; null when it is not a C# type at all.
        var checkedTypes = ctx.Command.Properties
            .Where(p => !string.IsNullOrWhiteSpace(p.Type) && !TypeValidator.Validate(p.Type).IsValid)
            .Select(p =>
            {
                var written = p.Type.Trim();
                var type = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseTypeName(written);
                return (Property: p, Type: !type.ContainsDiagnostics && type.ToString() == written ? type : null);
            })
            .ToList();

        if (checkedTypes.Count == 0)
            return null;

        // ProjectLocator.Resolve makes <workspace>\Generated when there is no project; a refused
        // command should not leave it behind.
        var generated = Path.Combine(ctx.WorkspaceRoot, "Generated");
        var generatedExisted = Directory.Exists(generated);

        // Bound where the new type will be written, in the namespace it will declare, all in one
        // compilation of the project.
        var parsed = checkedTypes.Where(c => c.Type is not null).Select(c => c.Type!).ToList();
        IReadOnlyList<TypeResolution.Resolution> resolutions = [];
        var nullableOn = false;
        if (parsed.Count > 0)
        {
            var target = ProjectLocator.Resolve(ctx.Command, ctx.CurrentProject, ctx.WorkspaceRoot);
            // The stub is the new type itself, with its own name and kind, so a property of the type
            // being created (Manager Employee, Children List<Category>, Next INode) binds to it.
            var name = ctx.Command.Intent == IntentType.CreateInterface && !string.IsNullOrWhiteSpace(ctx.Command.InterfaceName)
                ? ctx.Command.InterfaceName
                : ctx.Command.ClassName;
            if (string.IsNullOrWhiteSpace(name) || !Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name))
                name = "__NewTypeProbe";
            var kind = ctx.Command.Intent == IntentType.CreateInterface
                ? "interface"
                : ctx.Command.Kind switch
                {
                    DeclaredKind.Record => "record",
                    DeclaredKind.Struct => "struct",
                    _ => "class"
                };
            var probeFile = Path.Combine(target.Directory, name + ".cs");
            var stub = CodeFormatter.Format($"public {kind} {name} {{ }}", ProjectNamespace.For(target.ProjectFile));
            var probeNode = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(stub, path: probeFile).GetRoot()
                .DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>().First();
            nullableOn = PropertyInitializers.ProjectNullable(ctx.WorkspaceRoot, probeFile)
                is Microsoft.CodeAnalysis.NullableContextOptions.Enable or Microsoft.CodeAnalysis.NullableContextOptions.Annotations;
            resolutions = TypeResolution.ResolveAll(ctx.WorkspaceRoot, probeFile, probeNode, parsed);
        }

        var next = 0;
        foreach (var (property, type) in checkedTypes)
        {
            var reason = string.Empty;
            if (type is not null)
            {
                var resolution = resolutions[next++];
                if (resolution.Resolves)
                {
                    projectTyped.Add(property);
                    if (nullableOn && PropertyInitializers.SafeFor(type, resolution.Bound) is { } initial)
                        initials.Add((property, initial));
                    continue;
                }

                reason = resolution.Reason;
            }

            if (!generatedExisted && Directory.Exists(generated) && !Directory.EnumerateFileSystemEntries(generated).Any())
                Directory.Delete(generated);

            // "required Name": the name was left out, so the modifier was read as the name.
            var hint = ModifierWords.Contains(property.Name)
                ? " Did you leave out the type?"
                : reason.IndexOf("Did you mean", StringComparison.Ordinal) is var at and >= 0
                    ? " " + reason[at..]
                    : string.Empty;
            return $"Type '{property.Type}' of '{property.Name}' is not a built-in type and the project does not declare it.{hint}";
        }

        return null;
    }

    /// <summary>The words a property list gives before or after a property, never as its name.</summary>
    private static readonly HashSet<string> ModifierWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "readonly", "private", "static", "required", "unique",
    };

    /// <summary>The words a validation rule is given in (<c>min length 3</c>, <c>unique</c>).</summary>
    private static readonly System.Text.RegularExpressions.Regex ValidationWords = new(
        @"\b(?:min|max|minimum|maximum|minlength|maxlength|length|greater|less|between|range|allowed|unique|email|pattern|regex|custom|positive|negative|nonempty|not\s+empty|not\s+blank)\b|[<>@]",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>"Name string": a property as the list typed it.</summary>
    private static string TypedProperty(ParsedCommand command, string property) =>
        command.Properties.FirstOrDefault(p => p.Name == property) is { } found
            ? $"{property} {found.Type}"
            : property;

    /// <summary>
    /// Says which words after a property's type nothing read: they were dropped with no word
    /// before. A validation rule has its own command, which the note gives - but not on an
    /// interface, which takes no validation.
    /// </summary>
    private static void ReportIgnoredWords(ParsedCommand command, bool isInterface = false)
    {
        foreach (var (property, words) in command.IgnoredWordsBefore)
        {
            Output.Warning($"Ignored '{words}' before {TypedProperty(command, property)}"
                + (isInterface
                    ? ": an interface property is written as its name and type only."
                    : ": only readonly, private, static or required are read before a property's name."));
        }

        foreach (var (property, words) in command.IgnoredWords)
        {
            Output.Warning($"Ignored '{words}' after {TypedProperty(command, property)}"
                + (isInterface
                    ? ": an interface property is written as its name and type only."
                    : ValidationWords.IsMatch(words)
                        ? $": use add validation ... on {property} in {command.ClassName}"
                        : ": only a default value (default <value> or = <value>) and readonly, private, static or required are read after the type."));
        }
    }

    /// <summary>
    /// The default values and modifiers given in a create interface list: an interface property
    /// has neither, so they are not written, and said so.
    /// </summary>
    private static void ReportInterfacePropertyExtras(ParsedCommand command)
    {
        foreach (var property in command.Properties)
        {
            if (property.Initializer is not null)
                Output.Warning($"Ignored 'default {property.Initializer}' after {TypedProperty(command, property.Name)}: "
                    + "an interface property has no default value.");

            if (property.Modifiers != PropertyModifiers.None)
            {
                var words = string.Join(' ', Enum.GetValues<PropertyModifiers>()
                    .Where(m => m != PropertyModifiers.None && property.Modifiers.HasFlag(m))
                    .Select(m => m.ToString().ToLowerInvariant()));
                Output.Warning($"Ignored '{words}' after {TypedProperty(command, property.Name)}: "
                    + "an interface property has no modifier here.");
            }
        }
    }

    /// <summary>The C# rule a create command breaks, in the kind's terms, or null when it breaks none.</summary>
    private static string? KindRefusal(ParsedCommand command)
    {
        if (command.Metadata.TryGetValue(ParsedCommand.KindErrorKey, out var parseError)
            && !string.IsNullOrWhiteSpace(parseError))
            return parseError;

        var hasBase = !string.IsNullOrWhiteSpace(command.BaseClass);
        var hasInterface = command.Interfaces.Any(i => !string.IsNullOrWhiteSpace(i));

        if (command.Kind == DeclaredKind.Struct && hasBase)
            return "A struct cannot inherit from a class; use implements for an interface.";

        if (command.Modifier == TypeModifier.Static && hasBase)
            return "A static class cannot inherit from another class.";

        if (command.Modifier == TypeModifier.Static && hasInterface)
            return "A static class cannot implement an interface.";

        // "create class Tri and add abstract method Area" wrote a concrete Area() with a body: the
        // word abstract was dropped. Only an abstract type can declare one.
        if (command.Modifier != TypeModifier.Abstract && AbstractMethodAsked.IsMatch(command.OriginalSentence ?? string.Empty))
        {
            var kind = command.Kind switch
            {
                DeclaredKind.Record => "record",
                DeclaredKind.Struct => "struct",
                _ => "class"
            };
            return command.Kind == DeclaredKind.Struct
                ? $"'{command.ClassName}' is a struct, which cannot have an abstract method."
                : $"'{command.ClassName}' is not abstract; use create abstract {kind} {command.ClassName} to give it an abstract method.";
        }

        return null;
    }

    private static readonly System.Text.RegularExpressions.Regex AbstractMethodAsked =
        new(@"\band\s+(?:add|create)\s+(?:(?:a|an|new)\s+)?abstract\s+method\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// A record can inherit only from a record. Names the base and its kind when the project
    /// declares it as something else; a base the project does not declare is left to the compile.
    /// </summary>
    private static string? RecordBaseRefusal(CommandExecutionContext ctx)
    {
        var command = ctx.Command;
        if (command.Kind != DeclaredKind.Record || string.IsNullOrWhiteSpace(command.BaseClass))
            return null;

        var directory = ProjectLocator.Resolve(command, ctx.CurrentProject, ctx.WorkspaceRoot).Directory;
        var file = ClassFiles.DeclaringFile(directory, command.BaseClass);
        if (file is null)
            return null;

        var declaration = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(file))
            .GetRoot().DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax>()
            .FirstOrDefault(d => d.Identifier.Text.Equals(command.BaseClass, StringComparison.OrdinalIgnoreCase));

        var kind = declaration switch
        {
            Microsoft.CodeAnalysis.CSharp.Syntax.RecordDeclarationSyntax => null,
            Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax => "a class",
            Microsoft.CodeAnalysis.CSharp.Syntax.StructDeclarationSyntax => "a struct",
            Microsoft.CodeAnalysis.CSharp.Syntax.EnumDeclarationSyntax => "an enum",
            Microsoft.CodeAnalysis.CSharp.Syntax.InterfaceDeclarationSyntax => "an interface",
            _ => null
        };

        return kind is null
            ? null
            : $"A record can inherit only from another record; '{declaration!.Identifier.Text}' is {kind}.";
    }

    /// <summary>
    /// Says which entries in a property list went nowhere: an entry that is not a name and a type.
    /// </summary>
    /// <remarks>
    /// The list is carried on the command rather than re-derived here: it is found in
    /// <c>CommandEntityExtractor</c>, which is in an assembly that references this one and not the
    /// other way round, so the data has to travel and the handler has to be the one that speaks.
    /// A warning rather than an error - nothing failed, the class was written, and part of what
    /// was asked for was not.
    /// </remarks>
    private static void ReportIgnoredProperties(ParsedCommand command)
    {
        foreach (var ignored in command.IgnoredProperties)
        {
            // "2x int" was told it had a type that is not primitive, when the name was the fault.
            var name = ignored.Split(' ', 2)[0];
            if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name))
            {
                Output.Warning($"Ignored '{ignored}': '{name}' is not a valid property name.");
                continue;
            }

            // A name and a type is read as a property (a type of the project included), so what is
            // left is a name with no type ("Email" beside "Name string") or words that are neither.
            Output.Warning(name == ignored
                ? $"Ignored '{ignored}': it has no type; give one after the name, as in {ignored} string."
                : $"Ignored '{ignored}': it is not a property name followed by its type, as in Name string.");
        }

        // A method whose parameter list could not be read was left out, not written half-done.
        foreach (var (entry, error) in command.IgnoredMethods)
            Output.Warning($"Ignored method '{entry}': {error}");
    }

    private static bool HandleShowClass(CommandExecutionContext ctx)
    {
        // ShowClass prints the class, or the warning that says why not; its return value is a
        // status, and echoing it printed "Class 'Nope' not found." and then "Class not found.".
        return ClassValidator.ShowClass(ctx.WorkspaceRoot, ctx.Command.ClassName) == ClassValidator.ClassShown;
    }

    private static bool HandleRenameClass(CommandExecutionContext ctx)
    {
        var ok = ClassRenameService.RenameClass(
            ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.NewClassName, out var message, out var warnings);
        Output.Result(ok, message);
        foreach (var warning in warnings)
            Output.Warning(warning);
        return ok;
    }

    private static bool HandleClassInherit(CommandExecutionContext ctx)
    {
        // implements fills Interfaces; inherits / extends fills BaseClass.
        var interfaces = ctx.Command.Interfaces.Where(i => !string.IsNullOrWhiteSpace(i)).ToList();
        if (interfaces.Count == 0 && string.IsNullOrWhiteSpace(ctx.Command.BaseClass))
        {
            Output.Line("No base class specified.");
            return false;
        }

        var ok = interfaces.Count > 0
            ? ClassInheritanceService.AddInheritance(
                ctx.WorkspaceRoot, ctx.Command.ClassName, interfaces, interfacesOnly: true, out var message)
            : ClassInheritanceService.AddInheritance(
                ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.BaseClass!, out message);

        Output.Result(ok, message);
        return ok;
    }

    private static bool HandleDeleteClass(CommandExecutionContext ctx)
    {
        var (deleted, message) = ClassDeletionService.DeleteClass(ctx.WorkspaceRoot, ctx.Command.ClassName);
        Output.Result(deleted, message);
        return deleted;
    }

    private static bool HandleRestoreClass(CommandExecutionContext ctx)
    {
        var (restored, message) = ClassRestoreService.RestoreClass(ctx.WorkspaceRoot, ctx.Command.ClassName);
        Output.Result(restored, message);
        return restored;
    }

    private static bool HandleRestoreLastClass(CommandExecutionContext ctx)
    {
        var last = DeletedClassRegistry.GetLast(ctx.WorkspaceRoot);
        if (last == null)
        {
            Output.Warning("No deleted classes to restore.");
            return false;
        }

        var (restored, message) = ClassRestoreService.RestoreClass(
            ctx.WorkspaceRoot, last.ClassName);
        Output.Result(restored, message);
        return restored;
    }

    private static bool HandleListDeletedClasses(CommandExecutionContext ctx)
    {
        Output.Line(DeletedClassListingService.GetDeletedClasses(ctx.WorkspaceRoot));
        return DeletedClassRegistry.GetAll(ctx.WorkspaceRoot).Count == 0 ? ctx.NothingFound() : true;
    }

    private static bool HandleCreateMethod(CommandExecutionContext ctx)
    {
        if (ctx.Command.Metadata.TryGetValue(ParsedCommand.ParameterErrorKey, out var parameterError))
        {
            Output.Error($"Method '{ctx.Command.MethodName}' was not added: {parameterError}");
            return false;
        }

        UseDeclaredNames(ctx, member: null);
        var ok = ClassMethodService.AddMethod(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.MethodName, ctx.Command.ReturnType, ctx.Command.Parameters,
            ctx.Command.Modifier == TypeModifier.Abstract, out var message);
        Output.Result(ok, message);
        if (ok)
            WarnOfImplementersLacking(ctx, ctx.Command.MethodName);
        return ok;
    }

    private static bool HandleListMethods(CommandExecutionContext ctx)
    {
        return ctx.Report(ClassMethodLister.ListMethods(ctx.WorkspaceRoot, ctx.Command.ClassName));
    }

    private static bool HandleDeleteMethod(CommandExecutionContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Line("No class specified for the method delete.");
            return false;
        }

        UseDeclaredNames(ctx, member: "Method");

        var ok = ClassMethodEditService.DeleteMethod(
            ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.MethodName, out var message);
        Output.Line(message);
        if (ok)
        {
            WarnOfUsers(ctx, ctx.Command.MethodName, "Method", "removed");
            WarnOfImplementers(ctx, $"any {ctx.Command.MethodName} declared there stays, no longer part of the interface.");
        }
        return ok;
    }

    private static bool HandleRenameMethod(CommandExecutionContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Line("No class specified for the method rename.");
            return false;
        }

        UseDeclaredNames(ctx, member: "Method");

        var ok = ClassMethodEditService.RenameMethod(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.MethodName, ctx.Command.NewMethodName, out var message);
        Output.Line(message);
        if (ok)
        {
            WarnOfUsers(ctx, ctx.Command.MethodName, "Method", "renamed");
            WarnOfImplementers(ctx, $"rename {ctx.Command.MethodName} to {ctx.Command.NewMethodName} there as well, or that code will not compile.");
        }
        return ok;
    }

    // The class, and the member the command edits, as declared: the warnings after an edit repeated
    // what was typed - "rules still name name", "rename area to Size there as well" for Area. The
    // services already find a name in another case; this makes the handlers' own messages agree.
    // A member that cannot be told (none, or two differing only in case) is left as typed, and the
    // service then says why.
    private static void UseDeclaredNames(CommandExecutionContext ctx, string? member)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName)
            || !ClassMethodEditService.TryLoadParts(ctx.WorkspaceRoot, ctx.Command.ClassName, out var parts, out _))
            return;

        ctx.Command.ClassName = parts[0].Node.Identifier.Text;

        if (member == "Property" && !string.IsNullOrWhiteSpace(ctx.Command.PropertyName)
            && ClassMethodEditService.PropertyNamed(parts, ctx.Command.PropertyName) is { } property)
            ctx.Command.PropertyName = property.Property.Identifier.Text;

        if (member == "Method" && !string.IsNullOrWhiteSpace(ctx.Command.MethodName)
            && ClassMethodEditService.MethodNamed(parts, ctx.Command.MethodName) is { } method)
            ctx.Command.MethodName = method;
    }

    // After a member is added to an interface: the classes implementing it that do not have it yet;
    // after an abstract method is added to an abstract class: the classes that do not override it.
    // They are named, not edited - what their member should do is theirs to say.
    private static void WarnOfImplementersLacking(CommandExecutionContext ctx, string member)
    {
        if (InterfaceImplementers.AddedWarning(ctx.WorkspaceRoot, ctx.Command.ClassName, member) is { } warning)
            Output.Warning(warning);
    }

    // After a member of an interface is removed, renamed or retyped: the classes implementing it,
    // which the edit left as they were.
    private static void WarnOfImplementers(CommandExecutionContext ctx, string consequence)
    {
        if (InterfaceImplementers.ChangedWarning(ctx.WorkspaceRoot, ctx.Command.ClassName, consequence) is { } warning)
            Output.Warning(warning);
    }

    // After a member is removed or renamed: name the code that still uses its old name, which
    // the edit left alone and which no longer compiles.
    private static void WarnOfUsers(
        CommandExecutionContext ctx, string oldName, string what, string done, IReadOnlyCollection<string>? skipFiles = null)
    {
        if (MemberReferences.Warning(ctx.WorkspaceRoot, ctx.Command.ClassName, oldName, what, done, skipFiles) is { } warning)
            Output.Warning(warning);
    }

    private static bool HandleAddValidation(CommandExecutionContext ctx)
    {
        return AddRules(ctx, ValidationCategory.Data,
            successPrefix: $"Validation added to {ctx.Command.ClassName}" +
                (string.IsNullOrWhiteSpace(ctx.Command.PropertyName)
                    ? "." : $".{ctx.Command.PropertyName}"));
    }

    // Shared by data and business add-commands: parse the rule text through the
    // catalog for the given category and register whatever was recognized.
    private static bool AddRules(CommandExecutionContext ctx, ValidationCategory category, string successPrefix)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Warning("No class specified for the validation rule.");
            return false;
        }

        // A rule on an interface was stored and then had nothing to check: generate validator
        // skipped it, or wrote a partial class beside the interface.
        if (InterfaceImplementers.ValidationRefusalFor(ctx.WorkspaceRoot, ctx.Command.ClassName) is { } refusal)
        {
            Output.Error(refusal);
            return false;
        }

        if (EnumValueService.MemberEditRefusalFor(ctx.WorkspaceRoot, ctx.Command.ClassName) is { } enumRefusal)
        {
            Output.Error(enumRefusal);
            return false;
        }

        var parseCtx = new ValidationParseContext
        {
            Fragment = ctx.Command.ValidationText,
            ClassName = ctx.Command.ClassName,
            TargetProperty = string.IsNullOrWhiteSpace(ctx.Command.PropertyName) ? null : ctx.Command.PropertyName
        };

        // One rule per command, as typed (see ParseOne).
        var rules = ValidationRuleCatalog.Default.ParseOne(ctx.Command.ValidationText, category, parseCtx);
        if (rules.Count == 0)
        {
            Output.Warning($"Could not parse a validation rule from: '{ctx.Command.ValidationText}'");
            return false;
        }

        // A rule on a class or property that is not there was accepted and reported as added, and
        // generate validator later skipped it with only a source comment to show for it.
        var className = ctx.Command.ClassName;
        if (!ClassFiles.TryFind(ctx.WorkspaceRoot, className, out var classFile, out var ambiguous))
        {
            Output.Error(ambiguous);
            return false;
        }

        if (classFile == null)
        {
            Output.Error($"Class '{className}' not found, so the rule was not added."
                + CloseNames.Hint(className, EntityExtractor.ClassNames(ctx.WorkspaceRoot)));
            return false;
        }

        // The class's own properties, in all its partial files: Street on a nested Address was
        // accepted (the validator then did not compile), and Notes in Customer.Notes.cs was not.
        var declared = EntityExtractor.DeclaredName(classFile, className);
        var known = EntityExtractor.ExtractProperties(classFile, declared).Select(p => p.Name).ToList();
        foreach (var rule in rules)
        {
            var missing = rule.Properties
                .FirstOrDefault(p => !known.Contains(p, StringComparer.OrdinalIgnoreCase));
            if (missing != null)
            {
                Output.Error($"'{declared}' has no property '{missing}', so the rule was not added."
                    + CloseNames.Hint(missing, known));
                return false;
            }
        }

        // The same rule twice is two identical checks and two identical messages.
        var existing = ValidationRegistry.Get(className, category);
        var fresh = rules
            .Where(rule => !existing.Any(r => r.Describe().Equals(rule.Describe(), StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (fresh.Count == 0)
        {
            Output.Warning($"{declared} already has this rule: {rules[0].Describe()}. It was not added again.");
            return true;
        }

        foreach (var rule in fresh)
            ValidationRegistry.Add(className, rule, ctx.Command.ValidationText);

        Output.Success(successPrefix);
        return true;
    }

    private static bool HandleAddBusinessValidation(CommandExecutionContext ctx) =>
        AddRules(ctx, ValidationCategory.Business,
            successPrefix: $"Business rule added to {ctx.Command.ClassName}: {ctx.Command.ValidationText}");

    private static bool HandleShowBusinessValidation(CommandExecutionContext ctx) =>
        ctx.Report(ShowRules(ctx.WorkspaceRoot, ctx.Command.ClassName, ValidationCategory.Business, "Business rules"));

    private static bool HandleGenerateValidator(CommandExecutionContext ctx)
    {
        var command = ctx.Command;

        if (!string.IsNullOrWhiteSpace(command.ProjectName))
        {
            ProjectManager.Select(command.ProjectName);
            if (ProjectManager.CurrentProject != null)
                command.OutputFolder = ProjectManager.CurrentProject.ProjectPath;
        }

        // No selected project is fine: GenerateValidator falls back to the
        // workspace root to locate the class and writes the validator beside it.
        return EntityExtractor.GenerateValidator(command, ctx.WorkspaceRoot);
    }

    private static bool HandleCreateInterface(CommandExecutionContext ctx)
    {
        if (ExistingTypeFile(ctx) is { } existing)
        {
            // It used to write over the file unchecked, losing every member in it — and "create
            // interface ishape" names the file Ishape.cs, which on Windows is IShape.cs.
            var name = EntityExtractor.DeclaredName(existing, ctx.Command.ClassName);
            Output.Error($"'{name}' already exists: {existing}");
            Output.Line(
                "  It was left as it is: creating it again would replace everything in it."
                + Environment.NewLine
                + $"  To start it again, delete class {name} first.");
            return false;
        }

        // The same rule for a property's type as create class and add property follow.
        if (ProjectTypeRefusal(ctx, out _, out _) is { } typeError)
        {
            Output.Error(typeError);
            return false;
        }

        var ok = GenerateAndSave(ctx);
        if (ok)
        {
            ReportIgnoredProperties(ctx.Command);
            ReportInterfacePropertyExtras(ctx.Command);
            ReportIgnoredWords(ctx.Command, isInterface: true);
        }

        // Say which name was made when it is not what was typed (InterfaceNaming).
        var typed = System.Text.RegularExpressions.Regex.Match(ctx.RawInput,
            @"\binterface\s+(?:(?:a|an|new)\s+)?(?<name>[A-Za-z_]\w*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var made = ctx.Command.InterfaceName ?? ctx.Command.ClassName;
        if (ok && typed.Success && !string.IsNullOrWhiteSpace(made) && typed.Groups["name"].Value != made)
            Output.Line($"Named the interface {made}: a name is kept as typed only when it is I followed by a "
                + $"capital letter, as IShape is; anything else is given the I prefix.");

        return ok;
    }

    private static bool HandleCreateEnum(CommandExecutionContext ctx)
    {
        var command = ctx.Command;

        if (!ClassValidator.IsValidClassName(command.ClassName))
        {
            Output.Error("Error: Could not determine a valid enum name from input.");
            return false;
        }

        // A value list that cannot be read, or a base the enum cannot have: refused before anything is written.
        if (command.Metadata.TryGetValue(ParsedCommand.KindErrorKey, out var kindError)
            && !string.IsNullOrWhiteSpace(kindError))
        {
            Output.Error(kindError);
            return false;
        }

        if (ExistingTypeFile(ctx) is { } existing)
        {
            var name = EntityExtractor.DeclaredName(existing, command.ClassName);
            Output.Error($"'{name}' already exists: {existing}");
            Output.Line(
                "  It was left as it is: creating it again would replace everything in it."
                + Environment.NewLine
                + $"  To start it again, delete class {name} first.");
            return false;
        }

        return GenerateAndSave(ctx);
    }

    private static bool HandleAddEnumValue(CommandExecutionContext ctx)
    {
        var command = ctx.Command;

        // A value name that is no identifier: refused by the parser's reason, before anything is read.
        if (command.Metadata.TryGetValue(ParsedCommand.KindErrorKey, out var valueError)
            && !string.IsNullOrWhiteSpace(valueError))
        {
            Output.Error(valueError);
            return false;
        }

        var ok = EnumValueService.AddValue(ctx.WorkspaceRoot, command.ClassName, command.EnumValues[0], out var message);
        Output.Line(message);
        return ok;
    }

    private static bool HandleAddConstructor(CommandExecutionContext ctx)
    {
        if (ctx.Command.Metadata.TryGetValue(ParsedCommand.ConstructorErrorKey, out var constructorError))
        {
            Output.Error(constructorError);
            return false;
        }

        UseDeclaredNames(ctx, member: null);
        var ok = ConstructorService.AddConstructor(
            ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.ConstructorProperties,
            ctx.Command.ConstructorParameterless, out var message, out var notes);
        Output.Line(message);
        foreach (var note in notes)
            Output.Warning(note);
        return ok;
    }

    private static bool HandleRemoveEnumValue(CommandExecutionContext ctx)
    {
        var command = ctx.Command;
        var ok = EnumValueService.RemoveValue(
            ctx.WorkspaceRoot, command.ClassName, command.EnumValues[0], out var message, out var removed);
        Output.Line(message);

        // As remove property: the code the edit left naming the value, which no longer compiles.
        if (ok)
            WarnOfUsers(ctx, removed, "Value", "removed");
        return ok;
    }

    private static bool HandleListProperties(CommandExecutionContext ctx)
    {
        // Found the way the edit commands find it: the selected project's class, and a name two
        // files share refused.
        if (!ClassFiles.TryFindToRead(ctx.WorkspaceRoot, ctx.Command.ClassName, out var file, out var ambiguous))
        {
            Output.Error(ambiguous);
            return false;
        }

        if (file == null)
        {
            Output.Warning($"Class '{ctx.Command.ClassName}' not found.");
            return false;
        }

        // The class's own properties, in its other partial files as well (a property in
        // Customer.Extra.cs was not listed), and not those of a nested or sibling type in its
        // file (Address's Street and Money's Amount were listed as Customer's).
        var className = EntityExtractor.DeclaredName(file, ctx.Command.ClassName);
        var properties = EntityExtractor.ExtractProperties(file, className)
            .Select(p => (p.Type, p.Name))
            .ToList();

        if (properties.Count == 0)
        {
            Output.Line($"No properties found in '{className}'.");
            return ctx.NothingFound();
        }

        Output.Line($"Properties in {className}:");
        foreach (var (type, name) in properties)
            Output.Line($"  {type} {name}");
        return true;
    }

    private static bool HandleCreateProperty(CommandExecutionContext ctx)
    {
        if (ctx.Command.Metadata.TryGetValue(ParsedCommand.PropertyErrorKey, out var propertyError))
        {
            Output.Error(propertyError);
            return false;
        }

        UseDeclaredNames(ctx, member: null);
        var ok = ClassPropertyService.AddProperty(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.PropertyName, ctx.Command.PropertyType,
            ctx.Command.PropertyModifiers, ctx.Command.PropertyDefault, out var message);
        Output.Line(message);
        if (ok)
            WarnOfImplementersLacking(ctx, ctx.Command.PropertyName);
        return ok;
    }

    private static bool HandleDeleteProperty(CommandExecutionContext ctx)
    {
        UseDeclaredNames(ctx, member: "Property");
        var ok = ClassPropertyService.RemoveProperty(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.PropertyName, out var message);
        Output.Line(message);

        // A rule on a field that is gone is skipped by generate validator with only a comment
        // to show for it, so the rules go with the field.
        if (ok)
        {
            var removed = ValidationRegistry.RemoveOn(ctx.Command.ClassName, ValidationCategory.Data, ctx.Command.PropertyName)
                .Concat(ValidationRegistry.RemoveOn(ctx.Command.ClassName, ValidationCategory.Business, ctx.Command.PropertyName))
                .ToList();
            if (removed.Count > 0)
                Output.Line($"Also removed {removed.Count} validation rule(s) on it: "
                    + string.Join("; ", removed.Select(r => r.Describe())));

            // Regenerated first, so the users-of scan does not report the stale validator.
            var named = RefreshValidators(ctx, "was removed");
            WarnOfUsers(ctx, ctx.Command.PropertyName, "Property", "removed", named);
            WarnOfImplementers(ctx, $"any {ctx.Command.PropertyName} declared there stays, no longer part of the interface.");
        }

        return ok;
    }

    private static bool HandleRenameProperty(CommandExecutionContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Line("No class specified for the property rename.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(ctx.Command.PropertyName)
            || string.IsNullOrWhiteSpace(ctx.Command.NewPropertyName))
        {
            Output.Line("Both the current and the new property name are required.");
            return false;
        }

        UseDeclaredNames(ctx, member: "Property");

        var ok = ClassPropertyRenameService.RenameProperty(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.PropertyName, ctx.Command.NewPropertyName, out var message);

        Output.Line(message);

        // Rules are parsed objects, not text, so they are not rewritten — but left unsaid,
        // generate validator would skip them quietly.
        if (ok)
        {
            var stale = ValidationRegistry.Get(ctx.Command.ClassName)
                .Count(r => r.Properties.Any(p => p.Equals(ctx.Command.PropertyName, StringComparison.OrdinalIgnoreCase)));
            if (stale > 0)
                Output.Warning($"{stale} validation rule(s) still name {ctx.Command.PropertyName}. "
                    + $"Remove them (remove validation from {ctx.Command.ClassName}.{ctx.Command.PropertyName}) "
                    + $"and add them again for {ctx.Command.NewPropertyName}.");

            var named = RefreshValidators(ctx, $"was renamed to {ctx.Command.NewPropertyName}");
            WarnOfUsers(ctx, ctx.Command.PropertyName, "Property", "renamed", named);
            WarnOfImplementers(ctx, $"rename {ctx.Command.PropertyName} to {ctx.Command.NewPropertyName} there as well, or that code will not compile.");
        }

        return ok;
    }

    private static bool HandleChangePropertyType(CommandExecutionContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Line("No class specified for the type change.");
            return false;
        }

        UseDeclaredNames(ctx, member: "Property");

        var ok = ClassPropertyTypeService.ChangeType(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.PropertyName, ctx.Command.PropertyType, out var message);
        Output.Line(message);
        if (ok)
        {
            var named = RefreshValidators(ctx, $"is now {ctx.Command.PropertyType}");

            // A member computed from it, or code elsewhere reading it, was written for the old type
            // (`int Total => Qty * 2` after Qty became long is CS0266). The validators just
            // regenerated or named are not repeated.
            WarnOfUsers(ctx, ctx.Command.PropertyName, "Property", $"changed to {ctx.Command.PropertyType}", named);
            WarnOfImplementers(ctx, $"change {ctx.Command.PropertyName} to {ctx.Command.PropertyType} there as well, or that code will not compile.");
        }

        return ok;
    }

    // After a property is removed, renamed or retyped: a validator generated earlier still reads it
    // as it was. generate validator's file is rebuilt from the current rules and properties; a
    // built app's .Generated.cs cannot be (see StaleValidators), so it is named.
    // Returns the validator files it dealt with, so the users-of warning does not name them again.
    private static List<string> RefreshValidators(CommandExecutionContext ctx, string change)
    {
        var handled = new List<string>();

        var regenerated = StaleValidators.Regenerate(ctx.WorkspaceRoot, ctx.Command.ClassName);
        if (regenerated != null)
        {
            Output.Line($"Validator regenerated: {regenerated}");
            handled.Add(regenerated);
        }

        if (StaleValidators.AppValidatorWarning(
                ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.PropertyName, change) is { } warning)
        {
            Output.Warning(warning);
            handled.AddRange(StaleValidators.AppValidatorsReading(ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.PropertyName)
                .Select(f => Path.Combine(ctx.WorkspaceRoot, f)));
        }

        return handled;
    }

    private static bool HandleShowValidation(CommandExecutionContext ctx) =>
        ctx.Report(ShowRules(ctx.WorkspaceRoot, ctx.Command.ClassName, ValidationCategory.Data, "Validation rules"));

    // A class with no rules is nothing found; a class that is not there is a failure.
    private static CommandOutcome ShowRules(string workspaceRoot, string className, ValidationCategory category, string heading)
    {
        var rules = ValidationRegistry.Get(className, category);
        if (rules.Count == 0)
        {
            // "No validation rules for 'Nope'" read as though Nope were a class with none.
            if (!ClassFiles.TryFindToRead(workspaceRoot, className, out var classFile, out var ambiguous))
            {
                Output.Error(ambiguous);
                return CommandOutcome.Failed;
            }

            if (classFile == null)
            {
                Output.Warning($"Class '{className}' not found."
                    + CloseNames.Hint(className, EntityExtractor.ClassNames(workspaceRoot)));
                return CommandOutcome.Failed;
            }

            Output.Line($"No {heading.ToLowerInvariant()} for '{className}'.");
            return CommandOutcome.NothingFound;
        }

        Output.Line($"{heading} for {className}:");
        for (var i = 0; i < rules.Count; i++)
            Output.Line($"  {i + 1}. {rules[i].Describe()}");
        return CommandOutcome.Succeeded;
    }

    // Shared by `remove validation` and `remove business validation`: by field, or by the
    // number the matching show command printed. `words` is how the command is spelled.
    private static bool RemoveRules(CommandExecutionContext ctx, ValidationCategory category, string words)
    {
        var className = ctx.Command.ClassName;

        if (string.IsNullOrWhiteSpace(className))
        {
            Output.Warning($"No class specified for remove {words}.");
            return false;
        }

        if (ctx.Command.RuleNumber is int number)
        {
            var rule = ValidationRegistry.RemoveNumber(className, category, number);
            if (rule == null)
            {
                var count = ValidationRegistry.Get(className, category).Count;
                Output.Warning(count == 0
                    ? $"'{className}' has no {words} rules."
                    : $"'{className}' has {count} {words} rule(s), so there is no rule {number}. "
                        + $"See show {words} {className}.");
                return false;
            }

            Output.Line($"Removed rule {number} from {className}: {rule.Describe()}");
            RegenerateValidatorAfterRuleRemoval(ctx.WorkspaceRoot, className);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(ctx.Command.PropertyName))
        {
            var property = ctx.Command.PropertyName;
            var removed = ValidationRegistry.RemoveOn(className, category, property);
            if (removed.Count == 0)
            {
                Output.Warning($"No {words} rules on {className}.{property}.");
                return false;
            }

            Output.Line($"Removed {removed.Count} rule(s) from {className}.{property}: "
                + string.Join("; ", removed.Select(r => r.Describe())));
            RegenerateValidatorAfterRuleRemoval(ctx.WorkspaceRoot, className);
            return true;
        }

        Output.Warning($"Say which rule: remove {words} from {className}.<field>, or "
            + $"remove {words} <number> from {className} with a number from show {words} {className}.");
        return false;
    }

    // A validator generate validator wrote still enforced the removed rule until it was run again,
    // as remove property already regenerates it.
    private static void RegenerateValidatorAfterRuleRemoval(string workspaceRoot, string className)
    {
        if (StaleValidators.Regenerate(workspaceRoot, className) is { } regenerated)
            Output.Line($"Validator regenerated: {regenerated}");
    }

    /// <summary>
    /// Returns true whenever the compilation RAN, even with errors found: the
    /// command did its job and the report says what it found. Returning false for
    /// "the code has errors" would make BatchCommand roll back a successful
    /// diagnostic run.
    /// </summary>
    private static bool HandleValidateProject(CommandExecutionContext ctx)
    {
        var root = string.IsNullOrWhiteSpace(ctx.CurrentProject?.ProjectPath)
            ? ctx.WorkspaceRoot
            : ctx.CurrentProject!.ProjectPath;

        var result = ProjectCompiler.CompileWorkspace(root);

        Output.Line(result.Report());

        return result.FileCount > 0 || result.Success;
    }

    // Nothing found only when there is neither a learned command nor a phrasing to review.
    private static CommandOutcome HandleShowLearning()
    {
        var entries = LearnedIntentStore.Current.Entries
            .OrderByDescending(e => e.Confidence)
            .ToList();

        if (entries.Count == 0)
        {
            Output.Line("No learned commands yet.");
        }
        else
        {
            Output.Line();
            Output.Line("Learned commands");
            Output.Line("--------------------------------");
            foreach (var entry in entries)
            {
                Output.Line(
                    $"{entry.Intent,-22} conf={entry.Confidence:0.00} " +
                    $"(+{entry.SuccessCount}/-{entry.FailureCount})  [{entry.Signature}]");
            }
            Output.Line();
        }

        var reviewed = ShowPhraseCandidates();
        return entries.Count == 0 && !reviewed ? CommandOutcome.NothingFound : CommandOutcome.Succeeded;
    }

    /// <summary>
    /// The phrasings typed that were not understood, each with what the next, working command
    /// showed it meant - and the review file a person copies the right ones out of.
    /// </summary>
    private static bool ShowPhraseCandidates()
    {
        var review = PhraseCandidates.Review();
        if (review.Count == 0)
            return false;

        Output.Line($"Phrasings to review ({review.Count})");
        Output.Line("--------------------------------");
        foreach (var line in review)
            Output.Line($"{line.Intent,-22} x{line.Count,-3} \"{line.Phrase}\"   e.g. {line.Example}");

        var file = PhraseCandidates.WriteReviewFile();
        if (file is not null)
            Output.Line($"Written to {file}");

        Output.Line();
        return true;
    }

    private static bool HandleResetLearning()
    {
        LearnedIntentStore.Current.Reset();
        LearnedIntentStore.Save();
        PhraseCandidates.Clear();
        Output.Line("Learned command memory cleared.");
        return true;
    }

    // ----- Shared helpers -------------------------------------------------

    /// <summary>
    /// The file already holding the type <c>create class</c> or <c>create interface</c> would write
    /// (both save to <c>&lt;ClassName&gt;.cs</c>), or null. Looked for where the type would be saved —
    /// the file itself, matched without case because writing <c>employee.cs</c> on Windows replaces
    /// <c>Employee.cs</c>, and anywhere else in that folder (a built app keeps its classes in
    /// <c>Models</c>), skipping build output and DeletedClasses.
    /// </summary>
    private static string? ExistingTypeFile(CommandExecutionContext ctx)
    {
        var className = ctx.Command.ClassName;
        if (string.IsNullOrWhiteSpace(className))
            return null;

        var directory = ProjectLocator.Resolve(ctx.Command, ctx.CurrentProject, ctx.WorkspaceRoot).Directory;

        var sameFolder = Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f)
                .Equals(className, StringComparison.OrdinalIgnoreCase));

        // Or a type of that name declared in another file: a record OrderLine in Order.cs.
        return sameFolder ?? ClassFiles.FileOf(directory, className) ?? ClassFiles.DeclaringFile(directory, className);
    }

    /// <summary>
    /// Generates the type for the current command, completes and checks it beside the rest of its
    /// project, and saves it. Shared by CreateClass, CreateEnum and CreateInterface, its only callers.
    /// </summary>
    private static bool GenerateAndSave(CommandExecutionContext ctx)
    {
        var code = Core.CodeGenerationEngine.Generate(ctx.Command);
        if (string.IsNullOrWhiteSpace(code))
            return false;

        // Checked beside the rest of its project, which also fills in the members of the
        // interfaces it implements: compiled alone, a project interface was "CS0246 not found".
        var target = ProjectLocator.Resolve(ctx.Command, ctx.CurrentProject, ctx.WorkspaceRoot);
        var completed = NewClassCompletion.Complete(code, target);

        // Checked with its project's files, an error is the class's own: saved, it made the
        // project fail dotnet build while create class reported success.
        if (completed.Errors.Count > 0 && !string.IsNullOrWhiteSpace(target.ProjectFile))
        {
            NewClassCompletion.ReportRefused(completed);
            return false;
        }

        NewClassCompletion.Report(completed);
        GeneratedCodeService.Save(ctx.Command, completed.Code, ctx.CurrentProject, ctx.WorkspaceRoot);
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

    public static (string code, ParsedCommand parsed) BuildDemo()
    {
        var customer = new ClassDefinition
        {
            Name = "Customer",
            Properties =
            [
                new PropertyDefinition { Name = "Id", Type = "int" },
                new PropertyDefinition { Name = "Name", Type = "string" },
                new PropertyDefinition { Name = "Email", Type = "string" }
            ],
            Methods =
            [
                new MethodDefinition { Name = "Save", ReturnType = "void" },
                new MethodDefinition { Name = "Validate", ReturnType = "bool" }
            ]
        };

        var code = RoslynClassGenerator.Generate(customer);
        var parsed = new ParsedCommand
        {
            Intent = IntentType.CreateClass,
            ClassName = customer.Name,
            Properties = customer.Properties,
            Methods = customer.Methods
        };

        return (code, parsed);
    }
}
