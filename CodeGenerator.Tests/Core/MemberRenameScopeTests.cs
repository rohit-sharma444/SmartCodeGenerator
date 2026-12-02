using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// Which type a member rename starts from, and which projects it reaches: the named class is the
/// one the edit commands find (the selected project's, the top-level one), and only the projects
/// that can see the family are changed.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class MemberRenameScopeTests
{
    private string _workspace = string.Empty;

    private const string Csproj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>{0}</Project>";

    private static string Ref(string project) => $"<ItemGroup><ProjectReference Include=\"..\\{project}\\{project}.csproj\" /></ItemGroup>";

    [TestInitialize]
    public void Setup()
    {
        ProjectManager.CurrentProject = null;
        _workspace = Path.Combine(Path.GetTempPath(), "cg_mrscope_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workspace);
    }

    [TestCleanup]
    public void Cleanup()
    {
        ProjectManager.CurrentProject = null;
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private void Write(string relative, string text)
    {
        var file = Path.GetFullPath(Path.Combine(_workspace, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(_workspace, relative));

    private Dictionary<string, byte[]> Snapshot(string folder) =>
        Directory.EnumerateFiles(Path.Combine(_workspace, folder), "*.cs", SearchOption.AllDirectories)
            .ToDictionary(f => f, File.ReadAllBytes);

    private static void AssertSame(Dictionary<string, byte[]> before)
    {
        foreach (var (file, bytes) in before)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file), file);
    }

    private void Select(string project)
    {
        var folder = Path.Combine(_workspace, project);
        ProjectManager.CurrentProject = new ProjectMetaData
        {
            Success = true,
            ProjectName = project,
            ProjectPath = folder,
            CsProjPath = Path.Combine(folder, project + ".csproj")
        };
    }

    // Compiles each project's files with the files of the projects it references, transitively.
    private void AssertProjectCompiles(params string[] folders)
    {
        var sources = folders.SelectMany(f => Directory.EnumerateFiles(Path.Combine(_workspace, f), "*.cs", SearchOption.AllDirectories))
            .Select(f => (f, File.ReadAllText(f)));
        var result = Compiler.CompileSources(sources);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }

    [TestMethod]
    // P3: with Beta selected, the edit commands find Beta's Order; the rename renamed Alpha's.
    public void The_selected_projects_class_is_renamed_not_a_same_named_one_elsewhere()
    {
        Write("Alpha/Alpha.csproj", string.Format(Csproj, ""));
        Write("Alpha/Order.cs", "namespace Alpha;\r\npublic class Order { public decimal Total { get; set; } }\r\n");
        Write("Beta/Beta.csproj", string.Format(Csproj, ""));
        Write("Beta/Order.cs", "namespace Beta;\r\npublic class Order { public decimal Total { get; set; } }\r\n");
        var alpha = Snapshot("Alpha");
        Select("Beta");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        StringAssert.Contains(Read("Beta/Order.cs"), "decimal Amount");
        AssertSame(alpha);
        AssertProjectCompiles("Beta");
    }

    [TestMethod]
    // P3b: the same full name in two unrelated projects gives the same id; only the selected
    // project's type and its uses change, and the other's declaration is not counted as a use.
    public void The_same_full_name_in_an_unrelated_project_is_untouched()
    {
        Write("Alpha/Alpha.csproj", string.Format(Csproj, ""));
        Write("Alpha/Order.cs", "namespace Shop;\r\npublic class Order { public decimal Total { get; set; } }\r\n");
        Write("Alpha/Use.cs", "namespace Shop;\r\npublic class Use { public decimal Get(Order o) => o.Total; }\r\n");
        Write("Beta/Beta.csproj", string.Format(Csproj, ""));
        Write("Beta/Order.cs", "namespace Shop;\r\npublic class Order { public decimal Total { get; set; } }\r\n");
        var alpha = Snapshot("Alpha");
        Select("Beta");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        StringAssert.Contains(Read("Beta/Order.cs"), "decimal Amount");
        AssertSame(alpha);
        Assert.DoesNotContain("References updated", r.Message);
        CollectionAssert.AreEqual(new[] { "Order" }, r.RenamedClasses.ToArray());
    }

    [TestMethod]
    // E2: Alpha and Beta both reference Core and both declare Shop.Order, so the two Totals share
    // a documentation id. Only Beta's implements ITotal; Alpha's is not linked to the family and
    // must not be renamed because its id equals the named member's.
    public void A_same_id_member_in_another_project_that_sees_the_family_is_untouched_unless_linked()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/ITotal.cs", "namespace Lib;\r\npublic interface ITotal { decimal Total { get; } }\r\n");
        Write("Alpha/Alpha.csproj", string.Format(Csproj, Ref("Core")));
        Write("Alpha/Order.cs", "namespace Shop;\r\npublic class Order { public decimal Total { get; set; } }\r\n");
        Write("Alpha/Use.cs", "namespace Shop;\r\npublic class Use { public decimal Get(Order o) => o.Total; }\r\n");
        Write("Beta/Beta.csproj", string.Format(Csproj, Ref("Core")));
        Write("Beta/Order.cs", "using Lib;\r\nnamespace Shop;\r\npublic class Order : ITotal { public decimal Total { get; set; } }\r\n");
        var alpha = Snapshot("Alpha");
        Select("Beta");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        StringAssert.Contains(Read("Beta/Order.cs"), "decimal Amount");
        StringAssert.Contains(Read("Core/ITotal.cs"), "decimal Amount");
        AssertSame(alpha);
        AssertProjectCompiles("Core", "Beta");
        AssertProjectCompiles("Core", "Alpha");
    }

    [TestMethod]
    // P6: the edit commands take the top-level Order; the rename took a nested Aaa.Order.
    public void A_nested_type_of_the_same_name_is_untouched()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/Aaa.cs", "namespace App;\r\npublic class Aaa\r\n{\r\n    public class Order { public int Total { get; set; } }\r\n    public int Get(Order o) => o.Total;\r\n}\r\n");
        Write("App/Order.cs", "namespace App;\r\npublic class Order { public int Total { get; set; } }\r\n");
        var aaa = File.ReadAllBytes(Path.Combine(_workspace, "App/Aaa.cs"));

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        StringAssert.Contains(Read("App/Order.cs"), "int Amount");
        CollectionAssert.AreEqual(aaa, File.ReadAllBytes(Path.Combine(_workspace, "App/Aaa.cs")));
        AssertProjectCompiles("App");
    }

    [TestMethod]
    // P4: MSBuild makes a ProjectReference transitive, so Tests sees Core through App. Fake's
    // Total implements ITotal.Total and must follow it, or Tests no longer builds.
    public void A_family_member_in_a_project_that_sees_the_interface_only_transitively_is_renamed()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/ITotal.cs", "namespace Lib;\r\npublic interface ITotal { decimal Total { get; } }\r\n");
        Write("App/App.csproj", string.Format(Csproj, Ref("Core")));
        Write("App/Order.cs", "using Lib;\r\nnamespace App;\r\npublic class Order : ITotal { public decimal Total { get; set; } }\r\n");
        Write("Tests/Tests.csproj", string.Format(Csproj, Ref("App")));
        Write("Tests/Fake.cs", "using Lib;\r\nnamespace Tests;\r\npublic class Fake : ITotal\r\n{\r\n    public decimal Total { get; set; }\r\n    public decimal Read(ITotal t) => t.Total;\r\n}\r\n");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        CollectionAssert.AreEquivalent(new[] { "Order", "ITotal", "Fake" }, r.RenamedClasses.ToArray());
        var fake = Read("Tests/Fake.cs");
        StringAssert.Contains(fake, "public decimal Amount { get; set; }");
        StringAssert.Contains(fake, "t.Amount");
        AssertProjectCompiles("Core", "App", "Tests");
    }
}
