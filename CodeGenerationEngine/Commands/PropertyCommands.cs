using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Property commands.</summary>
public static class PropertyCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateProperty)
        {
            Preview = CommandPreviews.Property,
            VerbTargets = new(["add", "create"], ["property"], Priority: 100),
            RecognisedByGuard = true,
            TargetsClass = true,
            VerbatimExtraction = true,
            Help =
            [
                new()
                {
                    HelpOrder = 310,
                    Category = "Properties",
                    Command = "add property",
                    Description = "Adds a property to a class or an interface. On an interface it names the "
                                + "classes that implement it and now lack the property. Add 'default <value>' "
                                + "or '= <value>' for a default, and readonly, private, static or required "
                                + "(the C# keyword) before the word property: 'add readonly property Id int to Order'.",
                    Example = "add property Name string to Employee"
                },
            ],
        },
        new(IntentType.ListProperties)
        {
            VerbTargets = new(["list", "show"], ["properties"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 330,
                    Category = "Properties",
                    Command = "show properties <class name>",
                    Description = "Lists all properties in a class.",
                    Example = "show properties of Employee"
                },
                new()
                {
                    HelpOrder = 340,
                    Category = "Properties",
                    Command = "list properties <class name>",
                    Description = "Lists all properties in a class.",
                    Example = "list properties of Employee"
                },
            ],
        },
        new(IntentType.DeleteProperty)
        {
            Preview = CommandPreviews.Property,
            VerbTargets = new(["delete", "remove"], ["property"], Priority: 100),
            RecognisedByGuard = true,
            TargetsClass = true,
            VerbatimExtraction = true,
            Help =
            [
                new()
                {
                    HelpOrder = 320,
                    Category = "Properties",
                    Command = "remove property",
                    Description = "Removes a property from a class or an interface, with the validation rules "
                                + "saved for it, and writes the class's validator again. On an interface it "
                                + "names the implementers it left as they were.",
                    Example = "remove property Name from Employee"
                },
            ],
        },
        // AI only: a CommandFront guard reads "rename property <old> to <new>"; the mapper has no row.
        new(IntentType.RenameProperty)
        {
            VerbTargets = new(["rename"], ["property"], Priority: 100) { AiOnly = true },
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 350,
                    Category = "Properties",
                    Command = "rename property <old> to <new> in <class name>",
                    Description = "Renames a property on a class or an interface. Aliases: field for property; "
                                + "on/of for in.",
                    Example = "rename property Name to FullName in Employee"
                },
            ],
        },
        new(IntentType.ChangePropertyType)
        {
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 360,
                    Category = "Properties",
                    Command = "change type of <property> to <type> in <class name>",
                    Description = "Changes a property's type to any C# type (int, decimal?, List<string>). "
                                + "An initial value that still compiles for the new type is kept; one that does "
                                + "not, and an attribute that only suits text, is removed. The command "
                                + "refuses a change it cannot make safely. Works on interfaces too. "
                                + "Also: retype property <property> to <type> in <class name>.",
                    Example = "change type of Pages to int in Book"
                },
            ],
        },
    ];
}
