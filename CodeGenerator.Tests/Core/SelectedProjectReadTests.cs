using System.Text.RegularExpressions;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// The read commands each found a class their own way: list properties and analyze class searched
/// the whole workspace and took the first file, list methods took the first under the workspace
/// root, and show class searched the folder ABOVE the selected project. With Alpha and Beta both
/// holding a Customer and Beta selected, they showed Alpha's. They now find the class the way the
/// edit commands do: in the selected project, refusing a name two files share.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SelectedProjectReadTests
{
    private string _workspace = string.Empty;
    private string LastOutput { get; set; } = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        LearnedIntentStore.UseInMemory();
        ValidationRegistry.Clear();
        _workspace = Path.Combine(Path.GetTempPath(), "cg_reads_" + Guid.NewGuid().ToString("N"));

        // Alpha sorts first, so "the first file of the name" is Alpha's.
        Write("Alpha", """
            namespace Alpha;

            public class Customer
            {
                public int Id { get; set; }
                public string AlphaOnly { get; set; } = "";
                public void AlphaWork() { }
                public void AlphaMore() { }
            }
            """);

        // Another class declared before Customer: analyze class took the first declaration.
        Write("Beta", """
            namespace Beta;

            public class CustomerNote
            {
                public string Text { get; set; } = "";
            }

            public class Customer
            {
                public int Id { get; set; }
                public string BetaOnly { get; set; } = "";
                public void BetaWork() { }
            }
            """);
    }

    private void Write(string project, string customer)
    {
        var dir = Path.Combine(_workspace, project);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, project + ".csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(dir, "Customer.cs"), customer);
    }

    [TestCleanup]
    public void Cleanup()
    {
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        ValidationRegistry.Clear();
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private void SelectBeta() =>
        ProjectManager.CurrentProject = new ProjectMetaData
        {
            Success = true,
            ProjectName = "Beta",
            ProjectPath = Path.Combine(_workspace, "Beta"),
            CsProjPath = Path.Combine(_workspace, "Beta", "Beta.csproj"),
        };

    private bool Run(string input)
    {
        ProjectMetaData? project = ProjectManager.CurrentProject;
        var original = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try { return CommandFront.Run(input, ref project, [], _workspace, _ => { }); }
        finally
        {
            Console.SetOut(original);
            LastOutput = writer.ToString();
        }
    }

    [TestMethod]
    [DataRow("list properties of Customer", "BetaOnly", "AlphaOnly")]
    [DataRow("list methods Customer", "BetaWork", "AlphaWork")]
    [DataRow("show class Customer", "BetaOnly", "AlphaOnly")]
    public void Read_commands_show_the_selected_projects_class(string input, string beta, string alpha)
    {
        SelectBeta();

        Assert.IsTrue(Run(input), LastOutput);

        StringAssert.Contains(LastOutput, beta);
        Assert.DoesNotContain(alpha, LastOutput, LastOutput);
    }

    [TestMethod]
    public void Analyze_class_analyzes_the_named_declaration_in_the_selected_project()
    {
        SelectBeta();

        Assert.IsTrue(Run("analyze class Customer"), LastOutput);

        // Beta's Customer: two properties and one method. Alpha's has two methods; CustomerNote
        // (declared first in Beta's file) has one property and none.
        StringAssert.Matches(LastOutput, new Regex(@"^Class: Customer\r?$", RegexOptions.Multiline));
        StringAssert.Matches(LastOutput, new Regex(@"^Properties\s*: 2\r?$", RegexOptions.Multiline));
        StringAssert.Matches(LastOutput, new Regex(@"^Methods\s*: 1\r?$", RegexOptions.Multiline));
    }

    [TestMethod]
    public void Add_validation_finds_a_property_only_the_selected_projects_class_has()
    {
        SelectBeta();

        Assert.IsTrue(Run("add validation required on BetaOnly in Customer"), LastOutput);
        Assert.IsTrue(Run("show validation for Customer"), LastOutput);
        StringAssert.Contains(LastOutput, "BetaOnly");
    }

    [TestMethod]
    [DataRow("list properties of Customer")]
    [DataRow("list methods Customer")]
    [DataRow("show class Customer")]
    [DataRow("analyze class Customer")]
    [DataRow("show validation for Customer")]
    [DataRow("add validation required on Id in Customer")]
    public void With_no_project_selected_two_files_of_the_name_are_refused_and_named(string input)
    {
        Assert.IsFalse(Run(input), LastOutput);

        StringAssert.Contains(LastOutput, Path.Combine("Alpha", "Customer.cs"));
        StringAssert.Contains(LastOutput, Path.Combine("Beta", "Customer.cs"));
        Assert.DoesNotContain("AlphaOnly", LastOutput, LastOutput);
        Assert.DoesNotContain("BetaOnly", LastOutput, LastOutput);
    }

    /// <summary>
    /// `validate project` read only the project the last `create project` made, which `use project`
    /// does not change, and which stays when another folder is loaded.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Validate_project_checks_the_selected_project(bool select)
    {
        File.WriteAllText(Path.Combine(_workspace, "Alpha", "Broken.cs"), "public class Broken { Missing x; }");
        var alpha = new ProjectMetaData { Success = true, ProjectPath = Path.Combine(_workspace, "Alpha") };

        if (select)
            SelectBeta();

        ProjectMetaData? created = alpha;
        var workspace = select ? _workspace : Path.Combine(_workspace, "Beta");

        var original = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try { CommandFront.Run("validate project", ref created, [], workspace, _ => { }); }
        finally { Console.SetOut(original); }

        Assert.DoesNotContain("Missing", writer.ToString(), writer.ToString());
    }
}
