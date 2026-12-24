using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>Edits of code this tool did not write: overrides, positional records, method lines it
/// cannot take.</summary>
[TestClass]
[DoNotParallelize] // ProjectManager.CurrentProject, ValidationRegistry and Console.Out are process-wide.
public sealed class HandWrittenCodeEditTests
{
    private const string Code = """
        namespace Shop;
        public abstract class Root
        {
            public abstract int Size { get; }
            public virtual void Run(string s) { }
            public virtual void Stop() { }
            public virtual void Stop(int n) { }
        }
        public class Middle : Root { public override int Size => 1; }
        public class Leaf : Middle
        {
            public override int Size => 3;
            public override void Run(string s) { }
            public override void Stop(int n) { }
        }
        public interface IThing { string Name { get; } void Go(); void Go(int n); }
        public class Thing : IThing { public string Name => ""; public void Go() { } public void Go(int n) { } }
        public class Pair<T> : IThing { public string Name => ""; public void Go() { } public void Go(int n) { } }
        public class Other { public virtual void Run(string s) { } }
        public class OtherLeaf : Other { public override void Run(string s) { } }
        public record Order(int Id, decimal Total) { public string Note { get; set; } = ""; }
        """;

    private string _root = string.Empty;
    private ProjectMetaData? _selected;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "cg_hand_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _selected = ProjectManager.CurrentProject;
        ProjectManager.CurrentProject = null;
        ValidationRegistry.Clear();
        File.WriteAllText(Path.Combine(_root, "Shop.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(_root, "Lib.cs"), Code);
    }

    [TestCleanup]
    public void Cleanup()
    {
        ProjectManager.CurrentProject = _selected;
        ValidationRegistry.Clear();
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

    // "Removed", and the project no longer compiled (CS0115): an override is a declaration, and
    // only uses were looked for.
    [TestMethod]
    [DataRow("remove method Run from Root", "Leaf.Run()")]
    [DataRow("remove property Size from Root", "Middle.Size")] // Leaf overrides Middle's, which is still there.
    public void Removing_a_member_names_the_overrides_it_leaves_behind(string line, string expected)
    {
        var (ok, output) = Run(line);

        Assert.IsTrue(ok, output);
        StringAssert.Contains(output, "may still use it: " + expected + ".");
        Assert.DoesNotContain("OtherLeaf", output);
    }

    [TestMethod]
    [DataRow("remove method Run from Leaf")]
    [DataRow("remove property Size from Leaf")]
    public void Removing_an_override_that_leaves_nothing_behind_warns_of_nothing(string line)
    {
        var (ok, output) = Run(line);

        Assert.IsTrue(ok, output);
        Assert.DoesNotContain("may still use", output);
        Assert.IsTrue(ProjectCompiler.CompileWorkspace(_root).Success);
    }

    [TestMethod]
    [DataRow("remove property Size from Middle", "'Size' is still required in Middle (for Root).")]
    [DataRow("remove property Name from Thing", "'Name' is still required in Thing (for IThing).")]
    [DataRow("remove property name from Pair", "is still required in Pair (for IThing).")]
    public void Removing_what_a_base_type_asks_for_says_so(string line, string expected)
    {
        var (ok, output) = Run(line);

        Assert.IsTrue(ok, output);
        StringAssert.Contains(output, expected);
        Assert.IsFalse(ProjectCompiler.CompileWorkspace(_root).Success);
    }

    [TestMethod]
    [DataRow("rename property Total to Amount in Order")]
    [DataRow("remove property total from Order")]
    [DataRow("change type of Total to int in Order")]
    public void A_positional_parameter_is_said_to_be_one(string line)
    {
        var (ok, output) = Run(line);

        Assert.IsFalse(ok, output);
        StringAssert.Contains(output, "is a positional parameter of record 'Order'");
        StringAssert.Contains(output, "Lib.cs");
        Assert.AreEqual(Code, File.ReadAllText(Path.Combine(_root, "Lib.cs")));
    }

    [TestMethod]
    [DataRow("add method Log(string text = \"a, b\", int n = 2) to Other", "default value")]
    [DataRow("add method Swap<T>(T a, T b) to Other", "'Swap<T>' was not added: a method with type parameters")]
    [DataRow("add method Do-It to Other", "'Do-It' was not added: it is not a valid method name")]
    [DataRow("add method 2nd to Other", "'2nd' was not added: it is not a valid method name")]
    public void A_method_line_it_cannot_take_says_why(string line, string expected)
    {
        var (ok, output) = Run(line);

        Assert.IsFalse(ok, output);
        StringAssert.Contains(output, expected);
        Assert.AreEqual(Code, File.ReadAllText(Path.Combine(_root, "Lib.cs")));
    }

    [TestMethod]
    [DataRow("System.Collections.Generic.List<int>", "new()", 1)]
    [DataRow("System.Collections.Generic.List<int>", "new() { 1 }", 0)]
    [DataRow("System.Collections.Generic.HashSet<int>", "new()", 1)]
    [DataRow("int[]", "new int[0]", 1)]
    [DataRow("int[]", "null!", 1)]
    [DataRow("string", "\"a\"", 0)]
    [DataRow("string", "\" \"", 1)]
    [DataRow("int", "0", 0)]
    public void Required_refuses_an_empty_list(string type, string value, int expected)
    {
        const string rule = "Items must not be empty";
        var parsed = ValidationRuleCatalog.Default.ParseOne(
            rule, ValidationCategory.Data, new ValidationParseContext { Fragment = rule, ClassName = "Item" }).Single();
        var body = new System.Text.StringBuilder();
        parsed.Emit(new ValidationEmitContext(body, [new PropertyDefinition { Name = "Items", Type = type }]));

        var result = Compiler.Compile($"public class Item {{ public {type} Items {{ get; set; }} = {value};"
            + " public System.Collections.Generic.List<string> Validate() { var errors = new System.Collections.Generic.List<string>();\n"
            + body + " return errors; } }");
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));

        var itemType = System.Reflection.Assembly.Load(result.AssemblyBytes!).GetType("Item")!;
        var errors = (List<string>)itemType.GetMethod("Validate")!.Invoke(Activator.CreateInstance(itemType), null)!;
        Assert.HasCount(expected, errors);
    }
}
