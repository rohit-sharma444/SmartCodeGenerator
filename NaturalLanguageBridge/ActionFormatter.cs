using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Models;

namespace NaturalLanguageBridge;

/// <summary>
/// Renders a <see cref="DetectedAction"/> as a single line for the review list.
/// Presentation only; kept apart from <see cref="BatchCommandDetector"/> because
/// it is the part most likely to churn. Each command's detail text is its
/// definition's <see cref="CommandDefinition.Preview"/>.
/// </summary>
public static class ActionFormatter
{
    private const int IntentColumnWidth = 14;

    /// <summary>
    /// Formats one detected action. Unactionable lines show the original
    /// sentence and the reason it was skipped.
    /// </summary>
    public static string Format(DetectedAction action)
    {
        if (!action.IsActionable)
            return $"(skipped)  \"{action.Sentence}\"  — {action.Note}";

        // Preview is non-null whenever IsActionable is true; see DetectOne.
        var command = action.Preview!;

        var detail = CommandRegistry.Find(action.Intent)?.Preview?.Invoke(command)
            ?? WithoutDefinition(action.Intent, command);

        return detail.Length == 0
            ? action.Intent.ToString()
            : $"{action.Intent.ToString().PadRight(IntentColumnWidth)} {detail}";
    }

    // The architecture intents with no command definition (nothing runs them, so the batch
    // command never offers them) each carry their own dedicated name field.
    private static string WithoutDefinition(IntentType intent, ParsedCommand command) => intent switch
    {
        IntentType.CreateService => command.ServiceName ?? string.Empty,
        IntentType.CreateRepository => command.RepositoryName ?? string.Empty,
        IntentType.CreateController => command.ControllerName ?? string.Empty,
        IntentType.CreateApi => command.ApiName ?? string.Empty,
        _ => string.Empty
    };
}
