using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using static CodeGenerationEngine.Commands.HandlerHelpers;

namespace CodeGenerationEngine.Commands;

/// <summary>Validation commands.</summary>
public static class ValidationCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        // AI only: the literal phrases recognise it; the mapper has no "validate project" row.
        new(IntentType.ValidateProject)
        {
            Run = HandleValidateProject,
            LiteralPhrases = ["validate project", "check project", "compile project"],
            VerbTargets = new(["validate"], ["project"], Priority: 90) { AiOnly = true },
            Help =
            [
                new()
                {
                    HelpOrder = 680,
                    Category = "Analysis",
                    Command = "validate project",
                    Description = "Compiles every .cs file in the project as one workspace and reports real errors, "
                                + "grouped by .csproj. With no project selected it uses the workspace. "
                                + "Aliases: check project, compile project.",
                    Example = "validate project"
                },
            ],
        },
        new(IntentType.AddValidation)
        {
            Run = HandleAddValidation,
            Preview = CommandPreviews.Validation,
            LiteralPhrases = ["add validation"],
            RecognisedByGuard = true,
            TargetsClass = true,
            VerbatimExtraction = true,
            Help =
            [
                new()
                {
                    HelpOrder = 430,
                    Category = "Validation",
                    Command = "add validation <rule> on <property> in <class name>",
                    Description = "Adds a field-level data rule to a class in plain English. Understands "
                                + "required (or 'should not be blank'), numeric bounds (between, at least, "
                                + "at most, greater/less than, positive, not negative, not zero, whole "
                                + "number), text bounds (length between, at most <n> characters, starts "
                                + "or ends with, contains, uppercase, digits only), named formats (email, "
                                + "URL, phone number, postcode, GUID, IP address, date), relative dates "
                                + "(in the past, in the future, at least <n> years ago, within the last "
                                + "<n> days), must match <regex>, and a list of allowed values. Rules "
                                + "are saved in the workspace (.codegen/validation-rules.json) and are "
                                + "there again in the next session. Refused on an interface.",
                    Example = "add validation must be between 18 and 65 on Age in Employee"
                },
            ],
        },
        new(IntentType.ShowValidation)
        {
            Run = HandleShowValidation,
            LiteralPhrases = ["show validation", "list validation", "view validation"],
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 450,
                    Category = "Validation",
                    Command = "show validation <class name>",
                    Description = "Show data validation rules for a class.",
                    Example = "show validation Employee"
                },
            ],
        },
        new(IntentType.RemoveValidation)
        {
            Run = ctx => RemoveRules(ctx, ValidationCategory.Data, "validation"),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 480,
                    Category = "Validation",
                    Command = "remove validation from <class name>.<property>",
                    Description = "Removes every data rule on a field. Also: remove validation on <property> "
                                + "in <class name>; or remove validation <number> from <class name>, "
                                + "with the number show validation prints.",
                    Example = "remove validation from Employee.Name"
                },
            ],
        },
        new(IntentType.AddBusinessValidation)
        {
            Run = HandleAddBusinessValidation,
            Preview = CommandPreviews.Validation,
            LiteralPhrases = ["add business validation"],
            RecognisedByGuard = true,
            TargetsClass = true,
            VerbatimExtraction = true,
            Help =
            [
                new()
                {
                    HelpOrder = 460,
                    Category = "Validation",
                    Command = "add business validation <rule> in <class name>",
                    Description = "Adds an entity-level business rule, spanning more than one property: "
                                + "comparisons (after, before, must not exceed), required-when, "
                                + "either/or, arithmetic (equals A times B, plus, minus, divided by) and "
                                + "sameness (same as, different from). Refused on an interface.",
                    Example = "add business validation EndDate must be after StartDate in Booking"
                },
            ],
        },
        new(IntentType.ShowBusinessValidation)
        {
            Run = HandleShowBusinessValidation,
            LiteralPhrases = ["show business validation", "list business validation", "view business validation"],
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 470,
                    Category = "Validation",
                    Command = "show business validation <class name>",
                    Description = "Show business rules for a class.",
                    Example = "show business validation Booking"
                },
            ],
        },
        new(IntentType.RemoveBusinessValidation)
        {
            Run = ctx => RemoveRules(ctx, ValidationCategory.Business, "business validation"),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 490,
                    Category = "Validation",
                    Command = "remove business validation <number> from <class name>",
                    Description = "Removes one business rule, by the number show business validation prints. "
                                + "Also: remove business validation from <class name>.<property> removes "
                                + "every business rule that names that field.",
                    Example = "remove business validation 1 from Booking"
                },
            ],
        },
        new(IntentType.GenerateValidator)
        {
            Run = HandleGenerateValidator,
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 440,
                    Category = "Validation",
                    Command = "generate validator",
                    Description = "Generates a validator for a class. Refused on an interface.",
                    Example = "generate validator for Employee"
                },
            ],
        },
        // No phrase reaches it and it has no help ("compile project" is a literal phrase of
        // ValidateProject); it is kept because a ParsedCommand may still carry it, and it runs as
        // validate project.
        new(IntentType.CompileProject)
        {
            Run = HandleValidateProject,
            Hidden = true,
        },
    ];

    // ----- Handlers -------------------------------------------------------

    private static CommandOutcome HandleAddValidation(CommandExecutionContext ctx)
    {
        return AddRules(ctx, ValidationCategory.Data,
            successPrefix: $"Validation added to {ctx.Command.ClassName}" +
                (string.IsNullOrWhiteSpace(ctx.Command.PropertyName)
                    ? "." : $".{ctx.Command.PropertyName}"));
    }

    // Shared by data and business add-commands: parse the rule text through the
    // catalog for the given category and register whatever was recognized.
    private static CommandOutcome AddRules(CommandExecutionContext ctx, ValidationCategory category, string successPrefix)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Warning("No class specified for the validation rule.");
            return CommandOutcome.Failed;
        }

        // A rule on an interface was stored and then had nothing to check: generate validator
        // skipped it, or wrote a partial class beside the interface.
        if (InterfaceImplementers.ValidationRefusalFor(ctx.WorkspaceRoot, ctx.Command.ClassName) is { } refusal)
        {
            Output.Error(refusal);
            return CommandOutcome.Failed;
        }

        if (EnumValueService.MemberEditRefusalFor(ctx.WorkspaceRoot, ctx.Command.ClassName) is { } enumRefusal)
        {
            Output.Error(enumRefusal);
            return CommandOutcome.Failed;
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
            return CommandOutcome.Failed;
        }

        // A rule on a class or property that is not there was accepted and reported as added, and
        // generate validator later skipped it with only a source comment to show for it.
        var className = ctx.Command.ClassName;
        if (!ClassFiles.TryFind(ctx.WorkspaceRoot, className, out var classFile, out var ambiguous))
        {
            Output.Error(ambiguous);
            return CommandOutcome.Failed;
        }

        if (classFile == null)
        {
            Output.Error($"Class '{className}' not found, so the rule was not added."
                + CloseNames.Hint(className, EntityExtractor.ClassNames(ctx.WorkspaceRoot)));
            return CommandOutcome.Failed;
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
                return CommandOutcome.Failed;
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
            return CommandOutcome.Succeeded;
        }

        foreach (var rule in fresh)
            ValidationRegistry.Add(className, rule, ctx.Command.ValidationText);

        Output.Success(successPrefix);
        return CommandOutcome.Succeeded;
    }

    private static CommandOutcome HandleAddBusinessValidation(CommandExecutionContext ctx) =>
        AddRules(ctx, ValidationCategory.Business,
            successPrefix: $"Business rule added to {ctx.Command.ClassName}: {ctx.Command.ValidationText}");

    private static CommandOutcome HandleShowBusinessValidation(CommandExecutionContext ctx) =>
        ShowRules(ctx.WorkspaceRoot, ctx.Command.ClassName, ValidationCategory.Business, "Business rules");

    private static CommandOutcome HandleGenerateValidator(CommandExecutionContext ctx)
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
        return OutcomeOf(EntityExtractor.GenerateValidator(command, ctx.WorkspaceRoot));
    }

    private static CommandOutcome HandleShowValidation(CommandExecutionContext ctx) =>
        ShowRules(ctx.WorkspaceRoot, ctx.Command.ClassName, ValidationCategory.Data, "Validation rules");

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

        // "  1. Required" on the console, as before: a row's cells are joined by a space.
        Output.Table($"{heading} for {className}", ["#", "Rule"],
            [.. rules.Select((rule, i) => (IReadOnlyList<string>)[$"{i + 1}.", rule.Describe()])]);
        return CommandOutcome.Succeeded;
    }

    // Shared by `remove validation` and `remove business validation`: by field, or by the
    // number the matching show command printed. `words` is how the command is spelled.
    private static CommandOutcome RemoveRules(CommandExecutionContext ctx, ValidationCategory category, string words)
    {
        var className = ctx.Command.ClassName;

        if (string.IsNullOrWhiteSpace(className))
        {
            Output.Warning($"No class specified for remove {words}.");
            return CommandOutcome.Failed;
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
                return CommandOutcome.Failed;
            }

            Output.Line($"Removed rule {number} from {className}: {rule.Describe()}");
            RegenerateValidatorAfterRuleRemoval(ctx.WorkspaceRoot, className);
            return CommandOutcome.Succeeded;
        }

        if (!string.IsNullOrWhiteSpace(ctx.Command.PropertyName))
        {
            var property = ctx.Command.PropertyName;
            var removed = ValidationRegistry.RemoveOn(className, category, property);
            if (removed.Count == 0)
            {
                Output.Warning($"No {words} rules on {className}.{property}.");
                return CommandOutcome.Failed;
            }

            Output.Line($"Removed {removed.Count} rule(s) from {className}.{property}: "
                + string.Join("; ", removed.Select(r => r.Describe())));
            RegenerateValidatorAfterRuleRemoval(ctx.WorkspaceRoot, className);
            return CommandOutcome.Succeeded;
        }

        Output.Warning($"Say which rule: remove {words} from {className}.<field>, or "
            + $"remove {words} <number> from {className} with a number from show {words} {className}.");
        return CommandOutcome.Failed;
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
    private static CommandOutcome HandleValidateProject(CommandExecutionContext ctx)
    {
        // The selection first, as ProjectLocator reads it: ctx.CurrentProject is the project the last
        // `create project` made, which `use project` does not change. Neither counts outside the
        // workspace, where a load of another folder leaves them.
        var root = new[] { ProjectManager.CurrentProject?.ProjectPath, ctx.CurrentProject?.ProjectPath }
            .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && PathHelper.IsWithin(path, ctx.WorkspaceRoot))
            ?? ctx.WorkspaceRoot;

        var result = ProjectCompiler.CompileWorkspace(root);

        Output.Line(result.Report());

        return OutcomeOf(result.FileCount > 0 || result.Success);
    }
}
