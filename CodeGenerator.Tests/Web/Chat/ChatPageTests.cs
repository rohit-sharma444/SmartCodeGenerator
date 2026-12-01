using CodeGenerationEngine.Results;
using Bunit;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerator.App;
using CodeGenerator.Web.Chat;
using CodeGenerator.Web.Components;
using CodeIntelligence;
using Microsoft.Extensions.DependencyInjection;

namespace CodeGenerator.Tests.Web.Chat;

/// <summary>
/// The page, as a page: that a turn is drawn with the verdict it earned, and that two tabs stay in
/// step.
/// </summary>
/// <remarks>
/// What the session decides is asserted in <c>ChatSessionTests</c> without a renderer. What is
/// here is only what needs one.
/// </remarks>
[TestClass]
[DoNotParallelize]
public class ChatPageTests
{
    [TestMethod]
    public void A_turn_is_drawn_with_its_verdict_class()
    {
        using var context = NewContext();

        var turns = new List<ChatTurn>
        {
            new("list classes", CommandKind.Pipeline, ChatVerdict.Succeeded,
                [new TextBlock("Customer")]),
            new("wibble", CommandKind.Pipeline, ChatVerdict.Unrecognized,
                [new TextBlock("not understood")]),
            new("build app", CommandKind.BuildApp, ChatVerdict.Declined,
                [new TextBlock("Run it from the console.")]),
        };

        var rendered = context.Render<ChatTranscript>(p => p.Add(c => c.Turns, turns));

        Assert.IsNotNull(rendered.Find(".turn-succeeded"));
        Assert.IsNotNull(rendered.Find(".turn-unrecognized"));
        Assert.IsNotNull(rendered.Find(".turn-declined"));
    }

    [TestMethod]
    public void The_input_is_shown_as_it_was_typed()
    {
        using var context = NewContext();

        var rendered = context.Render<ChatTranscript>(p => p.Add(
            c => c.Turns,
            new List<ChatTurn>
            {
                new("Show Class Order", CommandKind.Pipeline, ChatVerdict.Succeeded, [])
            }));

        StringAssert.Contains(rendered.Find(".turn-said").TextContent, "Show Class Order");
    }

    [TestMethod]
    public void A_code_block_is_drawn_as_code_with_a_copy_button()
    {
        using var context = NewContext();

        var rendered = context.Render<ChatTranscript>(p => p.Add(
            c => c.Turns,
            new List<ChatTurn>
            {
                new("show class Order", CommandKind.Pipeline, ChatVerdict.Succeeded,
                    [new CodeBlock("Order", "public class Order { }")])
            }));

        Assert.IsNotNull(rendered.Find("pre.block-code"));
        Assert.IsNotNull(rendered.Find(".block-copy"));
        StringAssert.Contains(rendered.Markup, "public");
    }

    [TestMethod]
    public void A_table_block_is_drawn_as_a_table()
    {
        using var context = NewContext();

        var rendered = context.Render<ChatTranscript>(p => p.Add(
            c => c.Turns,
            new List<ChatTurn>
            {
                new("list properties of Order", CommandKind.Pipeline, ChatVerdict.Succeeded,
                    [new TableBlock(
                        "Properties in Order", ["Type", "Name"], [["int", "Id"]])])
            }));

        Assert.HasCount(2, rendered.FindAll("th"));
        Assert.HasCount(2, rendered.FindAll("td"));
    }

    [TestMethod]
    public void Long_output_is_collapsed_until_asked_for()
    {
        using var context = NewContext();
        var many = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"line {i}"));

        var rendered = context.Render<ChatTranscript>(p => p.Add(
            c => c.Turns,
            new List<ChatTurn>
            {
                new("list classes", CommandKind.Pipeline, ChatVerdict.Succeeded,
                    [new TextBlock(many)])
            }));

        Assert.DoesNotContain("line 199", rendered.Markup);

        rendered.Find(".block-more").Click();

        StringAssert.Contains(rendered.Markup, "line 199");
    }

    [TestMethod]
    public void Short_output_has_no_show_all_button()
    {
        using var context = NewContext();

        var rendered = context.Render<ChatTranscript>(p => p.Add(
            c => c.Turns,
            new List<ChatTurn>
            {
                new("status", CommandKind.Pipeline, ChatVerdict.Succeeded,
                    [new TextBlock("one line")])
            }));

        Assert.IsEmpty(rendered.FindAll(".block-more"));
    }

    [TestMethod]
    public void The_live_region_is_on_the_page_before_the_first_reply()
    {
        // Screen readers do not read content that arrives inside a live region created with it.
        // The transcript only exists once there is a turn, so the first reply was never heard.
        using var context = NewContext(out var session);
        var page = context.Render<ChatPage>();

        var live = page.Find(".chat-scroll");
        Assert.AreEqual("log", live.GetAttribute("role"));
        Assert.AreEqual("polite", live.GetAttribute("aria-live"));
        Assert.IsEmpty(session.Turns, "the region must exist while the welcome is showing");
    }

    [TestMethod]
    public void A_long_list_collapses_and_opens_on_request()
    {
        // show learning became a list block, and a list had no collapse: a long learned list
        // filled the page.
        using var context = NewContext();
        var items = Enumerable.Range(1, 45).Select(i => $"Item{i}  conf=0.5").ToList();

        var rendered = context.Render<ChatTranscript>(p => p.Add(
            c => c.Turns,
            new List<ChatTurn>
            {
                new("show learning", CommandKind.Pipeline, ChatVerdict.Succeeded,
                    [new ListBlock("Learned commands", items)])
            }));

        Assert.HasCount(40, rendered.FindAll(".block-list li"));
        StringAssert.Contains(rendered.Find(".block-more").TextContent, "Show all 45 items");

        rendered.Find(".block-more").Click();

        Assert.HasCount(45, rendered.FindAll(".block-list li"));
        Assert.IsEmpty(rendered.FindAll(".block-more"));
    }

    [TestMethod]
    public void Exit_replaces_the_composer_with_a_closing_view()
    {
        // `exit` left every tab on "Reconnecting to SmartCodeGenerator..." for two minutes, with
        // no word that the session had ended.
        using var context = NewContext(out var session);
        var page = context.Render<ChatPage>();
        session.Send("help").Wait();

        session.Send("exit").Wait();

        page.WaitForAssertion(() =>
        {
            var ended = page.Find(".chat-ended");
            Assert.AreEqual("status", ended.GetAttribute("role"));
            StringAssert.Contains(ended.TextContent, "ended");
            StringAssert.Contains(ended.TextContent, "close this tab");
            Assert.IsEmpty(page.FindAll(".composer"));
            Assert.IsNotEmpty(page.FindAll(".turn"), "the transcript stays readable");
        });
    }

    [TestMethod]
    public void A_second_circuit_repaints_when_the_first_one_sends()
    {
        // Two tabs on one conversation. The session raises Changed; both pages must redraw, or the
        // second tab shows a transcript that stopped growing.
        using var first = NewContext(out var session);
        using var second = NewContext(session);

        var one = first.Render<ChatPage>();
        var two = second.Render<ChatPage>();

        session.Send("help").Wait();

        one.WaitForAssertion(() => Assert.IsNotNull(one.Find(".turn")));
        two.WaitForAssertion(() => Assert.IsNotNull(two.Find(".turn")));
    }

    /// <summary>
    /// The transcript scrolls to the end again when the frame around it changes, not only when a
    /// turn is added.
    /// </summary>
    /// <remarks>
    /// A question band opening above the transcript, or the working bar coming and going below it,
    /// resizes the scrolling box after it was scrolled to the end. The newest answer was then left
    /// 184px below the fold, with the page reporting nothing wrong.
    /// </remarks>
    [TestMethod]
    public void The_transcript_scrolls_to_the_end_again_when_a_question_opens()
    {
        using var context = NewContext(out var session);
        var page = context.Render<ChatPage>();

        session.Send("help").Wait();
        page.WaitForAssertion(() => Assert.IsNotNull(page.Find(".turn")));

        var before = context.JSInterop.Invocations.Count(i => i.Identifier == "chatScrollToEnd");

        var asked = Task.Run(() => session.Ask(SessionQuestion.YesNo("Order and Customer look related?")));

        page.WaitForAssertion(() => Assert.IsNotNull(page.Find(".question")));
        page.WaitForAssertion(() => Assert.IsGreaterThan(
            before, context.JSInterop.Invocations.Count(i => i.Identifier == "chatScrollToEnd")));

        session.Answer(null);
        asked.Wait();
    }

    [TestMethod]
    public void An_unrecognised_turn_offers_what_it_might_have_meant()
    {
        using var context = NewContext();

        var rendered = context.Render<ChatTranscript>(p => p.Add(
            c => c.Turns,
            new List<ChatTurn>
            {
                new("lst classes", CommandKind.Pipeline, ChatVerdict.Unrecognized,
                    [new TextBlock("Command not recognized: 'lst classes'.")])
            }));

        Assert.IsNotEmpty(rendered.FindAll(".turn-chip"));
    }

    [TestMethod]
    public void A_turn_that_worked_offers_nothing()
    {
        using var context = NewContext();

        var rendered = context.Render<ChatTranscript>(p => p.Add(
            c => c.Turns,
            new List<ChatTurn>
            {
                new("list classes", CommandKind.Pipeline, ChatVerdict.Succeeded,
                    [new TextBlock("Customer")])
            }));

        Assert.IsEmpty(rendered.FindAll(".turn-chip"));
    }

    /// <summary>
    /// A chip fills the box. It never runs.
    /// </summary>
    /// <remarks>
    /// One keystroke away and never a surprise execution: these commands write files and run
    /// `dotnet`, and a guess of the tool's about what you meant is not something to act on because
    /// you clicked near it.
    /// </remarks>
    [TestMethod]
    public void A_chip_fills_the_composer_rather_than_running()
    {
        using var context = NewContext();
        string? offered = null;

        var rendered = context.Render<ChatTranscript>(p => p
            .Add(c => c.Turns, new List<ChatTurn>
            {
                new("lst classes", CommandKind.Pipeline, ChatVerdict.Unrecognized,
                    [new TextBlock("Command not recognized: 'lst classes'.")])
            })
            .Add(c => c.OnSuggestion, (string s) => offered = s));

        var chip = rendered.FindAll(".turn-chip")[0];
        var text = chip.TextContent.Trim();

        chip.Click();

        Assert.AreEqual(text, offered);
    }

    /// <summary>
    /// The root of the tree is the workspace the session loaded, not one the sidebar went looking
    /// for on its own.
    /// </summary>
    /// <remarks>
    /// The whole node hangs on one attribute being passed down, and a page that forgot to pass it
    /// still draws a tree — one rooted in a nameless folder. The title is asserted rather than the
    /// count, because every project any other test has registered is in that count too.
    /// </remarks>
    [TestMethod]
    public void The_tree_is_rooted_in_the_workspace_the_session_loaded()
    {
        using var context = NewContext(out var session);

        var project = Path.Combine(session.Root, "Acme.Web");

        Directory.CreateDirectory(project);

        File.WriteAllText(
            Path.Combine(project, "Acme.Web.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        // Declaring the project, because a solution that declares none fails to load and the
        // workspace is then still rooted in the folder — which is what this test would be
        // asserting about instead.
        File.WriteAllText(
            Path.Combine(session.Root, "Acme.slnx"),
            """
            <Solution>
              <Project Path="Acme.Web/Acme.Web.csproj" />
            </Solution>
            """);

        ProjectManager.Register(new ProjectMetaData
        {
            Success = true,
            ProjectName = "Acme.Web",
            ProjectPath = project,
            CsProjPath = Path.Combine(project, "Acme.Web.csproj"),
        });

        session.ShowTree(true);

        var page = context.Render<ChatPage>();
        var root = page.Find(".tree-solution .tree-name");

        Assert.AreEqual(session.Root, root.GetAttribute("title"));

        // A folder was loaded, and there is an unopened solution file sitting in it. The node must
        // say folder: naming that file would be the sidebar deciding what the workspace is.
        StringAssert.Contains(root.TextContent, "Folder '");

        session.Load(Path.Combine(session.Root, "Acme.slnx"));

        page.Render();

        StringAssert.Contains(
            page.Find(".tree-solution .tree-name").TextContent, "Solution 'Acme'");
    }

    /// <summary>
    /// A message whose command throws shows the error and leaves the page usable.
    /// </summary>
    /// <remarks>
    /// The page awaited the session with nothing around it, so an exception from below (the
    /// relationship offer's duplicate-key crash was one) left the event handler and Blazor ended
    /// the circuit: a dead page with no word of why. Here a listener throws once, which is the one
    /// failure a test can force from outside the session.
    /// </remarks>
    [TestMethod]
    public void A_command_that_throws_shows_the_error_and_the_page_stays_usable()
    {
        using var context = NewContext(out var session);
        var page = context.Render<ChatPage>();

        var thrown = false;
        session.Changed += () =>
        {
            if (thrown)
                return;
            thrown = true;
            throw new InvalidOperationException("boom from below");
        };

        page.Find("textarea").Input("help");
        page.Find(".composer-send").Click();

        page.WaitForAssertion(() =>
        {
            var failed = page.Find(".turn-failed");
            StringAssert.Contains(failed.TextContent, "boom from below");
        });

        Assert.IsFalse(session.Running, "the session is not left running");
        page.WaitForAssertion(() => Assert.IsFalse(page.Find("textarea").HasAttribute("disabled")));
    }

    private static BunitContext NewContext(ChatSession? session = null)
    {
        var context = new BunitContext();

        // The copy button is an interop call the strict default refuses, the same reason
        // WorkflowPageTests loosens it.
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        if (session is not null)
            context.Services.AddSingleton(session);

        // What a connected page reports; the composer stays shut until it does. Last: it reads
        // a service, after which bUnit refuses any more.
        context.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", isInteractive: true));

        return context;
    }

    private static BunitContext NewContext(out ChatSession session)
    {
        var root = Path.Combine(Path.GetTempPath(), "cp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);

        session = new ChatSession(
            new Workspace(root, projectPathSet: false), AiLayer.Create(), []);

        return NewContext(session);
    }
}
