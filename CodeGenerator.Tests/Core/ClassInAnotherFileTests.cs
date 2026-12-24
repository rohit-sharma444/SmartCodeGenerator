using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// A class in a file with another name (Person and Staff in People.cs) is found, listed and
/// described like any other. Commands that looked for the file name only said it did not exist.
/// </summary>
[TestClass]
[DoNotParallelize] // ValidationRegistry, ProjectManager.CurrentProject and Console.Out are process-wide.
public sealed class ClassInAnotherFileTests
{
    private const string People = """
        namespace Shop;
        public class Person(string name)
        {
            // public int Commented(int x)
            public string Name { get; set; } = name;
            public int Age { get; set; }
            public static int Make(int a) => a;
            public async Task<List<string>> LoadAsync(CancellationToken token = default) { await Task.Yield(); return []; }
            public override string ToString() => Name;
            public Dictionary<string, int> Map() => new();
            public string? Maybe() => null;
            public T Convert<T>(string s = "a)b", int n = 1) where T : new() => new();
            private void Hidden() { }
        }
        public class Staff { public string Code { get; set; } = ""; public int Pay() => 1; }
        """;

    private string _root = string.Empty;
    private ProjectMetaData? _selected;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "cg_other_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _selected = ProjectManager.CurrentProject;
        ProjectManager.CurrentProject = null;
        ValidationRegistry.Clear();
        File.WriteAllText(Path.Combine(_root, "Shop.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>"
            + "<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(_root, "People.cs"), People);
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

    [TestMethod]
    [DataRow("show properties Person", "string Name")]
    [DataRow("show methods Staff", "int Pay()")]
    [DataRow("show class Person", "class Person")]
    [DataRow("analyze class Person", "People.cs")]
    [DataRow("add validation must be between 18 and 65 on Age in Person", "Validation added")]
    [DataRow("rename class Person to Human", "renamed to 'Human'")]
    public void A_command_finds_it(string line, string expected)
    {
        var (ok, output) = Run(line);

        Assert.IsTrue(ok, output);
        StringAssert.Contains(output, expected);
    }

    [TestMethod]
    public void Rename_leaves_the_other_class_and_the_file_name()
    {
        Assert.IsTrue(Run("rename class Person to Human").Ok);

        var text = File.ReadAllText(Path.Combine(_root, "People.cs"));
        StringAssert.Contains(text, "class Human(string name)");
        StringAssert.Contains(text, "class Staff");
    }

    [TestMethod]
    public void Rename_to_the_other_class_in_the_file_is_refused()
    {
        var (ok, output) = Run("rename class Person to Staff");

        Assert.IsFalse(ok, output);
        Assert.AreEqual(People, File.ReadAllText(Path.Combine(_root, "People.cs")));
    }

    [TestMethod]
    public void Delete_refuses_and_names_only_what_else_the_file_declares()
    {
        var (deleted, message) = ClassDeletionService.DeleteClass(_root, "Person");

        Assert.IsFalse(deleted);
        StringAssert.Contains(message, "also declares class Staff, so 'Person' was not deleted");
        Assert.IsTrue(File.Exists(Path.Combine(_root, "People.cs")));
    }

    [TestMethod]
    public void Delete_and_restore_a_class_alone_in_a_file_of_another_name()
    {
        File.WriteAllText(Path.Combine(_root, "Worker.cs"), "namespace Shop; public class Clerk { }");

        var (deleted, message) = ClassDeletionService.DeleteClass(_root, "Clerk");
        Assert.IsTrue(deleted, message);
        Assert.IsFalse(File.Exists(Path.Combine(_root, "Worker.cs")));

        var (restored, restoreMessage) = ClassRestoreService.RestoreClass(_root, "Clerk");
        Assert.IsTrue(restored, restoreMessage);
        Assert.IsTrue(File.Exists(Path.Combine(_root, "Worker.cs")));
    }

    [TestMethod]
    public void Two_files_that_declare_it_are_refused()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Other"));
        File.WriteAllText(Path.Combine(_root, "Other", "More.cs"), "namespace Other; public class Person { }");

        Assert.IsFalse(ClassFiles.TryFind(_root, "Person", out _, out var message));
        StringAssert.Contains(message, "People.cs");
        StringAssert.Contains(message, "More.cs");
    }

    [TestMethod]
    public void List_classes_names_the_classes_and_not_the_file()
    {
        File.WriteAllText(Path.Combine(_root, "Program.cs"), "Console.WriteLine();");

        CollectionAssert.AreEqual(new[] { "Person", "Program", "Staff" }, ProjectManager.ClassNamesIn(_root).ToArray());
    }

    [TestMethod]
    public void Show_methods_lists_every_public_method_of_that_class()
    {
        var methods = ClassMethodLister.MethodsIn(Path.Combine(_root, "People.cs"), "Person").Select(m => m.Display).ToArray();

        CollectionAssert.AreEqual(new[]
        {
            "int Make(int a)",
            "Task<List<string>> LoadAsync(CancellationToken token = default)",
            "string ToString()",
            "Dictionary<string, int> Map()",
            "string? Maybe()",
            "T Convert(string s = \"a)b\", int n = 1)",
        }, methods);
    }

    // The name was read from the folder less its "extension".
    [TestMethod]
    public void A_project_with_a_dot_in_its_name_is_shown_and_found_by_its_whole_name()
    {
        ProjectMetaData Project(string name)
        {
            var folder = Path.Combine(_root, name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Only.cs"), $"public class {name.Replace(".", "")} {{ }}");
            return new ProjectMetaData { Success = true, ProjectName = name, ProjectPath = folder, CsProjPath = Path.Combine(folder, name + ".csproj") };
        }

        var before = ProjectManager.Projects.ToList();
        try
        {
            ProjectManager.Register(Project("Zed.Console.Tests"));
            ProjectManager.Register(Project("Zed.Console"));

            StringAssert.Contains(Run("list classes in Zed.Console").Output, "ZedConsole" + Environment.NewLine);
            StringAssert.Contains(Run("list classes in Zed.Console.Tests").Output, "ZedConsoleTests");
            StringAssert.Contains(Run("use project Zed.Console.Tests").Output, "Current project: Zed.Console.Tests");
        }
        finally
        {
            ProjectManager.RetainOnlyWithin(Path.Combine(_root, "none")); // drops every one
            foreach (var project in before)
                ProjectManager.Register(project);
        }
    }
}
