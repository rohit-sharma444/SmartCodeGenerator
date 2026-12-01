using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Factory;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using CodeGenerationEngine.Service;

namespace CodeGenerationEngine.Commands;

/// <summary>Commands that belong to no group.</summary>
public static class GeneralCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        // The rule is AI only: "help" is a literal phrase, and a mapper row needs two words.
        new(IntentType.Help)
        {
            Run = CommandDefinition.FromBool(HandleHelp),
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

    // ----- Handlers -------------------------------------------------------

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
}
