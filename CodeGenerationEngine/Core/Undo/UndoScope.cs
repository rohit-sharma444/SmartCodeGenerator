namespace CodeGenerationEngine.Core.Undo;

/// <summary>
/// One command's part of the undo history; disposing it ends the command.
/// </summary>
/// <remarks>
/// <see cref="Keep"/> says what <c>save session</c> should write for this command if the journal
/// records it. The caller decides — only it knows whether the command succeeded, and what a
/// replayable form of it is (a typed line, the lines a script ran, a note for an interactive
/// build).
/// </remarks>
public sealed class UndoScope : IDisposable
{
    internal enum Mode { Journaled, Off, Unrecorded, Ignored }

    private readonly UndoJournal _journal;
    private readonly Mode _mode;
    private readonly List<string> _kept = [];
    private readonly List<string> _always = [];
    private bool _ended;

    internal UndoScope(UndoJournal journal, Mode mode)
    {
        _journal = journal;
        _mode = mode;
    }

    /// <summary>The lines a saved session should hold for this command.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="evenIfNothingChanged">Hold them even when the command changed nothing: a script
    /// without "use project A" runs on whatever project is selected then.</param>
    public void Keep(IEnumerable<string> lines, bool evenIfNothingChanged = false)
    {
        var added = lines.ToList();
        _kept.AddRange(added);
        if (evenIfNothingChanged)
            _always.AddRange(added);
    }

    public void Dispose()
    {
        if (_ended)
            return;
        _ended = true;

        switch (_mode)
        {
            case Mode.Journaled:
                _journal.End(_kept, _always);
                break;
            case Mode.Off:
            case Mode.Unrecorded:
                _journal.KeepWithoutEntry(_kept);
                break;
        }
    }
}
