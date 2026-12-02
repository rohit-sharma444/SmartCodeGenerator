using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Undo;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>rename property / rename method through the CLI path: family, references and rules.</summary>
[TestClass]
[DoNotParallelize]
public sealed class MemberRenameCommandTests
{
    private const string OrderSource =
        "namespace Shop { public class Order { public string Number { get; set; } = \"\"; public void Ship() { } } }";

    private const string ServiceSource =
        "namespace Shop { public class OrderService { public string Read(Order o) { o.Ship(); return o.Number; } } }";

    private string _workspace = string.Empty;
    private string LastOutput { get; set; } = string.Empty;
    private string Shop => Path.Combine(_workspace, "Shop");

    [TestInitialize]
    public void Setup()
    {
        SessionContext.Clear();
        LearnedIntentStore.UseInMemory();
        ValidationRegistry.Clear();
        _workspace = Path.Combine(Path.GetTempPath(), "cg_mrcmd_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Shop);
        File.WriteAllText(Path.Combine(Shop, "Shop.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(Shop, "Order.cs"), OrderSource);
        File.WriteAllText(Path.Combine(Shop, "OrderService.cs"), ServiceSource);
        ProjectManager.CurrentProject = new ProjectMetaData
        {
            Success = true,
            ProjectName = "Shop",
            ProjectPath = Shop,
            CsProjPath = Path.Combine(Shop, "Shop.csproj")
        };
    }

    [TestCleanup]
    public void Cleanup()
    {
        SessionContext.Clear();
        ValidationRegistry.Clear();
        ProjectManager.CurrentProject = null;
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(Shop, name));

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

    private void AssertCompiles()
    {
        var result = Compiler.CompileSources(Directory.GetFiles(Shop, "*.cs").Select(f => (f, File.ReadAllText(f))));
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }

    private static void AddRule(string text)
    {
        var rules = ValidationRuleCatalog.Default.ParseOne(text, ValidationCategory.Data,
            new ValidationParseContext { Fragment = text, ClassName = "Order" });
        Assert.IsNotEmpty(rules);
        foreach (var rule in rules)
            ValidationRegistry.Add("Order", rule, text);
    }

    [TestMethod]
    public void Rename_property_in_the_cli_renames_uses_and_rules()
    {
        AddRule("Number must not be empty");

        Assert.IsTrue(Run("rename property Number to Code in Order"), LastOutput);

        StringAssert.Contains(Read("OrderService.cs"), "o.Code");
        Assert.DoesNotContain("o.Number", Read("OrderService.cs"));
        Assert.AreEqual("Code", string.Join(",", ValidationRegistry.Get("Order").Single().Properties), LastOutput);
        Assert.DoesNotContain("References elsewhere were not updated", LastOutput);
        AssertCompiles();
    }

    [TestMethod]
    public void Rename_method_in_the_cli_renames_calls()
    {
        Assert.IsTrue(Run("rename method Ship to Dispatch in Order"), LastOutput);

        StringAssert.Contains(Read("OrderService.cs"), "o.Dispatch()");
        Assert.DoesNotContain("References elsewhere were not updated", LastOutput);
        AssertCompiles();
    }

    [TestMethod]
    public void Undo_puts_every_renamed_file_back()
    {
        var before = Directory.GetFiles(Shop).ToDictionary(f => f, File.ReadAllBytes);

        // The journal CodeGeneratorStarter wraps around every pipeline command.
        using var journal = UndoJournal.ForSession(_workspace);
        using (journal.Begin("rename property Number to Code in Order"))
            Assert.IsTrue(Run("rename property Number to Code in Order"), LastOutput);
        Assert.AreNotEqual(ServiceSource, Read("OrderService.cs"));

        var undone = journal.Undo();

        Assert.IsTrue(undone.Done, undone.Message);
        CollectionAssert.AreEquivalent(before.Keys.ToList(), Directory.GetFiles(Shop).ToList());
        foreach (var (file, bytes) in before)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file), file);
    }
}
