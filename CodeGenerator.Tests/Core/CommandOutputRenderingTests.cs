using CodeGenerationEngine.Core;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// Real commands, run twice through <see cref="CommandFront.Run"/>: once printing to the console,
/// once inside a <see cref="CommandOutput.Capture"/> scope. Inside the scope nothing may reach the
/// console, and rendering what was captured must give back the console text byte for byte.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class CommandOutputRenderingTests
{
    private string _workspace = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        LearnedIntentStore.UseInMemory();
        ValidationRegistry.Clear();
        _workspace = Path.Combine(Path.GetTempPath(), "cg_render_" + Guid.NewGuid().ToString("N"));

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

    private (bool Ok, string Text) RunToConsole(string input)
    {
        var project = ProjectManager.CurrentProject;
        var previous = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);

        try
        {
            return (CommandFront.Run(input, ref project, [], _workspace, _ => { }), writer.ToString());
        }
        finally
        {
            Console.SetOut(previous);
        }
    }

    private (bool Ok, string Leaked, IReadOnlyList<OutputBlock> Blocks) RunCaptured(string input)
    {
        var project = ProjectManager.CurrentProject;
        var previous = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);

        try
        {
            using (CommandOutput.Capture(out var output))
            {
                var ok = CommandFront.Run(input, ref project, [], _workspace, _ => { });
                return (ok, writer.ToString(), output.Blocks);
            }
        }
        finally
        {
            Console.SetOut(previous);
        }
    }

    private static string Render(IReadOnlyList<OutputBlock> blocks)
    {
        var previous = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);

        try
        {
            ConsoleRenderer.Render(blocks);
        }
        finally
        {
            Console.SetOut(previous);
        }

        return writer.ToString();
    }

    [TestMethod]
    [DataRow("list classes", "Customer")]
    [DataRow("list properties of Customer", "string Name")]
    [DataRow("show class Customer", "public void Greet()")]
    [DataRow("list methods Customer", "Greet")]
    [DataRow("list properties of Order", "Order")]
    [DataRow("show class Nobody", "Nobody")]
    [DataRow("list validation for Customer", "Customer")]
    public void A_captured_command_prints_nothing_and_renders_back_to_the_same_text(
        string input, string expected)
    {
        using var colour = Output.UseTransport(ColourTransport.None);

        var direct = RunToConsole(input);
        var captured = RunCaptured(input);

        // The direct run printed what the command is known to print, so the comparison is not
        // between two empty strings.
        StringAssert.Contains(direct.Text, expected);

        Assert.AreEqual(direct.Ok, captured.Ok);
        Assert.AreEqual(string.Empty, captured.Leaked, "Output reached the console inside a capture scope.");
        Assert.AreEqual(direct.Text, Render(captured.Blocks));
    }

    [TestMethod]
    public void A_captured_command_renders_back_to_the_same_coloured_text()
    {
        using var colour = Output.UseTransport(ColourTransport.Ansi);

        // A class that does not exist: a warning, so the colour codes are really there.
        var direct = RunToConsole("show class Nobody");
        var captured = RunCaptured("show class Nobody");

        StringAssert.Contains(direct.Text, "\u001b[");
        Assert.AreEqual(string.Empty, captured.Leaked);
        Assert.AreEqual(direct.Text, Render(captured.Blocks));
    }
}
