using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// list properties, analyze class, analyze project and generate documentation reported success
/// whatever happened - a class not found, no project to analyze, a document not written - so a
/// batch counted them as applied and learning reinforced a reading that had failed.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class HandlerFailureResultTests
{
    private string _workspace = string.Empty;
    private string LastOutput { get; set; } = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        LearnedIntentStore.UseInMemory();
        _workspace = Path.Combine(Path.GetTempPath(), "cg_fail_" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(_workspace, "Alpha");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Alpha.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(dir, "Customer.cs"),
            "namespace Alpha;\n\npublic class Customer\n{\n    public int Id { get; set; }\n}\n");
    }

    [TestCleanup]
    public void Cleanup()
    {
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private void SelectAlpha() =>
        ProjectManager.CurrentProject = new ProjectMetaData
        {
            Success = true,
            ProjectName = "Alpha",
            ProjectPath = Path.Combine(_workspace, "Alpha"),
            CsProjPath = Path.Combine(_workspace, "Alpha", "Alpha.csproj"),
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
    [DataRow("list properties of Nope")]
    [DataRow("analyze class Nope")]
    [DataRow("show validation for Nope")]
    public void A_class_that_is_not_there_is_a_failure(string input)
    {
        SelectAlpha();

        Assert.IsFalse(Run(input), LastOutput);
        StringAssert.Contains(LastOutput, "'Nope' not found");
    }

    [TestMethod]
    [DataRow("list properties of Customer")]
    [DataRow("analyze class Customer")]
    [DataRow("analyze project")]
    [DataRow("generate design document")]
    public void The_same_commands_succeed_when_there_is_something_to_read(string input)
    {
        SelectAlpha();

        Assert.IsTrue(Run(input), LastOutput);
    }

    [TestMethod]
    public void Analyze_project_with_no_project_is_a_failure()
    {
        Assert.IsFalse(Run("analyze project"), LastOutput);
        StringAssert.Contains(LastOutput, "No project selected");
    }

    [TestMethod]
    public void Generate_documentation_that_cannot_be_written_is_a_failure()
    {
        SelectAlpha();
        // A folder where the document would go: the write fails.
        Directory.CreateDirectory(Path.Combine(_workspace, "Alpha", "DesignDocument.md"));

        Assert.IsFalse(Run("generate design document"), LastOutput);
        StringAssert.Contains(LastOutput, "DesignDocument.md");
    }

    [TestMethod]
    public void Generate_documentation_with_no_project_is_a_failure()
    {
        Assert.IsFalse(Run("generate documentation"), LastOutput);
        StringAssert.Contains(LastOutput, "No project selected");
    }
}
