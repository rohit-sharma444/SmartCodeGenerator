using CodeGenerationEngine.Commands;
using NaturalLanguageBridge;

namespace CodeGenerator.App;

/// <summary>
/// Runs <see cref="CommandRegistry.Validate"/> once at startup, before the CLI or the chat host
/// (which runs in the same process) takes a command. Each problem is one error line; the tool goes
/// on, because a wrong definition breaks one command, not the others.
/// </summary>
internal static class CommandRegistryCheck
{
    public static void Report(TextWriter error) =>
        Report(error, () => CommandRegistry.Validate(CommandFront.GuardedIntents));

    internal static void Report(TextWriter error, Func<IReadOnlyList<string>> validate)
    {
        IReadOnlyList<string> problems;
        try
        {
            problems = validate();
        }
        catch (Exception ex)
        {
            // A check that throws must not stop the tool; say so once and go on.
            problems = [$"the check could not run: {ex.GetType().Name}: {ex.Message}"];
        }

        foreach (var problem in problems)
            error.WriteLine($"Command registry error: {problem}");
    }
}
