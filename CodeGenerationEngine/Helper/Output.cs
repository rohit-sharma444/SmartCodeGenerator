using CodeGenerationEngine.Results;

namespace CodeGenerationEngine.Helper;

/// <summary>The four things output can be, plus plain.</summary>
public enum OutputRole
{
    /// <summary>The terminal's own colour.</summary>
    Plain,

    Success,

    Error,

    Warning,

    Detail
}

/// <summary>
/// The CLI's four output roles.
/// </summary>
/// <remarks>
/// Colour is delivered by whichever mechanism the host understands — see
/// <see cref="ColourDelivery"/>. ANSI escape sequences where virtual-terminal processing is
/// available (every modern terminal, and anything reading a pipe that renders them), Windows
/// console attributes otherwise, and nothing at all when colour is switched off.
/// <para>
/// Lives in the engine, not the CLI, because most of the messages a user reads are printed from
/// here — the CLI cannot be the owner of something CodeGenerationEngine needs to call.
/// </para>
/// <para>
/// Four roles and no more. A screen painted in six colours reads as less considered, not more, so
/// the discipline is the point: anything that is not success, failure, a warning or secondary
/// detail goes through <see cref="Line"/> and stays the terminal's own colour.
/// </para>
/// </remarks>
public static class Output
{
    /// <summary>The no-color.org convention's variable name.</summary>
    private const string NoColourVariable = "NO_COLOR";

    /// <summary>
    /// Asks for colour even when output is redirected.
    /// </summary>
    /// <remarks>
    /// The standard opt-in for a host that captures the stream and renders the escape sequences
    /// itself — the only way the VS Code extension panel could ever show colour, since it spawns the
    /// CLI with a pipe and console attributes cannot cross that boundary.
    /// </remarks>
    private const string ForceColourVariable = "FORCE_COLOR";

    /// <summary>
    /// Whether colour may be used at all.
    /// </summary>
    /// <remarks>
    /// Takes its inputs as parameters rather than reading the console and environment itself, so the
    /// rules can be tested — the test host redirects output, which would otherwise make every case
    /// look the same.
    /// <para>
    /// <paramref name="noColourVariable"/> vetoes on <b>presence</b>, not value: per the convention,
    /// <c>NO_COLOR=0</c> and <c>NO_COLOR=false</c> still mean no colour. It also beats
    /// <paramref name="forceColourVariable"/> — asking for no colour is the stronger request, being
    /// the one a person makes to fix something they are looking at.
    /// </para>
    /// </remarks>
    public static bool ColourAllowed(
        bool outputRedirected, string? noColourVariable, string? forceColourVariable = null)
    {
        if (noColourVariable is not null)
            return false;

        return !outputRedirected || forceColourVariable is not null;
    }

    /// <summary>
    /// The transport actually in force, given that output may be being captured.
    /// </summary>
    /// <remarks>
    /// Takes both as parameters for the reason <see cref="ColourAllowed"/> does: the test host
    /// redirects output, so <see cref="ColourDelivery.Current"/> is <c>None</c> there and the
    /// interesting cases are unreachable from a test that reads the process.
    /// </remarks>
    public static ColourTransport TransportFor(ColourTransport transport, bool suppressed)
        => suppressed ? ColourTransport.None : transport;

    internal static bool Allowed
        => ColourAllowed(
            Console.IsOutputRedirected,
            Environment.GetEnvironmentVariable(NoColourVariable),
            Environment.GetEnvironmentVariable(ForceColourVariable));

    /// <summary>Whether colour was explicitly asked for despite redirection.</summary>
    internal static bool ColourForced
        => Environment.GetEnvironmentVariable(NoColourVariable) is null
           && Environment.GetEnvironmentVariable(ForceColourVariable) is not null;

    /// <summary>
    /// Whether anything will actually be coloured — the question a caller needs before deciding to
    /// buffer output in order to colour it as one block.
    /// </summary>
    /// <remarks>
    /// Follows a test's <see cref="UseTransport"/>, as the writing does: a caller that buffers on
    /// this answer must agree with the colour the buffer is then written in.
    /// </remarks>
    public static bool ColourEnabled => (TransportOverride.Value ?? ColourDelivery.Current) != ColourTransport.None;

    /// <summary>
    /// Whether colour is on, how it is delivered, and if it is off, why — for <c>status</c>.
    /// </summary>
    /// <remarks>
    /// Names the transport as well as the state. "on" alone was not enough to diagnose a terminal
    /// that reported colour as enabled and still rendered white; whether the tool is sending escape
    /// sequences or setting console attributes is the missing half of that answer.
    /// </remarks>
    /// <param name="transport">
    /// Passed in rather than read from <see cref="ColourDelivery.Current"/>, which is decided once
    /// per process. Reading it here would let the explanation contradict its own arguments — saying
    /// colour is on, from parameters, while reporting no transport because the real process is
    /// redirected. A test caught exactly that.
    /// </param>
    public static string Explain(
        bool outputRedirected,
        string? noColourVariable,
        string? forceColourVariable,
        ColourTransport transport)
    {
        if (noColourVariable is not null)
            return $"off (NO_COLOR is set to '{noColourVariable}')";

        if (outputRedirected && forceColourVariable is null)
            return $"off (output is redirected; set {ForceColourVariable} to override)";

        return transport switch
        {
            ColourTransport.Ansi => "on (ANSI escape sequences)",
            ColourTransport.ConsoleAttributes => "on (Windows console attributes)",
            _ => "off (no way to deliver colour to this host)",
        };
    }

    /// <summary>As above, for this process's console.</summary>
    public static string Explain()
        => Explain(
            Console.IsOutputRedirected,
            Environment.GetEnvironmentVariable(NoColourVariable),
            Environment.GetEnvironmentVariable(ForceColourVariable),
            ColourDelivery.Current);

    /// <summary>Something worked: a class written, a rule registered, a green build.</summary>
    public static void Success(string text) => WriteLine(text, OutputRole.Success);

    /// <summary>Something failed.</summary>
    public static void Error(string text) => WriteLine(text, OutputRole.Error);

    /// <summary>Nothing failed, but the user needs to know: a missing store, an unknown command.</summary>
    public static void Warning(string text) => WriteLine(text, OutputRole.Warning);

    /// <summary>
    /// Secondary text — a path, a count, a label.
    /// </summary>
    /// <remarks>
    /// Used sparingly and never for anything the user must read: dark grey is close to invisible on
    /// some terminal themes. Anything essential goes through <see cref="Line"/> instead.
    /// </remarks>
    public static void Detail(string text) => WriteLine(text, OutputRole.Detail);

    /// <summary>Ordinary output, in whatever colour the terminal already is.</summary>
    /// <remarks>
    /// With no argument, an empty line — what <c>Console.WriteLine()</c> writes. A null is an
    /// empty line too, as it is for <c>Console.WriteLine</c>.
    /// </remarks>
    public static void Line(string? text = "") => WriteLine(text ?? string.Empty, OutputRole.Plain);

    /// <summary>A source file under a heading: what <c>show class</c> prints.</summary>
    /// <remarks>
    /// Inside a <see cref="CommandOutput.Capture"/> scope it is one <see cref="CodeBlock"/>, which
    /// a host can draw as code; without one, <see cref="ConsoleRenderer"/> prints it, exactly as
    /// the plain lines it replaces.
    /// </remarks>
    public static void Code(string heading, string code) => Write(new CodeBlock(heading, code));

    /// <summary>
    /// Rows under a heading: what <c>list properties</c> prints. On the console each row is its
    /// cells joined by a space, under <c>heading:</c>; <paramref name="headers"/> are for a host
    /// that draws a table.
    /// </summary>
    public static void Table(
        string heading, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
        => Write(new TableBlock(heading, headers, rows));

    /// <summary>Names under a heading, in <paramref name="layout"/> on the console.</summary>
    public static void List(string heading, IReadOnlyList<string> items, ListLayout layout = ListLayout.Classes)
        => Write(new ListBlock(heading, items, layout));

    private static void Write(OutputBlock block)
    {
        if (CommandOutput.Current is { } output)
        {
            output.Add(block);
            return;
        }

        ConsoleRenderer.Render(block);
    }

    /// <summary>
    /// A message whose colour follows an outcome the caller already knows.
    /// </summary>
    /// <remarks>
    /// Several handlers receive <c>(bool ok, string message)</c> from a service and print the message
    /// unconditionally. A failure here is a <see cref="Warning"/> rather than an <see cref="Error"/>:
    /// the operation did not happen — no such class to delete, say — but nothing is broken.
    /// </remarks>
    public static void Result(bool ok, string message)
    {
        if (ok)
            Success(message);
        else
            Warning(message);
    }

    /// <summary>
    /// Writes text that may span many lines in a single colour, exactly as given.
    /// </summary>
    /// <remarks>
    /// For colouring a whole command's output by its result: the caller has buffered everything the
    /// command printed and now knows the verdict. Written without an added line break because the
    /// captured text already carries its own — appending one would insert a blank line the command
    /// never printed.
    /// <para>
    /// Inside a <see cref="CommandOutput.Capture"/> scope the text becomes one
    /// <see cref="MessageBlock"/> without its final line break, which rendering puts back. Text
    /// that does not end in a line break gains one when rendered.
    /// </para>
    /// </remarks>
    public static void Block(OutputRole role, string text)
    {
        if (CommandOutput.Current is { } output)
        {
            if (text.Length == 0)
                return;

            output.Message(role, TrimOneLineBreak(text));
            return;
        }

        WriteToConsole(text, role, newLine: false);
    }

    private static string TrimOneLineBreak(string text)
    {
        if (text.EndsWith("\r\n", StringComparison.Ordinal))
            return text[..^2];

        return text.EndsWith('\n') ? text[..^1] : text;
    }

    private static void WriteLine(string text, OutputRole role)
    {
        // A command running inside a capture scope reports to its collector, and nothing reaches
        // the console.
        if (CommandOutput.Current is { } output)
        {
            output.Message(role, text);
            return;
        }

        WriteToConsole(text, role, newLine: true);
    }

    /// <summary>
    /// The transport a test asks for in place of <see cref="ColourDelivery.Current"/>, which the
    /// test host can only ever see as <c>None</c>.
    /// </summary>
    private static readonly AsyncLocal<ColourTransport?> TransportOverride = new();

    /// <summary>
    /// Writes as if colour reached the console by <paramref name="transport"/>, until disposed. For
    /// tests: the real transport is decided once per process, from a console the test host does not
    /// have.
    /// </summary>
    internal static IDisposable UseTransport(ColourTransport transport)
    {
        var previous = TransportOverride.Value;
        TransportOverride.Value = transport;
        return new TransportScope(previous);
    }

    private sealed class TransportScope(ColourTransport? previous) : IDisposable
    {
        public void Dispose() => TransportOverride.Value = previous;
    }

    /// <summary>
    /// Writes to the console, whether or not a capture scope is active — the one path both direct
    /// output and <see cref="ConsoleRenderer"/> take, so the two cannot differ by a byte.
    /// </summary>
    internal static void WriteToConsole(string text, OutputRole role, bool newLine)
    {
        switch (TransportFor(TransportOverride.Value ?? ColourDelivery.Current, OutputCapture.Suppressed))
        {
            case ColourTransport.Ansi:
                WritePlain(AnsiCodes.Wrap(text, role), newLine);
                return;

            case ColourTransport.ConsoleAttributes:
                WriteWithAttributes(text, role, newLine);
                return;

            default:
                WritePlain(text, newLine);
                return;
        }
    }

    private static void WritePlain(string text, bool newLine)
    {
        if (newLine)
            Console.WriteLine(text);
        else
            Console.Write(text);
    }

    private static void WriteWithAttributes(string text, OutputRole role, bool newLine)
    {
        var colour = AnsiCodes.ConsoleColourFor(role);

        if (colour is null)
        {
            WritePlain(text, newLine);
            return;
        }

        // The previous colour is restored rather than ResetColor()'d: a terminal with a non-default
        // foreground would otherwise drift to the system default, one line at a time.
        var previous = Console.ForegroundColor;

        try
        {
            Console.ForegroundColor = colour.Value;
            WritePlain(text, newLine);
        }
        finally
        {
            Console.ForegroundColor = previous;
        }
    }
}
