using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Bridge;

/// <summary>
/// A name C# cannot take is refused. It was cut at the first such character and the command ran on
/// what was left: "delete class Order-Line" deleted Order.
/// </summary>
[TestClass]
[DoNotParallelize] // ProjectManager.CurrentProject, the session's class and Console.Out are process-wide.
public sealed class CutClassNameTests
{
    private string _root = string.Empty;
    private ProjectMetaData? _selected;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "cg_cut_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _selected = ProjectManager.CurrentProject;
        ProjectManager.CurrentProject = null;
        File.WriteAllText(Path.Combine(_root, "Shop.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(_root, "Order.cs"), "namespace Shop { public class Order { public int Size { get; set; } } }");
    }

    [TestCleanup]
    public void Cleanup()
    {
        ProjectManager.CurrentProject = _selected;
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private (bool Ok, string Output) Run(string line)
    {
        var output = new StringWriter();
        var console = Console.Out;
        Console.SetOut(output);
        try
        {
            ProjectMetaData? project = null;
            var result = CommandFront.RunDetailed(line, ref project, [], _root, _ => { });
            return (result.Result.Ok, output.ToString());
        }
        finally
        {
            Console.SetOut(console);
        }
    }

    [TestMethod]
    [DataRow("delete class Order-Line", "Order-Line")]
    [DataRow("create class Sales-Tax", "Sales-Tax")]
    [DataRow("create class Sales.Tax with properties Rate decimal", "Sales.Tax")]
    [DataRow("create class Sales/Tax", "Sales/Tax")]
    [DataRow("create class Sales#2", "Sales#2")]
    [DataRow("create record Sales-Tax with properties Rate decimal", "Sales-Tax")]
    [DataRow("create interface Foo-Bar", "Foo-Bar")]
    [DataRow("rename class Order to Very-Good", "Very-Good")]
    [DataRow("add property Total int to Order-Line", "Order-Line")]
    public void A_name_that_would_be_cut_is_refused_and_nothing_changes(string line, string name)
    {
        var before = File.ReadAllText(Path.Combine(_root, "Order.cs"));

        var (ok, output) = Run(line);

        Assert.IsFalse(ok, output);
        StringAssert.Contains(output, $"'{name}' is not a valid");
        Assert.AreEqual(before, File.ReadAllText(Path.Combine(_root, "Order.cs")));
        Assert.HasCount(2, Directory.GetFiles(_root), string.Join(", ", Directory.GetFiles(_root)));
    }

    // The batch preview parses each line itself: it offered "DeleteClass Order" for approval.
    [TestMethod]
    [DataRow("delete class Order-Line", "'Order-Line' is not a valid class name")]
    [DataRow("delete class Order and create class Invoice", "holds 2 commands")]
    public void A_batch_line_that_a_typed_line_refuses_is_not_actionable(string line, string reason)
    {
        var action = BatchCommandDetector.Detect([line], _root).Single();

        Assert.IsFalse(action.IsActionable);
        StringAssert.Contains(action.Note, reason);
    }

    [TestMethod]
    [DataRow("show properties Order.")]
    [DataRow("add validation must be between 1 and 5 on Size in Order")]
    [DataRow("add validation Size must be at least 1 in Order")]
    [DataRow("create class Invoice with properties Number string, Total decimal")]
    [DataRow("create class Point3 : System.ICloneable")]
    public void A_line_with_a_whole_name_still_works(string line)
    {
        var (ok, output) = Run(line);

        Assert.IsTrue(ok, output);
        Assert.DoesNotContain("is not a valid", output);
    }
}
