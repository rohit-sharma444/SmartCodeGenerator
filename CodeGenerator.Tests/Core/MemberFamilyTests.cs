using CodeGenerationEngine.Core;

namespace CodeGenerator.Tests.Core;

[TestClass]
public sealed class MemberFamilyTests
{
    private string _workspace = string.Empty;

    private const string Csproj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>{0}</Project>";

    [TestInitialize]
    public void Setup()
    {
        _workspace = Path.Combine(Path.GetTempPath(), "cg_family_" + Guid.NewGuid().ToString("N"));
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

    private WorkspaceCompilations TwoProjects(string core, string app)
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/Core.cs", core);
        Write("App/App.csproj", string.Format(Csproj, "<ItemGroup><ProjectReference Include=\"..\\Core\\Core.csproj\" /></ItemGroup>"));
        Write("App/App.cs", app);
        return SymbolRename.CompileWorkspace(_workspace);
    }

    private const string ShapeCore = "namespace Lib; public interface IShape { int Area { get; } }";

    private const string ShapeApp = """
        using Lib;
        namespace App;
        public class Circle : IShape { public int Area => 1; }
        public class Square : IShape { int IShape.Area => 2; }
        """;

    private static string[] Classes(MemberFamilyResult r) => [.. r.Members.Select(m => m.ClassName).Distinct().Order()];

    [TestMethod]
    public void From_the_interface_reaches_every_implementation()
    {
        var ws = TwoProjects(ShapeCore, ShapeApp);

        var r = MemberFamily.Find(ws, "IShape", "Area", MemberKind.Property);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEqual(new[] { "Circle", "IShape", "Square" }, Classes(r));
        Assert.HasCount(3, r.SymbolIds);
        Assert.Contains("P:App.Circle.Area", r.SymbolIds);
        Assert.Contains("P:Lib.IShape.Area", r.SymbolIds);
    }

    [TestMethod]
    public void From_an_implementer_gives_the_same_family()
    {
        var ws = TwoProjects(ShapeCore, ShapeApp);

        var r = MemberFamily.Find(ws, "Circle", "Area", MemberKind.Property);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEqual(new[] { "Circle", "IShape", "Square" }, Classes(r));
        Assert.AreEqual("Circle", r.Members[0].ClassName);
    }

    [TestMethod]
    public void Override_chain_from_the_override()
    {
        var ws = TwoProjects(
            "namespace Lib; public abstract class Shape { public abstract int Size(); }",
            """
            using Lib;
            namespace App;
            public class Box : Shape { public override int Size() => 1; }
            public class BigBox : Box { public override int Size() => 2; }
            """);

        var r = MemberFamily.Find(ws, "BigBox", "Size", MemberKind.Method);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEqual(new[] { "BigBox", "Box", "Shape" }, Classes(r));
    }

    [TestMethod]
    public void A_framework_member_is_refused()
    {
        var ws = TwoProjects("namespace Lib; public class Other { }", "namespace App; public class Item { public override string ToString() => \"\"; }");

        var r = MemberFamily.Find(ws, "Item", "ToString", MemberKind.Method);

        Assert.IsNotNull(r.Refusal);
        Assert.Contains("from the framework", r.Refusal);
    }

    [TestMethod]
    public void An_unlinked_overload_is_reported()
    {
        var ws = TwoProjects(
            "namespace Lib; public interface I { void Save(string s); }",
            """
            using Lib;
            namespace App;
            public class C : I { public void Save(string s) { } public void Save(int i) { } }
            public class D : I { public void Save(string s) { } public void Save(int i) { } }
            """);

        var r = MemberFamily.Find(ws, "C", "Save", MemberKind.Method);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEquivalent(
            new[] { "C.Save(int)", "C.Save(string)", "D.Save(string)", "I.Save(string)" },
            r.Members.Select(m => $"{m.ClassName}.{m.Signature}").ToArray());
        Assert.HasCount(1, r.UnlinkedOverloads);
        Assert.AreEqual("D", r.UnlinkedOverloads[0].ClassName);
        Assert.AreEqual("Save(int)", r.UnlinkedOverloads[0].Signature);
    }

    private const string InheritedApp = """
        using Lib;
        namespace App;
        public class Base { public void Save() { } public void Dispose() { } }
        public class D : Base, I { }
        public class E : Base, IDisposable { }
        """;

    [TestMethod]
    public void An_implementation_inherited_from_a_base_class_is_linked_from_the_interface()
    {
        var ws = TwoProjects("namespace Lib; public interface I { void Save(); }", InheritedApp);

        var r = MemberFamily.Find(ws, "I", "Save", MemberKind.Method);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEqual(new[] { "Base", "I" }, Classes(r));
    }

    [TestMethod]
    public void An_implementation_inherited_from_a_base_class_is_linked_from_the_base()
    {
        var ws = TwoProjects("namespace Lib; public interface I { void Save(); }", InheritedApp);

        var r = MemberFamily.Find(ws, "Base", "Save", MemberKind.Method);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEqual(new[] { "Base", "I" }, Classes(r));
    }

    [TestMethod]
    public void An_inherited_framework_interface_member_is_refused()
    {
        var ws = TwoProjects("namespace Lib; public interface I { void Save(); }", InheritedApp);

        var r = MemberFamily.Find(ws, "Base", "Dispose", MemberKind.Method);

        Assert.IsNotNull(r.Refusal);
        Assert.Contains("from the framework", r.Refusal);
    }

    [TestMethod]
    public void A_direct_framework_interface_implementation_is_refused()
    {
        var ws = TwoProjects("namespace Lib; public class Other { }", "namespace App; public class R : IDisposable { public void Dispose() { } }");

        var r = MemberFamily.Find(ws, "R", "Dispose", MemberKind.Method);

        Assert.IsNotNull(r.Refusal);
        Assert.Contains("implements IDisposable.Dispose from the framework", r.Refusal);
    }

    [TestMethod]
    public void A_generic_interface_is_reached_from_its_implementation()
    {
        var ws = TwoProjects(
            "namespace Lib; public interface IRepo<T> { T Get(); }",
            """
            using Lib;
            namespace App;
            public class Order { }
            public class OrderRepo : IRepo<Order> { public Order Get() => new(); }
            """);

        var r = MemberFamily.Find(ws, "OrderRepo", "Get", MemberKind.Method);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEqual(new[] { "IRepo", "OrderRepo" }, Classes(r));
    }

    [TestMethod]
    public void A_hidden_member_is_not_in_the_family()
    {
        var ws = TwoProjects(
            "namespace Lib; public class Other { }",
            """
            namespace App;
            public class A { public int Size() => 1; }
            public class B : A { public new int Size() => 2; }
            """);

        var r = MemberFamily.Find(ws, "A", "Size", MemberKind.Method);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEqual(new[] { "A" }, Classes(r));
    }

    [TestMethod]
    public void A_property_override_chain_is_one_family()
    {
        var ws = TwoProjects(
            "namespace Lib; public abstract class Shape { public abstract int Sides { get; } }",
            """
            using Lib;
            namespace App;
            public class Tri : Shape { public override int Sides => 3; }
            public class Equi : Tri { public override int Sides => 3; }
            """);

        var r = MemberFamily.Find(ws, "Equi", "Sides", MemberKind.Property);

        Assert.IsNull(r.Refusal);
        CollectionAssert.AreEqual(new[] { "Equi", "Shape", "Tri" }, Classes(r));
    }
}
