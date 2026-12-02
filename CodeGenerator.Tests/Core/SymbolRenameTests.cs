using CodeGenerationEngine.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGenerator.Tests.Core;

[TestClass]
public sealed class SymbolRenameTests
{
    private string _workspace = string.Empty;

    private const string Csproj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>{0}</Project>";

    [TestInitialize]
    public void Setup()
    {
        _workspace = Path.Combine(Path.GetTempPath(), "cg_symrename_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workspace);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private void Write(string relative, string code)
    {
        var file = Path.GetFullPath(Path.Combine(_workspace, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, code);
    }

    // The id of a property or method, as MemberFamily will produce it.
    private static string IdOf(WorkspaceCompilations ws, string type, string member)
    {
        foreach (var project in ws.Projects)
        foreach (var tree in project.Trees)
        {
            var model = project.Compilation.GetSemanticModel(tree);
            foreach (var d in tree.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>())
            {
                var symbol = model.GetDeclaredSymbol(d);
                if (symbol is IPropertySymbol or IMethodSymbol && (symbol.Name == member || symbol.Name.EndsWith("." + member, StringComparison.Ordinal)) && symbol.ContainingType.Name == type)
                    return symbol.GetDocumentationCommentId()!;
            }
        }

        throw new AssertFailedException($"{type}.{member} not found");
    }

    [TestMethod]
    public void CompileWorkspace_orders_projects_so_a_referenced_type_binds()
    {
        // App sorts before Core by name, so ordering by name would compile App first.
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/IShape.cs", "public interface IShape { int Area { get; } }");
        Write("App/App.csproj", string.Format(Csproj, "<ItemGroup><ProjectReference Include=\"..\\Core\\Core.csproj\" /></ItemGroup>"));
        Write("App/Circle.cs", "class Circle : IShape { public int Area => 1; }");

        var ws = SymbolRename.CompileWorkspace(_workspace);

        Assert.HasCount(2, ws.Projects);
        Assert.AreEqual("Core", Path.GetFileName(ws.Projects[0].Folder));
        var diagnostics = ws.Projects[1].Compilation.GetDiagnostics();
        Assert.IsFalse(diagnostics.Any(d => d.Id == "CS0246"), string.Join(Environment.NewLine, diagnostics));
    }

    [TestMethod]
    public void CompileWorkspace_without_a_csproj_compiles_the_root()
    {
        Write("Generated/Order.cs", "public class Order { public int Total { get; set; } }");

        var ws = SymbolRename.CompileWorkspace(_workspace);

        Assert.HasCount(1, ws.Projects);
        Assert.IsTrue(ws.Projects[0].Trees.Any(t => t.FilePath.EndsWith("Order.cs", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void CompileWorkspace_leaves_out_a_reference_cycle_and_still_compiles_both()
    {
        Write("A/A.csproj", string.Format(Csproj, "<ItemGroup><ProjectReference Include=\"..\\B\\B.csproj\" /></ItemGroup>"));
        Write("A/A.cs", "public class AType { }");
        Write("B/B.csproj", string.Format(Csproj, "<ItemGroup><ProjectReference Include=\"..\\A\\A.csproj\" /></ItemGroup>"));
        Write("B/B.cs", "public class BType { }");

        var ws = SymbolRename.CompileWorkspace(_workspace);

        Assert.HasCount(2, ws.Projects);
    }

    [TestMethod]
    public void Collect_renames_uses_and_declarations_across_projects()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/IShape.cs", "public interface IShape { int Area { get; } }");
        Write("App/App.csproj", string.Format(Csproj, "<ItemGroup><ProjectReference Include=\"..\\Core\\Core.csproj\" /></ItemGroup>"));
        Write("App/Circle.cs", "class Circle : IShape { int IShape.Area => 1; public int Use(IShape s) => s.Area; }");

        var ws = SymbolRename.CompileWorkspace(_workspace);
        var ids = new HashSet<string> { IdOf(ws, "IShape", "Area"), IdOf(ws, "Circle", "Area") };
        var collected = SymbolRename.Collect(ws, ids, "Area", "Size", _workspace);

        Assert.HasCount(2, collected.Edits);
        Assert.IsEmpty(collected.Unbound);
        var circle = collected.Edits.Single(e => e.Path.EndsWith("Circle.cs", StringComparison.Ordinal)).Text;
        StringAssert.Contains(circle, "int IShape.Size => 1");
        StringAssert.Contains(circle, "s.Size");
        StringAssert.Contains(collected.Edits.Single(e => e.Path.EndsWith("IShape.cs", StringComparison.Ordinal)).Text, "int Size { get; }");
    }

    [TestMethod]
    // Review Focus 1: a use through a type that did not compile cannot be told from a use of the
    // property, so it is listed, not renamed and not skipped silently.
    public void Collect_lists_a_use_it_cannot_bind_instead_of_renaming_it()
    {
        Write("Order.cs", "public class Order { public int Total { get; set; } }");
        Write("Q.cs", "class Q { int F(Missing.Db db) => db.Orders[0].Total; }");

        var ws = SymbolRename.CompileWorkspace(_workspace);
        var collected = SymbolRename.Collect(ws, new HashSet<string> { IdOf(ws, "Order", "Total") }, "Total", "Sum", _workspace);

        CollectionAssert.Contains(collected.Unbound, "Q.cs:1");
        Assert.IsFalse(collected.Edits.Any(e => e.Path.EndsWith("Q.cs", StringComparison.Ordinal)));
        Assert.IsTrue(collected.Edits.Any(e => e.Path.EndsWith("Order.cs", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Collect_does_not_report_a_same_named_member_of_another_type()
    {
        Write("Order.cs", "public class Order { public int Total { get; set; } }");
        Write("Other.cs", "public class Other { public int Total { get; set; } public int Get(Other o) => o.Total; }");

        var ws = SymbolRename.CompileWorkspace(_workspace);
        var collected = SymbolRename.Collect(ws, new HashSet<string> { IdOf(ws, "Order", "Total") }, "Total", "Sum", _workspace);

        Assert.IsEmpty(collected.Unbound);
        Assert.HasCount(1, collected.Edits);
    }

    [TestMethod]
    public void Collect_names_the_file_of_a_string_holding_the_old_name()
    {
        Write("Order.cs", "public class Order { public int Total { get; set; } public string N => \"Total\"; }");

        var ws = SymbolRename.CompileWorkspace(_workspace);
        var collected = SymbolRename.Collect(ws, new HashSet<string> { IdOf(ws, "Order", "Total") }, "Total", "Sum", _workspace);

        CollectionAssert.Contains(collected.StringUses, "Order.cs");
        StringAssert.Contains(collected.Edits.Single().Text, "\"Total\"");
    }
}
