using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using static CodeGenerationEngine.Commands.HandlerHelpers;

namespace CodeGenerationEngine.Commands;

/// <summary>Property commands.</summary>
public static class PropertyCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateProperty)
        {
            Run = HandleCreateProperty,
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
            Run = HandleListProperties,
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
            Run = HandleDeleteProperty,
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
            Run = HandleRenameProperty,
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
                    Description = "Renames a property on a class or an interface, the same property on the classes "
                                + "that implement or inherit it, every reference in the workspace, and the validation "
                                + "rules on it. Aliases: field for property; on/of for in.",
                    Example = "rename property Name to FullName in Employee"
                },
            ],
        },
        new(IntentType.ChangePropertyType)
        {
            Run = HandleChangePropertyType,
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
                                + "Also: retype property <property> to <type> in <class name>. "
                                + "The class can come before the type: change type of Pages in Book to int.",
                    Example = "change type of Pages to int in Book"
                },
            ],
        },
    ];

    // ----- Handlers -------------------------------------------------------

    private static CommandOutcome HandleListProperties(CommandExecutionContext ctx)
    {
        // Found the way the edit commands find it: the selected project's class, and a name two
        // files share refused.
        if (!ClassFiles.TryFindToRead(ctx.WorkspaceRoot, ctx.Command.ClassName, out var file, out var ambiguous))
        {
            Output.Error(ambiguous);
            return CommandOutcome.Failed;
        }

        if (file == null)
        {
            Output.Warning($"Class '{ctx.Command.ClassName}' not found.");
            return CommandOutcome.Failed;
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
            return CommandOutcome.NothingFound;
        }

        Output.Table($"Properties in {className}", ["Type", "Name"],
            [.. properties.Select(p => (IReadOnlyList<string>)[p.Type, p.Name])]);
        return CommandOutcome.Succeeded;
    }

    private static CommandOutcome HandleCreateProperty(CommandExecutionContext ctx)
    {
        if (ctx.Command.Metadata.TryGetValue(ParsedCommand.PropertyErrorKey, out var propertyError))
        {
            Output.Error(propertyError);
            return CommandOutcome.Failed;
        }

        UseDeclaredNames(ctx, member: null);
        var ok = ClassPropertyService.AddProperty(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.PropertyName, ctx.Command.PropertyType,
            ctx.Command.PropertyModifiers, ctx.Command.PropertyDefault, out var message);
        Output.Line(message);
        if (ok)
            WarnOfImplementersLacking(ctx, ctx.Command.PropertyName);
        return OutcomeOf(ok);
    }

    private static CommandOutcome HandleDeleteProperty(CommandExecutionContext ctx)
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
            var named = RefreshValidators(ctx, ctx.Command.ClassName, "was removed");
            WarnOfUsers(ctx, ctx.Command.PropertyName, "Property", "removed", named);
            WarnOfStillRequired(ctx, ctx.Command.PropertyName);
            WarnOfImplementers(ctx, $"any {ctx.Command.PropertyName} declared there stays, no longer part of the interface.");
        }

        return OutcomeOf(ok);
    }

    private static CommandOutcome HandleRenameProperty(CommandExecutionContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Line("No class specified for the property rename.");
            return CommandOutcome.Failed;
        }

        if (string.IsNullOrWhiteSpace(ctx.Command.PropertyName)
            || string.IsNullOrWhiteSpace(ctx.Command.NewPropertyName))
        {
            Output.Line("Both the current and the new property name are required.");
            return CommandOutcome.Failed;
        }

        UseDeclaredNames(ctx, member: "Property");

        var result = ClassPropertyRenameService.Rename(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.PropertyName, ctx.Command.NewPropertyName);

        Output.Line(result.Message);
        foreach (var warning in result.Warnings)
            Output.Warning(warning);

        if (result.Ok)
        {
            // Rules are rewritten for every class of the family; a rule that cannot be is named.
            foreach (var cls in result.RenamedClasses)
                foreach (var text in ValidationRuleRename.Rename(cls, ctx.Command.PropertyName, ctx.Command.NewPropertyName))
                    Output.Warning($"Validation rule \"{text}\" on {cls} still names {ctx.Command.PropertyName}; "
                        + $"remove it and add it again for {ctx.Command.NewPropertyName}.");

            foreach (var cls in result.RenamedClasses)
                RefreshValidators(ctx, cls, $"was renamed to {ctx.Command.NewPropertyName}");
        }

        return OutcomeOf(result.Ok);
    }

    private static CommandOutcome HandleChangePropertyType(CommandExecutionContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Line("No class specified for the type change.");
            return CommandOutcome.Failed;
        }

        UseDeclaredNames(ctx, member: "Property");

        var ok = ClassPropertyTypeService.ChangeType(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.PropertyName, ctx.Command.PropertyType, out var message);
        Output.Line(message);
        if (ok)
        {
            var named = RefreshValidators(ctx, ctx.Command.ClassName, $"is now {ctx.Command.PropertyType}");

            // A member computed from it, or code elsewhere reading it, was written for the old type
            // (`int Total => Qty * 2` after Qty became long is CS0266). The validators just
            // regenerated or named are not repeated.
            WarnOfUsers(ctx, ctx.Command.PropertyName, "Property", $"changed to {ctx.Command.PropertyType}", named);
            WarnOfImplementers(ctx, $"change {ctx.Command.PropertyName} to {ctx.Command.PropertyType} there as well, or that code will not compile.");
        }

        return OutcomeOf(ok);
    }

    // After a property is removed, renamed or retyped: a validator generated earlier still reads it
    // as it was. generate validator's file is rebuilt from the current rules and properties; a
    // built app's .Generated.cs cannot be (see StaleValidators), so it is named.
    // Returns the validator files it dealt with, so the users-of warning does not name them again.
    private static List<string> RefreshValidators(CommandExecutionContext ctx, string className, string change)
    {
        var handled = new List<string>();

        var regenerated = StaleValidators.Regenerate(ctx.WorkspaceRoot, className);
        if (regenerated != null)
        {
            Output.Line($"Validator regenerated: {regenerated}");
            handled.Add(regenerated);
        }

        if (StaleValidators.AppValidatorWarning(
                ctx.WorkspaceRoot, className, ctx.Command.PropertyName, change) is { } warning)
        {
            Output.Warning(warning);
            handled.AddRange(StaleValidators.AppValidatorsReading(ctx.WorkspaceRoot, className, ctx.Command.PropertyName)
                .Select(f => Path.Combine(ctx.WorkspaceRoot, f)));
        }

        return handled;
    }
}
