using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Factory;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using CodeGenerationEngine.Service;

namespace CodeGenerationEngine.Commands;

/// <summary>Learning commands.</summary>
public static class LearningCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.ShowLearning)
        {
            Run = CommandDefinition.FromBool(ctx => ctx.Report(HandleShowLearning())),
            LiteralPhrases = ["show learning", "list learning", "view learning"],
            Help =
            [
                new()
                {
                    HelpOrder = 720,
                    Category = "Learning",
                    Command = "show learning",
                    Description = "Lists learned command signatures and their confidence, then the phrasings to review: "
                                + "each line that was not understood, paired with the next command that worked. "
                                + "Writes that list to .codegen/phrase-candidates.tsv. Aliases: list learning, view learning.",
                    Example = "show learning"
                },
            ],
        },
        new(IntentType.ResetLearning)
        {
            Run = CommandDefinition.FromBool(_ => HandleResetLearning()),
            LiteralPhrases = ["reset learning", "clear learning", "forget learning"],
            Help =
            [
                new()
                {
                    HelpOrder = 730,
                    Category = "Learning",
                    Command = "reset learning",
                    Description = "Clears the learned command memory and the phrasings kept for review. "
                                + "Aliases: clear learning, forget learning.",
                    Example = "reset learning"
                },
            ],
        },
    ];

    // ----- Handlers -------------------------------------------------------

    // Nothing found only when there is neither a learned command nor a phrasing to review.
    private static CommandOutcome HandleShowLearning()
    {
        var entries = LearnedIntentStore.Current.Entries
            .OrderByDescending(e => e.Confidence)
            .ToList();

        if (entries.Count == 0)
        {
            Output.Line("No learned commands yet.");
        }
        else
        {
            Output.List("Learned commands",
            [
                .. entries.Select(entry =>
                    $"{entry.Intent,-22} conf={entry.Confidence:0.00} " +
                    $"(+{entry.SuccessCount}/-{entry.FailureCount})  [{entry.Signature}]")
            ]);
        }

        var reviewed = ShowPhraseCandidates();
        return entries.Count == 0 && !reviewed ? CommandOutcome.NothingFound : CommandOutcome.Succeeded;
    }

    /// <summary>
    /// The phrasings typed that were not understood, each with what the next, working command
    /// showed it meant - and the review file a person copies the right ones out of.
    /// </summary>
    private static bool ShowPhraseCandidates()
    {
        var review = PhraseCandidates.Review();
        if (review.Count == 0)
            return false;

        Output.Line($"Phrasings to review ({review.Count})");
        Output.Line("--------------------------------");
        foreach (var line in review)
            Output.Line($"{line.Intent,-22} x{line.Count,-3} \"{line.Phrase}\"   e.g. {line.Example}");

        var file = PhraseCandidates.WriteReviewFile();
        if (file is not null)
            Output.Line($"Written to {file}");

        Output.Line();
        return true;
    }

    private static bool HandleResetLearning()
    {
        LearnedIntentStore.Current.Reset();
        LearnedIntentStore.Save();
        PhraseCandidates.Clear();
        Output.Line("Learned command memory cleared.");
        return true;
    }
}
