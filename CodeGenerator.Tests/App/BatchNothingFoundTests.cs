using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerator.App;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.App;

/// <summary>
/// A batch line that finds nothing is not a failure: the batch carries on and nothing is rolled
/// back.
/// </summary>
[TestClass]
[DoNotParallelize]   // redirects Console.In and Console.Out
public sealed class BatchNothingFoundTests
{
    private string _workspace = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        LearnedIntentStore.UseInMemory();
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        _workspace = Path.Combine(Path.GetTempPath(), "cg_batchnf_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_workspace);
        File.WriteAllText(Path.Combine(_workspace, "Book.cs"),
            "namespace S;\npublic class Book\n{\n    public string Title { get; set; } = string.Empty;\n}\n");
    }

    [TestCleanup]
    public void Cleanup()
    {
        SessionContext.Clear();
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    [TestMethod]
    public void A_line_that_found_nothing_is_applied_and_the_batch_carries_on()
    {
        // Three lines, a blank line to end the block, then one approval for each.
        var typed = "add property Pages int to Book\nlist methods of Book\nadd property Isbn string to Book\n\ny\ny\ny\n";
        var said = new StringWriter();
        var (originalIn, originalOut) = (Console.In, Console.Out);
        Console.SetIn(new StringReader(typed));
        Console.SetOut(said);
        IReadOnlyList<string> applied;
        try
        {
            ProjectMetaData? project = null;
            applied = new BatchCommand().Handle(ref project, [], _workspace, _ => { }, new NaturalLanguagePipeline());
        }
        finally
        {
            Console.SetIn(originalIn);
            Console.SetOut(originalOut);
        }

        var output = said.ToString();
        StringAssert.Contains(output, "No methods found.", "the middle line must have run and found nothing");
        StringAssert.Contains(output, "Done. 3 applied, 0 failed, 0 rolled back", output);
        Assert.HasCount(3, applied);

        var book = File.ReadAllText(Path.Combine(_workspace, "Book.cs"));
        StringAssert.Contains(book, "Pages", "the line before the empty answer must not be rolled back");
        StringAssert.Contains(book, "Isbn", "the line after the empty answer must have run");
    }
}
