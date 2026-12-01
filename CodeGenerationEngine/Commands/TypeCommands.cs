using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Interface and enum commands.</summary>
public static class TypeCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateInterface)
        {
            Preview = command => command.InterfaceName ?? string.Empty,
            VerbTargets = new(["create", "generate"], ["interface"], Priority: 100),
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 420,
                    Category = "Interfaces",
                    Command = "create interface <interface name>",
                    Description = "Creates a new interface. A name that is I followed by a capital letter (IShape) is kept as typed; "
                        + "any other name is PascalCased and given the I prefix, so Item makes IItem, invoice makes IInvoice, "
                        + "and an all lower case name is always prefixed (ishape makes IIshape - type IShape for that name). "
                        + "The reply names the interface when it differs from what you typed. Refuses a name "
                        + "that already exists. Add, remove, rename and retype members with the commands "
                        + "for properties and methods; they name the classes that implement it. "
                        + "A validation rule or a validator cannot go on an interface.",
                    Example = "create interface IRepository"
                },
            ],
        },
        new(IntentType.CreateEnum)
        {
            Preview = CommandPreviews.Class,
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 150,
                    Category = "Class",
                    Command = "create enum <name> with values <value>, ...",
                    Description = "Creates a new enum with the values you list, split on commas and 'and'. "
                                + "Refuses a repeated value, a keyword, and a name that already exists.",
                    Example = "create enum Status with values Active, Closed, Pending"
                },
            ],
        },
        new(IntentType.AddEnumValue)
        {
            Preview = CommandPreviews.EnumValues,
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 160,
                    Category = "Class",
                    Command = "add value <value> to <enum name>",
                    Description = "Adds a value to an enum, after the last. An enum that numbers its values gives it "
                                + "the next number. Refuses a repeated value, a keyword, and a [Flags] enum.",
                    Example = "add value Archived to Status"
                },
            ],
        },
        new(IntentType.RemoveEnumValue)
        {
            Preview = CommandPreviews.EnumValues,
            RecognisedByGuard = true,
            Help =
            [
                new()
                {
                    HelpOrder = 170,
                    Category = "Class",
                    Command = "remove value <value> from <enum name>",
                    Description = "Removes a value from an enum, then names the code that still uses it.",
                    Example = "remove value Pending from Status"
                },
            ],
        },
    ];
}
