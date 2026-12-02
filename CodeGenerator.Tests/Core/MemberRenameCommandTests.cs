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
        StringAssert.Contains(LastOutput,
            "Property 'Number' renamed to 'Code' in 'Order'. References updated in 1 other file: OrderService.cs.");
        AssertCompiles();
    }

    [TestMethod]
    public void Rename_method_in_the_cli_renames_calls()
    {
        Assert.IsTrue(Run("rename method Ship to Dispatch in Order"), LastOutput);

        StringAssert.Contains(Read("OrderService.cs"), "o.Dispatch()");
        StringAssert.Contains(LastOutput,
            "Method 'Ship' renamed to 'Dispatch' in 'Order'. References updated in 1 other file: OrderService.cs.");
        AssertCompiles();
    }

    [TestMethod]
    public void Rename_property_in_the_cli_prints_the_warnings()
    {
        File.WriteAllText(Path.Combine(Shop, "Keys.cs"),
            "namespace Shop { public static class Keys { public const string Field = \"Number\"; } }");

        Assert.IsTrue(Run("rename property Number to Code in Order"), LastOutput);

        StringAssert.Contains(LastOutput, "Text \"Number\" in Keys.cs was left as it is: strings are not renamed.");
        StringAssert.Contains(Read("Keys.cs"), "\"Number\"");
    }

    [TestMethod]
    public void Rename_method_in_the_cli_prints_the_warnings()
    {
        Directory.CreateDirectory(Path.Combine(Shop, "Pages"));
        File.WriteAllText(Path.Combine(Shop, "Pages", "Order.razor"), "<button @onclick=\"() => order.Ship()\">Ship</button>");

        Assert.IsTrue(Run("rename method Ship to Dispatch in Order"), LastOutput);

        StringAssert.Contains(LastOutput, "These files may still use 'Ship' and were not changed: "
            + Path.Combine("Shop", "Pages", "Order.razor") + ".");
    }

    [TestMethod]
    // A rule saved without its text cannot be rewritten; it is kept and named, with the class
    // and property as declared, though they were typed in another case.
    public void A_rule_that_cannot_follow_is_warned_with_declared_names()
    {
        var rule = ValidationRuleCatalog.Default.ParseOne("Number must not be empty", ValidationCategory.Data,
            new ValidationParseContext { Fragment = "Number must not be empty", ClassName = "Order" }).Single();
        ValidationRegistry.Add("Order", rule);

        Assert.IsTrue(Run("rename property number to Code in order"), LastOutput);

        StringAssert.Contains(LastOutput,
            $"Validation rule \"{rule.Describe()}\" on Order still names Number; remove it and add it again for Code.");
        Assert.AreEqual("Number", string.Join(",", ValidationRegistry.Get("Order").Single().Properties));
        StringAssert.Contains(Read("OrderService.cs"), "o.Code");
    }

    [TestMethod]
    // Spec: a validation rule follows the property, and the refreshed validator compiles.
    public void The_rule_follows_and_the_regenerated_validator_compiles()
    {
        AddRule("Number must not be empty");
        Assert.IsTrue(Run("generate validator for Order"), LastOutput);
        var validator = Path.Combine(Shop, "Order.Validation.cs");
        Assert.IsTrue(File.Exists(validator), LastOutput);
        StringAssert.Contains(File.ReadAllText(validator), "Number");
        AssertCompiles();

        Assert.IsTrue(Run("rename property Number to Code in Order"), LastOutput);

        StringAssert.Contains(LastOutput, "Validator regenerated");
        var text = File.ReadAllText(validator);
        StringAssert.Contains(text, "Code");
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, @"\bNumber\b"), text);
        AssertCompiles();
    }

    [TestMethod]
    public void Undo_puts_every_renamed_file_back()
    {
        AddRule("Number must not be empty");
        Assert.IsTrue(Run("generate validator for Order"), LastOutput);
        Assert.IsTrue(File.Exists(Path.Combine(Shop, "Order.Validation.cs")), LastOutput);
        var before = Directory.GetFiles(Shop).ToDictionary(f => f, File.ReadAllBytes);

        // The journal CodeGeneratorStarter wraps around every pipeline command.
        using var journal = UndoJournal.ForSession(_workspace);
        using (journal.Begin("rename property Number to Code in Order"))
            Assert.IsTrue(Run("rename property Number to Code in Order"), LastOutput);
        Assert.AreNotEqual(ServiceSource, Read("OrderService.cs"));
        Assert.AreEqual("Code", string.Join(",", ValidationRegistry.Get("Order").Single().Properties));

        var undone = journal.Undo();

        Assert.IsTrue(undone.Done, undone.Message);
        CollectionAssert.AreEquivalent(before.Keys.ToList(), Directory.GetFiles(Shop).ToList());
        foreach (var (file, bytes) in before)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file), file);
        Assert.AreEqual("Number", string.Join(",", ValidationRegistry.Get("Order").Single().Properties));
    }
}
