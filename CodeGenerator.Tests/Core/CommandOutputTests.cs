using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// <see cref="Output"/> writes to a <see cref="CommandOutput"/> inside a capture scope, and to the
/// console exactly as it always did outside one.
/// </summary>
/// <remarks>
/// <see cref="DoNotParallelizeAttribute"/> because these swap <see cref="Console.Out"/>, which is
/// process-global.
/// </remarks>
[TestClass]
[DoNotParallelize]
public sealed class CommandOutputTests
{
    private const string Esc = "\u001b";

    private static readonly string NL = Environment.NewLine;

    private static string Console_(Action write)
    {
        var previous = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);

        try
        {
            write();
        }
        finally
        {
            Console.SetOut(previous);
        }

        return writer.ToString();
    }

    private static void WriteEveryRole()
    {
        Output.Success("done");
        Output.Error("broke");
        Output.Warning("careful");
        Output.Detail("aside");
        Output.Line("plain");
        Output.Line();
        Output.Result(false, "refused");
    }

    // ---- (1) No capture scope: the console text is what it was before. ----

    [TestMethod]
    [DataRow(ColourTransport.None)]
    [DataRow(ColourTransport.ConsoleAttributes)]
    public void Without_a_scope_and_without_escape_codes_each_role_is_its_text_and_a_line_break(
        ColourTransport transport)
    {
        string text;

        using (Output.UseTransport(transport))
            text = Console_(WriteEveryRole);

        Assert.AreEqual(
            "done" + NL + "broke" + NL + "careful" + NL + "aside" + NL + "plain" + NL + NL + "refused" + NL,
            text);
    }

    [TestMethod]
    public void Without_a_scope_and_with_escape_codes_each_role_is_wrapped_in_its_colour()
    {
        string text;

        using (Output.UseTransport(ColourTransport.Ansi))
            text = Console_(WriteEveryRole);

        Assert.AreEqual(
            Esc + "[92mdone" + Esc + "[0m" + NL
            + Esc + "[91mbroke" + Esc + "[0m" + NL
            + Esc + "[93mcareful" + Esc + "[0m" + NL
            + Esc + "[90maside" + Esc + "[0m" + NL
            + "plain" + NL
            + NL
            + Esc + "[93mrefused" + Esc + "[0m" + NL,
            text);
    }

    [TestMethod]
    public void Without_a_scope_a_block_is_written_as_given_with_no_added_line_break()
    {
        string plain;
        string coloured;

        using (Output.UseTransport(ColourTransport.None))
            plain = Console_(() => Output.Block(OutputRole.Success, "a" + NL + "b" + NL));

        using (Output.UseTransport(ColourTransport.Ansi))
            coloured = Console_(() => Output.Block(OutputRole.Error, "a" + NL));

        Assert.AreEqual("a" + NL + "b" + NL, plain);
        Assert.AreEqual(Esc + "[91ma" + NL + Esc + "[0m", coloured);
    }

    [TestMethod]
    public void Suppression_still_removes_colour_without_a_scope()
    {
        // OutputCapture's suppression keeps working: the chat still captures that way in this step.
        string text;

        using (Output.UseTransport(ColourTransport.Ansi))
        using (var capture = OutputCapture.Start())
        {
            Output.Success("done");
            text = capture.Text;
        }

        Assert.AreEqual("done" + NL, text);
    }

    // ---- (2) Inside a scope: nothing reaches the console; blocks carry role and text. ----

    [TestMethod]
    public void Inside_a_scope_nothing_reaches_the_console_and_each_write_is_a_block_in_order()
    {
        CommandOutput? output = null;

        var text = Console_(() =>
        {
            using (CommandOutput.Capture(out output))
                WriteEveryRole();
        });

        Assert.AreEqual(string.Empty, text);
        CollectionAssert.AreEqual(
            new OutputBlock[]
            {
                new MessageBlock(OutputRole.Success, "done"),
                new MessageBlock(OutputRole.Error, "broke"),
                new MessageBlock(OutputRole.Warning, "careful"),
                new MessageBlock(OutputRole.Detail, "aside"),
                new MessageBlock(OutputRole.Plain, "plain"),
                new MessageBlock(OutputRole.Plain, ""),
                new MessageBlock(OutputRole.Warning, "refused"),
            },
            output!.Blocks.ToArray());
    }

    [TestMethod]
    public void Disposing_the_scope_sends_output_back_to_the_console()
    {
        CommandOutput? output = null;

        var text = Console_(() =>
        {
            using (CommandOutput.Capture(out output))
                Output.Line("captured");

            Output.Line("printed");
        });

        Assert.AreEqual("printed" + NL, text);
        Assert.HasCount(1, output!.Blocks);
        Assert.IsNull(CommandOutput.Current);
    }

    [TestMethod]
    public void Scopes_nest_and_the_inner_one_restores_the_outer()
    {
        using var outerScope = CommandOutput.Capture(out var outer);
        Output.Line("one");

        using (CommandOutput.Capture(out var inner))
        {
            Output.Line("two");
            Assert.AreSame(inner, CommandOutput.Current);
            CollectionAssert.AreEqual(
                new OutputBlock[] { new MessageBlock(OutputRole.Plain, "two") }, inner.Blocks.ToArray());
        }

        Output.Line("three");

        Assert.AreSame(outer, CommandOutput.Current);
        CollectionAssert.AreEqual(
            new[] { "one", "three" },
            outer.Blocks.Cast<MessageBlock>().Select(b => b.Text).ToArray());
    }

    [TestMethod]
    public async Task The_scope_follows_the_command_into_a_task_it_starts()
    {
        using var scope = CommandOutput.Capture(out var output);

        await Task.Run(() => Output.Warning("from the pool"));

        CollectionAssert.AreEqual(
            new OutputBlock[] { new MessageBlock(OutputRole.Warning, "from the pool") },
            output.Blocks.ToArray());
    }

    [TestMethod]
    public void A_scope_does_not_capture_another_flow()
    {
        // The reason for AsyncLocal over Console.SetOut: a page rendering on another thread while a
        // command runs must not have its writes collected into the command.
        using var scope = CommandOutput.Capture(out var output);

        // A dedicated thread, not Task.Run: Task.Wait can run a queued task inline on the waiting
        // thread, which is inside the scope.
        CommandOutput? seenElsewhere = output;
        var other = new Thread(() => seenElsewhere = CommandOutput.Current);
        var elsewhere = ExecutionContext.SuppressFlow();

        try
        {
            other.Start();
        }
        finally
        {
            elsewhere.Undo();
        }

        other.Join();
        Assert.IsNull(seenElsewhere);
        Assert.AreSame(output, CommandOutput.Current);
    }

    [TestMethod]
    public void Work_that_outlives_its_scope_writes_to_the_console_not_a_dead_collector()
    {
        // Work started inside a scope copies the collector with its ExecutionContext. If it writes
        // after the command has finished, nobody reads that collector any more: the text must
        // reach the console instead of vanishing.
        var later = new ManualResetEventSlim();
        Thread? worker;
        CommandOutput output;

        using (CommandOutput.Capture(out output))
        {
            worker = new Thread(() =>
            {
                later.Wait();
                Output.Line("written after the command");
            });
            worker.Start();
        }

        var console = Console_(() =>
        {
            later.Set();
            worker.Join();
        });

        Assert.AreEqual("written after the command" + NL, console);
        Assert.IsEmpty(output.Blocks);
    }

    [TestMethod]
    public void BlockAdded_reports_each_block_as_it_is_written()
    {
        var seen = new List<OutputBlock>();

        using (CommandOutput.Capture(out var output))
        {
            output.BlockAdded += seen.Add;
            Output.Success("first");
            output.Code("Order", "class Order { }");
        }

        CollectionAssert.AreEqual(
            new OutputBlock[]
            {
                new MessageBlock(OutputRole.Success, "first"),
                new CodeBlock("Order", "class Order { }"),
            },
            seen);
    }

    [TestMethod]
    public void Inside_a_scope_a_block_loses_one_final_line_break_and_rendering_puts_it_back()
    {
        CommandOutput? output = null;
        var text = "a" + NL + "b" + NL;

        var printed = Console_(() =>
        {
            using (CommandOutput.Capture(out output))
            {
                Output.Block(OutputRole.Success, text);
                Output.Block(OutputRole.Error, string.Empty);
            }
        });

        Assert.AreEqual(string.Empty, printed);
        CollectionAssert.AreEqual(
            new OutputBlock[] { new MessageBlock(OutputRole.Success, "a" + NL + "b") },
            output!.Blocks.ToArray());

        using (Output.UseTransport(ColourTransport.None))
            Assert.AreEqual(text, Console_(() => ConsoleRenderer.Render(output.Blocks)));
    }

    // ---- ConsoleRenderer ----

    [TestMethod]
    [DataRow(ColourTransport.None)]
    [DataRow(ColourTransport.Ansi)]
    public void Rendering_captured_messages_reproduces_what_was_printed_directly(ColourTransport transport)
    {
        using var colour = Output.UseTransport(transport);

        var direct = Console_(WriteEveryRole);

        CommandOutput? output;
        using (CommandOutput.Capture(out output))
            WriteEveryRole();

        var rendered = Console_(() => ConsoleRenderer.Render(output.Blocks));

        Assert.AreEqual(direct, rendered);
        Assert.AreNotEqual(string.Empty, rendered);
    }

    [TestMethod]
    public void Rendering_inside_a_scope_still_reaches_the_console()
    {
        CommandOutput? output = null;

        var text = Console_(() =>
        {
            using (CommandOutput.Capture(out output))
                ConsoleRenderer.Render(new MessageBlock(OutputRole.Plain, "shown"));
        });

        Assert.AreEqual("shown" + NL, text);
        Assert.HasCount(0, output!.Blocks);
    }

    [TestMethod]
    public void Code_table_and_list_render_in_the_console_layouts_of_show_list_properties_and_list_classes()
    {
        var text = Console_(() => ConsoleRenderer.Render(new OutputBlock[]
        {
            new CodeBlock("Order", "public class Order" + NL + "{" + NL + "}"),
            new TableBlock("Properties in Order", ["Type", "Name"], [["int", "Id"], ["string", "Name"]]),
            new ListBlock("Classes in Shop", ["Customer", "Order"]),
            new TextBlock("as printed"),
        }));

        Assert.AreEqual(
            NL + "----- Order -----" + NL + NL + "public class Order" + NL + "{" + NL + "}" + NL + NL
            + "Properties in Order:" + NL + "  int Id" + NL + "  string Name" + NL
            + NL + "Classes in Shop" + NL + "--------------------------------" + NL + "Customer" + NL
            + "Order" + NL + NL
            + "as printed" + NL,
            text);
    }

    [TestMethod]
    public void CommandResult_is_ok_unless_it_failed()
    {
        Assert.IsTrue(new CommandResult(CommandOutcome.Succeeded, []).Ok);
        Assert.IsTrue(new CommandResult(CommandOutcome.NothingFound, []).Ok);
        Assert.IsFalse(new CommandResult(CommandOutcome.Failed, []).Ok);
    }
}
