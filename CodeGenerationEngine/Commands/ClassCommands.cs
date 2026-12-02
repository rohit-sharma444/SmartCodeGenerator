using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using static CodeGenerationEngine.Commands.HandlerHelpers;

namespace CodeGenerationEngine.Commands;

/// <summary>Class commands.</summary>
public static class ClassCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateClass)
        {
            Run = HandleCreateClass,
            Preview = CommandPreviews.Class,
            VerbTargets = new(["create", "add", "generate"], ["class"], Priority: 100),
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 120,
                    Category = "Class",
                    Command = "create class",
                    Description = "Creates a new class. Refuses a name that already exists, and leaves that file as it is.",
                    Example = "create class Employee"
                },
                new()
                {
                    HelpOrder = 130,
                    Category = "Class",
                    Command = "create class <class name> with properties",
                    Description = "Creates a new class with the specified properties. After them you can add "
                                + "'and methods <list>', 'inherits <base>' and 'implements <interfaces>'. "
                                + "Refuses a name that already exists. A property can have 'default <value>' "
                                + "or '= <value>', and the modifiers readonly, private, static and required "
                                + "(the C# keyword) after its type, as in 'Id int readonly, Tax decimal = 0'.",
                    Example = "create class Employee with properties EmpCode int, Name string"
                },
                new()
                {
                    HelpOrder = 140,
                    Category = "Class",
                    Command = "create record|struct|abstract class|static class|sealed class <name>",
                    Description = "Creates a record, a struct, a record struct, or an abstract, static or sealed class. Every "
                                + "create class form works after the kind word ('with properties', 'and methods', "
                                + "'inherits', 'implements'). A record's properties are init-only; a static class's "
                                + "members are static; an abstract class's listed methods are abstract, and a class "
                                + "that inherits it gets an override of each abstract member. Also 'sealed record' "
                                + "and 'abstract record'; 'record class' is a record. A record struct's properties are "
                                + "init-only too, as in 'create record struct Point with properties X int and Y int'. "
                                + "Refuses what C# forbids, such as a static struct or a sealed record struct.",
                    Example = "create record Money with properties Amount decimal and Code string"
                },
            ],
        },
        // AI only: a CommandFront guard recognises inheritance; the mapper has no row for it.
        new(IntentType.ClassInherit)
        {
            Run = HandleClassInherit,
            Preview = CommandPreviews.Class,
            VerbTargets = new(["inherit", "extend", "derive"], ["class"], Priority: 90) { AiOnly = true },
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 250,
                    Category = "Class",
                    Command = "<class name> inherits <base class name>",
                    Description = "Adds a base type, keeping any existing interfaces; an abstract base's members get override stubs. "
                                + "Aliases: extends, derives from.",
                    Example = "Order inherits AuditableBase"
                },
                new()
                {
                    HelpOrder = 260,
                    Category = "Class",
                    Command = "<type name> implements <interface>[, <interface> ...]",
                    Description = "Adds interfaces to an existing type (a struct or record too) and a stub for each member it lacks; "
                                + "a stub method throws NotImplementedException until you fill it in. Name interfaces only.",
                    Example = "Order implements IAuditable, IExportable"
                },
            ],
        },
        new(IntentType.ShowClass)
        {
            Run = HandleShowClass,
            Preview = CommandPreviews.Class,
            VerbTargets = new(["show", "view", "display", "open"], ["class"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 180,
                    Category = "Class",
                    Command = "show class",
                    Description = "Displays the class source code.",
                    Example = "show class Employee"
                },
            ],
        },
        new(IntentType.ListClasses)
        {
            Run = ctx => ProjectManager.ListClasses(ctx.WorkspaceRoot),
            VerbTargets = new(["list", "show", "display"], ["classes"], Priority: 90),
            Help =
            [
                new()
                {
                    HelpOrder = 190,
                    Category = "Class",
                    Command = "list classes",
                    Description = "Lists all classes in the current project, or in the workspace when none is selected.",
                    Example = "list classes"
                },
            ],
        },
        // AI only: a CommandFront guard reads "list classes in <project>"; the mapper has no row.
        new(IntentType.ListClassesInProject)
        {
            Run = ctx => ProjectManager.ListClassesInProject(ctx.Command.ProjectName),
            VerbTargets = new(["list", "show", "display"], ["classes in"], Priority: 95) { AiOnly = true },
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 200,
                    Category = "Class",
                    Command = "list classes in <project name>",
                    Description = "Lists all classes in a project.",
                    Example = "list classes in EmployeeManagement"
                },
            ],
        },
        new(IntentType.DeleteClass)
        {
            Run = HandleDeleteClass,
            Preview = CommandPreviews.Class,
            VerbTargets = new(["delete", "remove"], ["class"], Priority: 100),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 210,
                    Category = "Class",
                    Command = "delete class",
                    Description = "Moves a class to DeletedClasses, every partial file of it. Drops the "
                                + "validation rules saved for it.",
                    Example = "delete class Employee"
                },
                new()
                {
                    HelpOrder = 270,
                    Category = "RecycleBin",
                    Command = "delete class <class name>",
                    Description = "Moves a class to DeletedClasses.",
                    Example = "delete class Employee"
                },
            ],
        },
        new(IntentType.RestoreClass)
        {
            Run = HandleRestoreClass,
            Preview = CommandPreviews.Class,
            VerbTargets = new(["restore", "recover"], ["class"], Priority: 100),
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 220,
                    Category = "Class",
                    Command = "restore class",
                    Description = "Restores a deleted class.",
                    Example = "restore class Employee"
                },
                new()
                {
                    HelpOrder = 280,
                    Category = "RecycleBin",
                    Command = "restore class <class name>",
                    Description = "Restores a deleted class by name, to the folder it was deleted from.",
                    Example = "restore class Employee"
                },
            ],
        },
        new(IntentType.RestoreLastClass)
        {
            Run = HandleRestoreLastClass,
            VerbTargets = new(["restore"], ["last class"], Priority: 100),
            Help =
            [
                new()
                {
                    HelpOrder = 290,
                    Category = "RecycleBin",
                    Command = "restore last class",
                    Description = "Restores the class deleted most recently, without naming it.",
                    Example = "restore last class"
                },
            ],
        },
        new(IntentType.ListDeletedClasses)
        {
            Run = HandleListDeletedClasses,
            VerbTargets = new(["list", "show"], ["deleted classes"], Priority: 90),
            Help =
            [
                new()
                {
                    HelpOrder = 240,
                    Category = "Class",
                    Command = "list deleted classes",
                    Description = "Lists all deleted classes.",
                    Example = "list deleted classes"
                },
                new()
                {
                    HelpOrder = 300,
                    Category = "RecycleBin",
                    Command = "show deleted classes",
                    Description = "Displays all deleted classes.",
                    Example = "show deleted classes"
                },
            ],
        },
        new(IntentType.RenameClass)
        {
            Run = HandleRenameClass,
            Preview = command => $"{command.ClassName} -> {command.NewClassName}",
            VerbTargets = new(["rename"], ["class"], Priority: 100),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 230,
                    Category = "Class",
                    Command = "rename class",
                    Description = "Renames a class and every reference to it in the workspace (read by the "
                                + "compiler, so a same-named word in a comment or string is left alone). "
                                + "Refuses a name that already exists.",
                    Example = "rename class Employee to Staff"
                },
            ],
        },
        new(IntentType.AddConstructor)
        {
            Run = HandleAddConstructor,
            Preview = CommandPreviews.Class,
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 380,
                    Category = "Methods",
                    Command = "add constructor [with <property>, ...] to <class name>",
                    Description = "Adds a constructor to a class, record or struct. With no list it takes every "
                                + "settable instance property the class declares that is not private, in order; "
                                + "'with Total and Name' takes only those, in that order. Each parameter is "
                                + "assigned to its property. Refused on a static class, an interface, an enum "
                                + "and a positional record, and when the result would not compile.",
                    Example = "add constructor with Total and Name to Order"
                },
            ],
        },
    ];

    // ----- Handlers -------------------------------------------------------

    private static CommandOutcome HandleCreateClass(CommandExecutionContext ctx)
    {
        var command = ctx.Command;

        // A line the parser refused by its kind (`create static class library X` names a project)
        // may have no class name; its reason is the clearer message.
        if (command.Metadata.TryGetValue(ParsedCommand.KindErrorKey, out var parseError)
            && !string.IsNullOrWhiteSpace(parseError))
        {
            Output.Error(parseError);
            return CommandOutcome.Failed;
        }

        if (!ClassValidator.IsValidClassName(command.ClassName))
        {
            Output.Error("Error: Could not determine a valid class name from input.");
            return CommandOutcome.Failed;
        }

        // A kind and modifier C# does not allow together, or a base the kind cannot have: refused
        // before anything is generated, so nothing is written.
        if ((KindRefusal(command) ?? RecordBaseRefusal(ctx)) is { } kindError)
        {
            Output.Error(kindError);
            return CommandOutcome.Failed;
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
            return CommandOutcome.Failed;
        }

        var classErrors = ClassValidator.Validate(classDef, projectTyped);
        if (classErrors.Count > 0)
        {
            foreach (var err in classErrors)
                Output.Line(err);

            // No class was generated, so the command failed.
            return CommandOutcome.Failed;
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

            // An interface, record or struct was named "Class" too.
            Output.Error(ownFile && !isEnum
                ? $"{TypeKindWord.Capital(TypeKindWord.In(existing, name))} '{name}' already exists: {existing}"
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
            return CommandOutcome.Failed;
        }

        // GenerateClass writes a property's Initializer as given, so the default as typed is
        // replaced here by the checked C# expression - or the command is refused, nothing written.
        if (PropertyRefusal(ctx) is { } propertyError)
        {
            Output.Error(propertyError);
            return CommandOutcome.Failed;
        }

        // The initial value add property gives such a property in a project with nullable on
        // (null! for a class, none for an enum or a struct), so it is not CS8618. A struct's
        // properties take none (CS8983).
        if (!command.Kind.IsStruct())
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

        return OutcomeOf(saved);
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
            if (command.Kind.IsStruct())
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

    /// <summary>The C# rule a create command breaks, in the kind's terms, or null when it breaks none.</summary>
    private static string? KindRefusal(ParsedCommand command)
    {
        if (command.Metadata.TryGetValue(ParsedCommand.KindErrorKey, out var parseError)
            && !string.IsNullOrWhiteSpace(parseError))
            return parseError;

        var hasBase = !string.IsNullOrWhiteSpace(command.BaseClass);
        var hasInterface = command.Interfaces.Any(i => !string.IsNullOrWhiteSpace(i));

        if (command.Kind.IsStruct() && hasBase)
            return $"A {command.Kind.Keyword()} cannot inherit from a class; use implements for an interface.";

        if (command.Modifier == TypeModifier.Static && hasBase)
            return "A static class cannot inherit from another class.";

        if (command.Modifier == TypeModifier.Static && hasInterface)
            return "A static class cannot implement an interface.";

        // "create class Tri and add abstract method Area" wrote a concrete Area() with a body: the
        // word abstract was dropped. Only an abstract type can declare one.
        if (command.Modifier != TypeModifier.Abstract && AbstractMethodAsked.IsMatch(command.OriginalSentence ?? string.Empty))
        {
            var kind = command.Kind.Keyword();
            return command.Kind.IsStruct()
                ? $"'{command.ClassName}' is a {kind}, which cannot have an abstract method."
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

    private static CommandOutcome HandleShowClass(CommandExecutionContext ctx)
    {
        // ShowClass prints the class, or the warning that says why not; its return value is a
        // status, and echoing it printed "Class 'Nope' not found." and then "Class not found.".
        return OutcomeOf(ClassValidator.ShowClass(ctx.WorkspaceRoot, ctx.Command.ClassName) == ClassValidator.ClassShown);
    }

    private static CommandOutcome HandleRenameClass(CommandExecutionContext ctx)
    {
        var ok = ClassRenameService.RenameClass(
            ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.NewClassName, out var message, out var warnings);
        Output.Result(ok, message);
        foreach (var warning in warnings)
            Output.Warning(warning);
        return OutcomeOf(ok);
    }

    private static CommandOutcome HandleClassInherit(CommandExecutionContext ctx)
    {
        // implements fills Interfaces; inherits / extends fills BaseClass.
        var interfaces = ctx.Command.Interfaces.Where(i => !string.IsNullOrWhiteSpace(i)).ToList();
        if (interfaces.Count == 0 && string.IsNullOrWhiteSpace(ctx.Command.BaseClass))
        {
            Output.Line("No base class specified.");
            return CommandOutcome.Failed;
        }

        var ok = interfaces.Count > 0
            ? ClassInheritanceService.AddInheritance(
                ctx.WorkspaceRoot, ctx.Command.ClassName, interfaces, interfacesOnly: true, out var message)
            : ClassInheritanceService.AddInheritance(
                ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.BaseClass!, out message);

        Output.Result(ok, message);
        return OutcomeOf(ok);
    }

    private static CommandOutcome HandleDeleteClass(CommandExecutionContext ctx)
    {
        var (deleted, message) = ClassDeletionService.DeleteClass(ctx.WorkspaceRoot, ctx.Command.ClassName);
        Output.Result(deleted, message);
        return OutcomeOf(deleted);
    }

    private static CommandOutcome HandleRestoreClass(CommandExecutionContext ctx)
    {
        var (restored, message) = ClassRestoreService.RestoreClass(ctx.WorkspaceRoot, ctx.Command.ClassName);
        Output.Result(restored, message);
        return OutcomeOf(restored);
    }

    private static CommandOutcome HandleRestoreLastClass(CommandExecutionContext ctx)
    {
        var last = DeletedClassRegistry.GetLast(ctx.WorkspaceRoot);
        if (last == null)
        {
            Output.Warning("No deleted classes to restore.");
            return CommandOutcome.Failed;
        }

        var (restored, message) = ClassRestoreService.RestoreClass(
            ctx.WorkspaceRoot, last.ClassName);
        Output.Result(restored, message);
        return OutcomeOf(restored);
    }

    private static CommandOutcome HandleListDeletedClasses(CommandExecutionContext ctx)
    {
        var entries = DeletedClassListingService.Entries(ctx.WorkspaceRoot);
        if (entries.Count == 0)
        {
            Output.Line(DeletedClassListingService.NoneFound);
            return CommandOutcome.NothingFound;
        }

        Output.List(DeletedClassListingService.Heading, entries, ListLayout.DeletedClasses);
        return CommandOutcome.Succeeded;
    }

    private static CommandOutcome HandleAddConstructor(CommandExecutionContext ctx)
    {
        if (ctx.Command.Metadata.TryGetValue(ParsedCommand.ConstructorErrorKey, out var constructorError))
        {
            Output.Error(constructorError);
            return CommandOutcome.Failed;
        }

        UseDeclaredNames(ctx, member: null);
        var ok = ConstructorService.AddConstructor(
            ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.ConstructorProperties,
            ctx.Command.ConstructorParameterless, out var message, out var notes);
        Output.Line(message);
        foreach (var note in notes)
            Output.Warning(note);
        return OutcomeOf(ok);
    }
}
