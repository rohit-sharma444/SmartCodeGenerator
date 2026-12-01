using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;

namespace CodeGenerator.App;

/// <summary>What a command turned out to be, for colouring its whole output.</summary>
internal enum CommandVerdict
{
    /// <summary>It did what was asked.</summary>
    Succeeded,

    /// <summary>It was understood and could not be done.</summary>
    Failed,

    /// <summary>It was not understood at all — nothing was attempted, so nothing failed.</summary>
    Unrecognized,

    /// <summary>It worked and there was nothing to show — "No methods found".</summary>
    NothingFound
}

/// <summary>
/// Colours a command's output by how the command turned out.
/// </summary>
/// <remarks>
/// The requirement is that successful output reads green, a failure red and an unrecognized command
/// or an empty answer amber — except that a warning, error, success or detail line keeps its own
/// colour. That is only possible by capturing: the colour depends on the result, and the result is
/// not known until the command has finished printing.
/// <para>
/// So this captures what a command writes through <see cref="Output"/> as blocks, waits for its
/// verdict, and then writes the blocks. Capturing is the reason <c>build app</c>, <c>batch</c> and
/// <c>demo</c> are deliberately NOT run through here — they show progress as they go, and capturing
/// would hold it back until the end.
/// </para>
/// </remarks>
internal static class CommandColour
{
    /// <summary>
    /// The verdict for a pipeline outcome.
    /// </summary>
    /// <remarks>
    /// Unrecognized is amber rather than red on purpose: the tool did not fail, it simply did not
    /// know the words. Red is reserved for something that was understood and then went wrong, which
    /// is the distinction a user can act on.
    /// </remarks>
    public static CommandVerdict Verdict(bool recognized, bool handled)
    {
        if (handled)
            return CommandVerdict.Succeeded;

        return recognized ? CommandVerdict.Failed : CommandVerdict.Unrecognized;
    }

    /// <summary>
    /// The verdict for a command's outcome: as <see cref="Verdict(bool, bool)"/>, except that an
    /// empty answer is <see cref="CommandVerdict.NothingFound"/> - amber, neither green nor red.
    /// </summary>
    public static CommandVerdict Verdict(bool recognized, CommandOutcome outcome) => outcome switch
    {
        CommandOutcome.Succeeded => CommandVerdict.Succeeded,
        CommandOutcome.NothingFound => CommandVerdict.NothingFound,
        _ => recognized ? CommandVerdict.Failed : CommandVerdict.Unrecognized,
    };

    /// <summary>The role a verdict prints in.</summary>
    public static OutputRole Role(CommandVerdict verdict) => verdict switch
    {
        CommandVerdict.Succeeded => OutputRole.Success,
        CommandVerdict.Failed => OutputRole.Error,
        _ => OutputRole.Warning,
    };

    /// <summary>As <see cref="Run(Func{CommandPrompts, CommandVerdict})"/>, for a command that
    /// never asks the user anything.</summary>
    public static void Run(Func<CommandVerdict> command) => Run(_ => command());

    /// <summary>
    /// Runs <paramref name="command"/>, capturing what it prints through <see cref="Output"/> as
    /// blocks, and then writes them in the colours its verdict earns: each warning, error, success
    /// or detail line in its own colour, and everything else in the verdict's.
    /// </summary>
    /// <remarks>
    /// When colour is off — redirected output, or <c>NO_COLOR</c> — the command runs untouched and
    /// nothing is captured. That matters for more than tidiness: capturing changes *when* output
    /// appears, and a piped script must behave exactly as it always has.
    /// <para>
    /// The blocks are written in a <c>finally</c>, so a command that throws still shows what it
    /// had printed before it did. Losing that would make a crash much harder to diagnose than the
    /// uncoloured version was.
    /// </para>
    /// <para>
    /// Only <see cref="Output"/> is captured; <see cref="Console.Out"/> is left alone. Anything a
    /// command writes to the console directly reaches the screen at once — which is what a question
    /// must do. A question goes through <see cref="CommandPrompts.Ask"/>, which first writes the
    /// output captured so far, so the question still comes after it.
    /// </para>
    /// </remarks>
    public static void Run(Func<CommandPrompts, CommandVerdict> command)
    {
        // Output.ColourEnabled, not a local reading of the environment: it accounts for FORCE_COLOR
        // and for whether a transport could actually be established. Duplicating the rules here is
        // how capturing and colouring would come to disagree — capturing output that then prints
        // uncoloured, which only delays it for nothing.
        if (!Output.ColourEnabled)
        {
            command(CommandPrompts.Live);
            return;
        }

        var verdict = CommandVerdict.Failed;
        var prompts = new CommandPrompts();

        // Opened here, in the method that runs the command, and not in a helper: the collector is
        // an AsyncLocal, and one set inside a method that returns before the command runs is gone.
        var scope = CommandOutput.Capture(out var output);
        prompts.Start(output);

        try
        {
            verdict = command(prompts);
        }
        finally
        {
            scope.Dispose();
            prompts.Finish(Role(verdict));
        }
    }
}

/// <summary>
/// Lets a command that <see cref="CommandColour.Run(Func{CommandPrompts, CommandVerdict})"/> is
/// capturing ask the user something.
/// </summary>
/// <remarks>
/// A question asked while output is being captured would otherwise appear before the output that
/// led to it, with a "still working" spinner drawing over it. <see cref="Ask"/> stops the spinner,
/// writes what was captured so far — in each line's own colour, plain lines in the terminal's,
/// since the verdict is not known yet — and only then asks.
/// </remarks>
internal sealed class CommandPrompts
{
    /// <summary>For a command that is not being captured: a question is simply asked.</summary>
    public static CommandPrompts Live { get; } = new();

    private CommandOutput? _output;

    /// <summary>How many of the captured blocks are already on screen.</summary>
    private int _shown;

    private IDisposable? _working;

    /// <summary>Asks <paramref name="question"/> after everything printed so far.</summary>
    public T Ask<T>(Func<T> question)
    {
        if (_output is null)
            return question();

        StopWorking();
        Show(OutputRole.Plain);

        try
        {
            return question();
        }
        finally
        {
            // The command carries on after the answer, and may go quiet again.
            StartWorking();
        }
    }

    internal void Start(CommandOutput output)
    {
        _output = output;

        // Capturing is exactly why a "still working" indicator belongs here: between pressing
        // Enter and the command finishing, nothing reaches the screen, however long it takes. It
        // draws on the real console, and is stopped before the blocks are written so its line is
        // gone by the time that output lands. It shows nothing unless the command outlasts the delay.
        StartWorking();
    }

    internal void Finish(OutputRole plainRole)
    {
        StopWorking();
        Show(plainRole);
    }

    private void Show(OutputRole plainRole)
    {
        var blocks = _output!.Blocks;

        for (; _shown < blocks.Count; _shown++)
            ConsoleRenderer.Render(blocks[_shown], plainRole);
    }

    private void StartWorking() => _working = Spinner.StartAfter(Spinner.WorkingLabel, Spinner.Threshold);

    /// <summary>Once only: a spinner cannot be disposed twice.</summary>
    private void StopWorking()
    {
        _working?.Dispose();
        _working = null;
    }
}
