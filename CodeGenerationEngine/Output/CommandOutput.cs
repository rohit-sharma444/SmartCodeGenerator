using CodeGenerationEngine.Helper;

namespace CodeGenerationEngine.Results;

/// <summary>
/// Collects what a command prints as blocks, instead of letting it reach the console.
/// </summary>
/// <remarks>
/// <see cref="Output"/> writes here when a capture is active on the current flow (see
/// <see cref="Capture"/>), and to the console exactly as before when none is.
/// <para>
/// The active collector is held in an <see cref="AsyncLocal{T}"/>, not a static field: it follows
/// the command into any task it starts and does not leak into code running on other flows, unlike
/// the process-wide <c>Console.SetOut</c> swap it is meant to replace.
/// </para>
/// </remarks>
public sealed class CommandOutput
{
    private static readonly AsyncLocal<CommandOutput?> Active = new();

    private readonly List<OutputBlock> _blocks = [];
    private readonly Lock _gate = new();

    /// <summary>
    /// The collector <see cref="Output"/> writes to on this flow, or null - also once its scope has
    /// been disposed. Work started inside a scope copies the collector with its ExecutionContext;
    /// if it writes after the command has finished, nobody reads that collector, so the text goes
    /// to the console rather than vanishing.
    /// </summary>
    public static CommandOutput? Current => Active.Value is { _closed: false } output ? output : null;

    /// <summary>Set when this collector's scope is disposed.</summary>
    private volatile bool _closed;

    /// <summary>
    /// Raised after each block is added, on the thread that added it — for a host that shows a long
    /// command's output as it arrives.
    /// </summary>
    public event Action<OutputBlock>? BlockAdded;

    /// <summary>Everything collected so far, in the order it was written.</summary>
    public IReadOnlyList<OutputBlock> Blocks
    {
        get
        {
            lock (_gate)
                return [.. _blocks];
        }
    }

    /// <summary>
    /// Sends everything <see cref="Output"/> writes on this flow to a new collector until the
    /// returned scope is disposed.
    /// </summary>
    /// <remarks>
    /// Scopes nest: disposing one restores whichever collector (or the console) was active before
    /// it.
    /// </remarks>
    /// <example><code>
    /// using (CommandOutput.Capture(out var output))
    ///     handler.Run();
    /// ConsoleRenderer.Render(output.Blocks);
    /// </code></example>
    public static IDisposable Capture(out CommandOutput output)
    {
        output = new CommandOutput();
        var scope = new Scope(Active.Value, output);
        Active.Value = output;
        return scope;
    }

    public void Add(OutputBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);

        lock (_gate)
            _blocks.Add(block);

        BlockAdded?.Invoke(block);
    }

    public void Success(string text) => Message(OutputRole.Success, text);

    public void Error(string text) => Message(OutputRole.Error, text);

    public void Warning(string text) => Message(OutputRole.Warning, text);

    public void Detail(string text) => Message(OutputRole.Detail, text);

    /// <summary>Ordinary text, in no particular colour.</summary>
    public void Line(string? text = "") => Message(OutputRole.Plain, text);

    public void Message(OutputRole role, string? text) => Add(new MessageBlock(role, text ?? string.Empty));

    public void Code(string heading, string code) => Add(new CodeBlock(heading, code));

    public void Table(
        string heading, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
        => Add(new TableBlock(heading, headers, rows));

    public void List(string heading, IReadOnlyList<string> items, ListLayout layout = ListLayout.Classes)
        => Add(new ListBlock(heading, items, layout));

    /// <remarks>
    /// Dispose scopes in the reverse order they were opened (a <c>using</c> does): disposing an
    /// outer scope first restores the wrong collector. And open one in the method that runs the
    /// command, not in an <c>async</c> helper - an AsyncLocal set inside an async method is undone
    /// when that method returns.
    /// </remarks>
    private sealed class Scope(CommandOutput? previous, CommandOutput own) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            own._closed = true;
            Active.Value = previous;
        }
    }
}
