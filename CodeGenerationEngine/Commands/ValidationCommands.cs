using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Validation commands.</summary>
public static class ValidationCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        // AI only: the literal phrases recognise it; the mapper has no "validate project" row.
        new(IntentType.ValidateProject)
        {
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
    ];
}
