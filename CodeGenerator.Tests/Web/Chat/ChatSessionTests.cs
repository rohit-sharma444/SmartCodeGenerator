using CodeGenerationEngine.Results;
using CodeGenerationEngine.Helper;
using CodeGenerator.App;
using CodeGenerator.Web.Chat;
using CodeIntelligence;

namespace CodeGenerator.Tests.Web.Chat;

/// <summary>
/// One message in, one turn out.
/// </summary>
/// <remarks>
/// <see cref="DoNotParallelizeAttribute"/> for two reasons that both bite: <c>OutputCapture</c>
/// swaps <c>Console.Out</c>, which is process-global and refuses to nest, and every command runs
/// against the static <c>ProjectManager</c>.
/// </remarks>
[TestClass]
[DoNotParallelize]
public class ChatSessionTests
{
    // Each session's undo journal copies the workspace to %TEMP% on its first command, and only
    // End deletes the copy; a test that never ends its session left one behind on every run.
    private readonly List<ChatSession> _sessions = [];

    [TestCleanup]
    public void EndSessions()
    {
        foreach (var session in _sessions)
            session.End();
    }

    [TestMethod]
    public async Task A_command_that_worked_reads_as_succeeded()
    {
        var session = NewSession(out _);

        await session.Send("help");

        Assert.HasCount(1, session.Turns);
        Assert.AreEqual(ChatVerdict.Succeeded, session.Turns[0].Verdict);
        Assert.AreEqual(CommandKind.Help, session.Turns[0].Kind);
        Assert.IsNotEmpty(session.Turns[0].Blocks);
    }

    [TestMethod]
    public async Task Words_the_tool_does_not_know_read_as_unrecognized()
    {
        var session = NewSession(out _);

        await session.Send("wibble the frobnicator");

        Assert.AreEqual(ChatVerdict.Unrecognized, session.Turns[0].Verdict);
    }

    [TestMethod]
    public async Task The_input_is_kept_exactly_as_it_was_typed()
    {
        var session = NewSession(out _);

        await session.Send("  Show Class Order  ");

        Assert.AreEqual("  Show Class Order  ", session.Turns[0].Input);
    }

    [TestMethod]
    public async Task Build_app_batch_and_demo_are_declined_and_never_attempted()
    {
        var session = NewSession(out _);

        foreach (var input in new[] { "build app", "build app: a shop", "batch", "demo" })
        {
            await session.Send(input);

            var turn = session.Turns[^1];

            Assert.AreEqual(ChatVerdict.Declined, turn.Verdict, $"{input} should be declined");
            Assert.IsInstanceOfType<TextBlock>(turn.Blocks[0]);
            StringAssert.Contains(
                ((TextBlock)turn.Blocks[0]).Text, "console",
                $"the decline for {input} must say where to run it");
        }
    }

    [TestMethod]
    public async Task Show_relationships_draws_the_workspace_relationships_in_the_turn()
    {
        // It fell through to the pipeline, which does not know it: "Not understood", and a
        // "Did you mean" offering the very words typed.
        var session = NewSession(out var workspace);
        File.WriteAllText(Path.Combine(workspace.Root, "Author.cs"),
            "namespace S { public class Author { public int Id { get; set; } } }");
        File.WriteAllText(Path.Combine(workspace.Root, "Book.cs"),
            "namespace S { public class Book { public int Id { get; set; } "
            + "public int AuthorId { get; set; } public Author Author { get; set; } } }");

        await session.Send("show relationships");

        var turn = session.Turns[^1];
        Assert.AreEqual(ChatVerdict.Succeeded, turn.Verdict);
        Assert.AreEqual(CommandKind.ShowRelationships, turn.Kind);

        var drawn = turn.Blocks.OfType<RelationshipsBlock>().Single();
        var book = drawn.Sources.Single(s => s.Name == "Book");
        CollectionAssert.AreEqual(new[] { "Author" }, book.Targets.ToArray());
    }

    [TestMethod]
    public async Task Show_relationships_in_an_empty_workspace_says_there_is_nothing_to_relate()
    {
        var session = NewSession(out _);

        await session.Send("show relationships");

        var turn = session.Turns[^1];
        Assert.AreNotEqual(ChatVerdict.Unrecognized, turn.Verdict);
        Assert.IsEmpty(turn.Blocks.OfType<RelationshipsBlock>());
        StringAssert.Contains(
            string.Join("\n", turn.Blocks.OfType<TextBlock>().Select(b => b.Text)), "No classes");
    }

    [TestMethod]
    public async Task Chat_inside_the_chat_is_declined()
    {
        var session = NewSession(out _);

        await session.Send("chat");

        Assert.AreEqual(ChatVerdict.Declined, session.Turns[0].Verdict);
    }

    [TestMethod]
    public async Task Exit_ends_the_session_without_leaving_a_turn()
    {
        var session = NewSession(out _);

        await session.Send("exit");

        Assert.IsTrue(session.Ended);
        Assert.IsEmpty(session.Turns);
    }

    [TestMethod]
    public async Task Clear_empties_the_transcript_but_not_the_history()
    {
        var session = NewSession(out _);

        await session.Send("help");
        await session.Send("clear");

        Assert.IsEmpty(session.Turns);
        Assert.Contains("help", session.History);
    }

    [TestMethod]
    public async Task A_command_is_recorded_in_history_and_clear_is_not()
    {
        var session = NewSession(out _);

        await session.Send("help");
        await session.Send("clear");
        await session.Send("cls");

        Assert.HasCount(1, session.History);
        Assert.AreEqual("help", session.History[0]);
    }

    [TestMethod]
    public async Task Every_send_raises_changed_so_both_tabs_repaint()
    {
        var session = NewSession(out _);
        var raised = 0;

        session.Changed += () => raised++;

        await session.Send("help");

        Assert.IsGreaterThan(0, raised);
    }

    [TestMethod]
    public async Task A_command_that_throws_becomes_a_failed_turn_rather_than_a_dead_session()
    {
        // Nothing in the catalog is guaranteed to throw, so this asserts the property that
        // matters: whatever happens, Console.Out comes back and the session still works.
        var session = NewSession(out _);
        var before = Console.Out;

        await session.Send("show class \0illegal");

        Assert.AreSame(before, Console.Out);
        Assert.HasCount(1, session.Turns);

        await session.Send("help");

        Assert.HasCount(2, session.Turns);
    }

    [TestMethod]
    public void Loading_a_folder_records_a_turn_that_names_the_new_root()
    {
        var session = NewSession(out _);
        var other = Path.Combine(Path.GetTempPath(), "cs-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(other, "Api"));
        File.WriteAllText(
            Path.Combine(other, "Api", "Api.csproj"),
            """<Project Sdk="Microsoft.NET.Sdk"></Project>""");

        var load = session.Load(other);

        Assert.IsTrue(load.Ok);
        Assert.AreEqual(other, session.Root);
        Assert.HasCount(1, session.Turns);
        StringAssert.Contains(((TextBlock)session.Turns[0].Blocks[0]).Text, other);
    }

    [TestMethod]
    public void Loading_a_path_that_is_not_there_reports_it_and_keeps_the_root()
    {
        var session = NewSession(out var workspace);
        var before = workspace.Root;

        var load = session.Load(Path.Combine(before, "nowhere-at-all"));

        Assert.IsFalse(load.Ok);
        Assert.AreEqual(before, session.Root);
        Assert.AreEqual(ChatVerdict.Failed, session.Turns[0].Verdict);
    }

    /// <summary>
    /// A command typed here is in the file the console reads.
    /// </summary>
    /// <remarks>
    /// One history, both surfaces. The in-memory list is shared already, so the console up-arrow
    /// finds it for the rest of the session; the file is what makes that survive a restart, and
    /// it is the same file <c>CommandLineEditor</c> appends to.
    /// </remarks>
    [TestMethod]
    public async Task A_command_typed_here_is_in_the_history_the_console_reads()
    {
        var session = NewSession(out var workspace);

        await session.Send("help");

        Assert.Contains("help", CommandHistoryFile.ReadLines(workspace.HistoryPath));
    }

    private static string TextOf(ChatTurn turn) =>
        string.Join(Environment.NewLine, turn.Blocks.OfType<TextBlock>().Select(b => b.Text));

    [TestMethod]
    public async Task Undo_in_the_chat_reverses_a_command_and_says_so()
    {
        var session = NewSession(out var workspace);
        var book = Path.Combine(workspace.Root, "Book.cs");
        File.WriteAllText(book, "namespace S { public class Book { } }");

        await session.Send("add property Pages int to Book");
        StringAssert.Contains(File.ReadAllText(book), "Pages");
        Assert.IsTrue(session.CanUndo);
        Assert.AreEqual("add property Pages int to Book", session.NextUndoLabel);

        await session.Send("undo");

        Assert.AreEqual("namespace S { public class Book { } }", File.ReadAllText(book));
        StringAssert.Contains(TextOf(session.Turns[^1]), "Undid: add property Pages int to Book");
        Assert.IsTrue(session.CanRedo);
        Assert.IsFalse(session.CanUndo);
    }

    [TestMethod]
    public async Task Loading_another_workspace_starts_a_new_history()   // Review Focus 5
    {
        var session = NewSession(out var workspace);
        var book = Path.Combine(workspace.Root, "Book.cs");
        File.WriteAllText(book, "namespace S { public class Book { } }");
        await session.Send("add property Pages int to Book");

        var other = Path.Combine(Path.GetTempPath(), "cs-other-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(other);
        session.Load(other);

        Assert.IsFalse(session.CanUndo);
        await session.Send("undo");
        StringAssert.Contains(File.ReadAllText(book), "Pages", "the old folder is not touched");
        StringAssert.Contains(TextOf(session.Turns[^1]), "Nothing to undo.");
    }

    // M8: what was typed comes first, and the lines it ran say they are the script's, not yours.
    [TestMethod]
    public async Task Run_shows_what_was_typed_then_one_turn_per_script_line()
    {
        var session = NewSession(out var workspace);
        File.WriteAllText(Path.Combine(workspace.Root, "Book.cs"), "namespace S { public class Book { } }");
        File.WriteAllText(Path.Combine(workspace.Root, "two.cgs"),
            "# two\nadd property Pages int to Book\nadd property Title string to Book\n");

        await session.Send("run two");

        Assert.HasCount(3, session.Turns);
        Assert.AreEqual("run two", session.Turns[0].Input);
        Assert.IsNull(session.Turns[0].Label);
        StringAssert.Contains(TextOf(session.Turns[0]), "Ran 2 commands from two.cgs.");
        Assert.AreEqual("add property Pages int to Book", session.Turns[1].Input);
        Assert.AreEqual("Line 2", session.Turns[1].Label);
        Assert.AreEqual("Line 3", session.Turns[2].Label);
        Assert.AreEqual(ChatVerdict.Succeeded, session.Turns[2].Verdict);
        Assert.AreEqual("run two", session.NextUndoLabel);
    }

    [TestMethod]
    public async Task A_failing_run_in_the_chat_puts_everything_back()
    {
        var session = NewSession(out var workspace);
        var book = Path.Combine(workspace.Root, "Book.cs");
        File.WriteAllText(book, "namespace S { public class Book { } }");
        File.WriteAllText(Path.Combine(workspace.Root, "bad.cgs"),
            "add property Pages int to Book\nadd property Pages int to Ghost\n");

        await session.Send("run bad");

        Assert.AreEqual(ChatVerdict.Failed, session.Turns[0].Verdict);
        StringAssert.Contains(TextOf(session.Turns[0]), "Line 2 failed. Everything the script did was put back.");
        Assert.AreEqual("namespace S { public class Book { } }", File.ReadAllText(book));
    }

    [TestMethod]
    public async Task Save_session_in_the_chat_writes_what_the_chat_did()
    {
        var session = NewSession(out var workspace);
        File.WriteAllText(Path.Combine(workspace.Root, "Book.cs"), "namespace S { public class Book { } }");

        await session.Send("add property Pages int to Book");
        await session.Send("save session chat");

        StringAssert.Contains(TextOf(session.Turns[^1]), "Saved 1 command to chat.cgs.");
        CollectionAssert.AreEqual(new[] { "add property Pages int to Book" },
            File.ReadAllLines(Path.Combine(workspace.Root, "chat.cgs")).Skip(1).ToArray());
    }

    // Nothing found is not a failure: the run carries on, nothing is put back, and save session
    // keeps every line the run ran. (A command that changes nothing has no undo entry of its own,
    // so the line is kept here as part of a run that did change something.)
    [TestMethod]
    public async Task A_run_in_the_chat_carries_on_past_a_line_that_found_nothing()
    {
        var session = NewSession(out var workspace);
        var book = Path.Combine(workspace.Root, "Book.cs");
        File.WriteAllText(book, "namespace S { public class Book { } }");
        File.WriteAllText(Path.Combine(workspace.Root, "look.cgs"),
            "list methods of Book\nadd property Pages int to Book\n");

        await session.Send("run look");
        await session.Send("save session chat");

        StringAssert.Contains(TextOf(session.Turns[1]), "No methods found.");
        Assert.AreEqual(ChatVerdict.Succeeded, session.Turns[0].Verdict, TextOf(session.Turns[0]));
        StringAssert.Contains(TextOf(session.Turns[0]), "Ran 2 commands from look.cgs.");
        StringAssert.Contains(File.ReadAllText(book), "Pages");
        CollectionAssert.AreEqual(new[] { "list methods of Book", "add property Pages int to Book" },
            File.ReadAllLines(Path.Combine(workspace.Root, "chat.cgs")).Skip(1).ToArray());
    }

    [TestMethod]
    public async Task A_missing_script_is_one_failed_turn()
    {
        var session = NewSession(out _);

        await session.Send("run nope");

        Assert.HasCount(1, session.Turns);
        Assert.AreEqual(ChatVerdict.Failed, session.Turns[0].Verdict);
        StringAssert.Contains(TextOf(session.Turns[0]), "No script at nope.cgs.");
    }

    private ChatSession NewSession(out Workspace workspace)
    {
        var root = Path.Combine(Path.GetTempPath(), "cs-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);

        workspace = new Workspace(root, projectPathSet: false);

        var session = new ChatSession(workspace, AiLayer.Create(), []);
        _sessions.Add(session);
        return session;
    }
}
