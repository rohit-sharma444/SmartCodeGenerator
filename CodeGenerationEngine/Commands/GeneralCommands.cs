using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Commands that belong to no group.</summary>
public static class GeneralCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        // The rule is AI only: "help" is a literal phrase, and a mapper row needs two words.
        new(IntentType.Help)
        {
            LiteralPhrases = ["help"],
            VerbTargets = new(["help"], ["help"], Priority: 100) { AiOnly = true },
            Help =
            [
                new()
                {
                    HelpOrder = 500,
                    Category = "Utility",
                    Command = "help",
                    Description = "Shows a one-screen overview: a few commands to start with, and every category with its command count.",
                    Example = "help"
                },
                new()
                {
                    HelpOrder = 510,
                    Category = "Utility",
                    Command = "help <topic>",
                    Description = "Shows one category's commands. A topic is any category name 'help' lists, spelled however you like; a command name works too, so 'help approve' explains that command.",
                    Example = "help build app"
                },
                new()
                {
                    HelpOrder = 520,
                    Category = "Utility",
                    Command = "help all",
                    Description = "Every command in one list — the complete catalog, which is what plain 'help' used to print.",
                    Example = "help all"
                },
            ],
        },
    ];
}
