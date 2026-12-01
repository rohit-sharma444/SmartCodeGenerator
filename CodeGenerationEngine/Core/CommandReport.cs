namespace CodeGenerationEngine.Core;

/// <summary>
/// What a command that answers in text produced: the text to print, and whether it did what was
/// asked. Printing the text alone left the handler no way to tell a report from a refusal, so it
/// returned success either way.
/// </summary>
public readonly record struct CommandReport(bool Ok, string Text)
{
    public static CommandReport Done(string text) => new(true, text);

    public static CommandReport Failed(string text) => new(false, text);
}
