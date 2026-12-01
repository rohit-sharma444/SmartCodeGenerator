using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Factory;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using CodeGenerationEngine.Service;
using static CodeGenerationEngine.Commands.HandlerHelpers;

namespace CodeGenerationEngine.Commands;

/// <summary>Interface and enum commands.</summary>
public static class TypeCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateInterface)
        {
            Run = CommandDefinition.FromBool(HandleCreateInterface),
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
            Run = CommandDefinition.FromBool(HandleCreateEnum),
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
            Run = CommandDefinition.FromBool(HandleAddEnumValue),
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
            Run = CommandDefinition.FromBool(HandleRemoveEnumValue),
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

    // ----- Handlers -------------------------------------------------------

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
}
