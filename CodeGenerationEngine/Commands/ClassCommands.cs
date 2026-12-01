using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Class commands.</summary>
public static class ClassCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateClass)
        {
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
                    Description = "Creates a record, a struct, or an abstract, static or sealed class. Every "
                                + "create class form works after the kind word ('with properties', 'and methods', "
                                + "'inherits', 'implements'). A record's properties are init-only; a static class's "
                                + "members are static; an abstract class's listed methods are abstract, and a class "
                                + "that inherits it gets an override of each abstract member. Also 'sealed record' "
                                + "and 'abstract record'. Refuses what C# forbids, such as a static struct.",
                    Example = "create record Money with properties Amount decimal and Code string"
                },
            ],
        },
        // AI only: a CommandFront guard recognises inheritance; the mapper has no row for it.
        new(IntentType.ClassInherit)
        {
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
}
