using CodeGenerationEngine.Core;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;
using CodeGenerator.App;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.App;

/// <summary>
/// The CLI prints a command's captured blocks: each warning, error, success or detail line in its
/// own colour, everything else in the colour of the verdict.
/// </summary>
/// <remarks>
/// <see cref="DoNotParallelizeAttribute"/> because each test points <see cref="Console.Out"/>,
/// which is process-global, at a buffer it can read.
/// </remarks>
[TestClass]
[DoNotParallelize]
public sealed class CommandColourRenderingTests
{
    private const string Esc = "\u001b";
    private const string Green = Esc + "[92m";
    private const string Red = Esc + "[91m";
    private const string Amber = Esc + "[93m";
    private const string Grey = Esc + "[90m";
    private const string Reset = Esc + "[0m";
    private static readonly string NL = Environment.NewLine;

    private string _workspace = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        LearnedIntentStore.UseInMemory();
        ValidationRegistry.Clear();
        _workspace = Path.Combine(Path.GetTempPath(), "cg_colour_" + Guid.NewGuid().ToString("N"));

        var dir = Path.Combine(_workspace, "Shop");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Shop.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(dir, "Customer.cs"), """
            namespace Shop;

            public class Customer
            {
                public int Id { get; set; }
                public string Name { get; set; } = "";
                public void Greet() { }
            }
            """);
        File.WriteAllText(Path.Combine(dir, "Order.cs"), """
            namespace Shop;

            public class Order
            {
            }
            """);

        ProjectManager.CurrentProject = new ProjectMetaData
        {
            Success = true,
            ProjectName = "Shop",
            ProjectPath = dir,
            CsProjPath = Path.Combine(dir, "Shop.csproj"),
        };
    }

    [TestCleanup]
    public void Cleanup()
    {
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        ValidationRegistry.Clear();
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    [TestMethod]
    public void A_warning_inside_successful_output_stays_amber_and_the_rest_is_green()
    {
        var text = Printed(ColourTransport.Ansi, () =>
        {
            Output.Line("one");
            Output.Warning("careful");
            Output.Line("two");
            return CommandVerdict.Succeeded;
        });

        Assert.AreEqual(
            Green + "one" + Reset + NL + Amber + "careful" + Reset + NL + Green + "two" + Reset + NL,
            text);
    }

    [TestMethod]
    public void Nothing_found_is_amber()
    {
        var text = Printed(ColourTransport.Ansi, () =>
        {
            Output.Line("No methods found in Order.");
            return CommandVerdict.NothingFound;
        });

        Assert.AreEqual(Amber + "No methods found in Order." + Reset + NL, text);
    }

    [TestMethod]
    public void A_failure_is_red_and_a_warning_inside_it_stays_amber()
    {
        var text = Printed(ColourTransport.Ansi, () =>
        {
            Output.Line("Could not do it.");
            Output.Warning("Check the name.");
            Output.Detail("  path");
            Output.Success("Saved the first part.");
            return CommandVerdict.Failed;
        });

        // The owner's rule: warnings and errors keep their own colour; everything else takes the
        // verdict's. A detail line in grey was close to invisible on some terminal themes, and a
        // green line inside a failure read as if it had worked.
        Assert.AreEqual(
            Red + "Could not do it." + Reset + NL
            + Amber + "Check the name." + Reset + NL
            + Red + "  path" + Reset + NL
            + Red + "Saved the first part." + Reset + NL,
            text);
    }

    [TestMethod]
    public void A_real_command_with_nothing_to_show_renders_amber()
    {
        var text = Printed(ColourTransport.Ansi, () => Pipeline("list methods Order"));

        StringAssert.StartsWith(text, Amber);
        Assert.DoesNotContain(Green, text);
        Assert.DoesNotContain(Red, text);
    }

    [TestMethod]
    public void A_real_command_that_works_renders_green()
    {
        var text = Printed(ColourTransport.Ansi, () => Pipeline("list properties of Customer"));

        StringAssert.Contains(text, "Name");
        StringAssert.StartsWith(text, Green);
        Assert.DoesNotContain(Red, text);
    }

    [TestMethod]
    [DataRow("list classes")]
    [DataRow("list properties of Customer")]
    [DataRow("list methods Order")]
    [DataRow("show class Customer")]
    [DataRow("show class Nobody")]
    [DataRow("list properties of Nobody")]
    [DataRow("frobnicate the widgets")]
    public void With_colour_off_the_output_is_what_the_command_prints_directly(string input)
    {
        using var colour = Output.UseTransport(ColourTransport.None);

        var direct = Printed(() => Pipeline(input));
        Reset_();
        var throughRun = Printed(ColourTransport.None, () => Pipeline(input));

        Assert.IsFalse(string.IsNullOrEmpty(direct));
        Assert.AreEqual(direct, throughRun);
    }

    [TestMethod]
    public void Output_printed_before_a_throw_is_still_shown_in_red()
    {
        var previous = Console.Out;
        using var writer = new StringWriter();

        try
        {
            Console.SetOut(writer);
            using var colour = Output.UseTransport(ColourTransport.Ansi);

            Assert.ThrowsExactly<InvalidOperationException>(() =>
                CommandColour.Run(() =>
                {
                    Output.Line("got this far");
                    throw new InvalidOperationException("boom");
                }));
        }
        finally
        {
            Console.SetOut(previous);
        }

        Assert.AreEqual(Red + "got this far" + Reset + NL, writer.ToString());
    }

    [TestMethod]
    public void A_question_asked_mid_command_appears_after_the_output_before_it_and_before_the_answer()
    {
        var events = new List<string>();
        var previous = Console.Out;
        using var writer = new StringWriter();

        try
        {
            Console.SetOut(writer);
            using var colour = Output.UseTransport(ColourTransport.Ansi);

            CommandColour.Run(prompts =>
            {
                Output.Warning("before");
                var answer = prompts.Ask(() =>
                {
                    Console.WriteLine("Run it?");

                    // What the user sees at the moment input is read.
                    events.Add(writer.ToString());
                    return true;
                });
                Assert.IsTrue(answer);
                Output.Line("after");
                return CommandVerdict.Succeeded;
            });
        }
        finally
        {
            Console.SetOut(previous);
        }

        Assert.AreEqual(Amber + "before" + Reset + NL + "Run it?" + NL, events.Single());
        Assert.AreEqual(
            Amber + "before" + Reset + NL + "Run it?" + NL + Green + "after" + Reset + NL,
            writer.ToString());
    }

    [TestMethod]
    public void Console_out_is_not_swapped_while_the_command_runs()
    {
        var previous = Console.Out;
        using var writer = new StringWriter();
        TextWriter? seen = null;

        try
        {
            Console.SetOut(writer);
            using var colour = Output.UseTransport(ColourTransport.Ansi);

            CommandColour.Run(() =>
            {
                seen = Console.Out;
                return CommandVerdict.Succeeded;
            });

            Assert.AreSame(Console.Out, seen);
        }
        finally
        {
            Console.SetOut(previous);
        }
    }

    [TestMethod]
    public void Code_table_and_list_blocks_take_the_verdict_colour()
    {
        var previous = Console.Out;
        using var writer = new StringWriter();

        try
        {
            Console.SetOut(writer);
            using var colour = Output.UseTransport(ColourTransport.Ansi);

            ConsoleRenderer.Render(
                [new TableBlock("Properties in X", ["Type", "Name"], [["int", "Id"]]), new TextBlock("t")],
                OutputRole.Success);
        }
        finally
        {
            Console.SetOut(previous);
        }

        Assert.AreEqual(
            Green + "Properties in X:" + Reset + NL + Green + "  int Id" + Reset + NL + Green + "t" + Reset + NL,
            writer.ToString());
    }

    private CommandVerdict Pipeline(string input)
    {
        var project = ProjectManager.CurrentProject;
        var outcome = new NaturalLanguagePipeline().Handle(input, ref project, [], _workspace, _ => { });

        if (!outcome.Recognized)
            Output.Line(UnrecognizedCommand.Describe(input, CommandSuggester.Closest(input)));

        return CommandColour.Verdict(outcome.Recognized, outcome.Outcome);
    }

    /// <summary>Puts the session back between two runs of one command in one test.</summary>
    private static void Reset_() => SessionContext.Clear();

    private static string Printed(ColourTransport transport, Func<CommandVerdict> command)
    {
        using var colour = Output.UseTransport(transport);

        return Printed(() => CommandColour.Run(command));
    }

    private static string Printed(Func<CommandVerdict> command) => Printed(() => { command(); });

    private static string Printed(Action action)
    {
        var previous = Console.Out;
        using var writer = new StringWriter();

        try
        {
            Console.SetOut(writer);
            action();
        }
        finally
        {
            Console.SetOut(previous);
        }

        return writer.ToString();
    }
}
