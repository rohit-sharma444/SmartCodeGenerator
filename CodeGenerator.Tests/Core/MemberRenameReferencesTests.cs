using System.Text.RegularExpressions;
using CodeGenerationEngine.Core;

namespace CodeGenerator.Tests.Core;

[TestClass]
public sealed class MemberRenameReferencesTests
{
    private string _workspace = string.Empty;

    private const string Csproj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>{0}</Project>";

    private static string Ref(string project) => $"<ItemGroup><ProjectReference Include=\"..\\{project}\\{project}.csproj\" /></ItemGroup>";

    [TestInitialize]
    public void Setup()
    {
        _workspace = Path.Combine(Path.GetTempPath(), "cg_memberref_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workspace);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private string Write(string relative, string text)
    {
        var file = Path.GetFullPath(Path.Combine(_workspace, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(_workspace, relative));

    private byte[] Bytes(string relative) => File.ReadAllBytes(Path.Combine(_workspace, relative));

    private void AssertCompiles()
    {
        var sources = Directory.EnumerateFiles(_workspace, "*.cs", SearchOption.AllDirectories)
            .Select(f => (f, File.ReadAllText(f)));
        var result = Compiler.CompileSources(sources);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }

    private static bool Mentions(string text, string word) => Regex.IsMatch(text, $@"\b{word}\b");

    private void AppProject()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/Order.cs", "namespace App;\r\npublic class Order\r\n{\r\n    public decimal Total { get; set; }\r\n}\r\n");
    }

    [TestMethod]
    public void A_property_use_in_another_class_and_in_a_test_project_is_renamed()
    {
        AppProject();
        Write("App/OrderService.cs", """
            namespace App;
            public class OrderService
            {
                public void Run(Order order)
                {
                    order.Total += 1;
                    var n = nameof(Order.Total);
                    var o = new Order { Total = 2 };
                }
            }
            """);
        Write("Tests/Tests.csproj", string.Format(Csproj, Ref("App")));
        Write("Tests/OrderChecks.cs", """
            using App;
            namespace Tests;
            public class OrderChecks
            {
                public bool Check(Order order) => order.Total == 0;
            }
            """);

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        foreach (var f in new[] { "App/Order.cs", "App/OrderService.cs", "Tests/OrderChecks.cs" })
        {
            Assert.IsFalse(Mentions(Read(f), "Total"), f);
            Assert.IsTrue(Mentions(Read(f), "Amount"), f);
        }

        CollectionAssert.AreEqual(new[] { "Order" }, r.RenamedClasses.ToArray());
        Assert.Contains("References updated in 2 other files", r.Message);
        AssertCompiles();
    }

    private void InterfaceFamily()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/ITotal.cs", "namespace Lib; public interface ITotal { decimal Total { get; } }");
        Write("App/App.csproj", string.Format(Csproj, Ref("Core")));
        Write("App/Order.cs", "using Lib;\r\nnamespace App;\r\npublic class Order : ITotal { public decimal Total { get; set; } }\r\n");
        Write("App/Invoice.cs", "using Lib;\r\nnamespace App;\r\npublic class Invoice : ITotal { public decimal Total { get; set; } }\r\n");
    }

    [TestMethod]
    public void An_interface_property_renamed_from_an_implementer_renames_the_family()
    {
        InterfaceFamily();

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        Assert.AreEqual("Order", r.RenamedClasses[0]);
        CollectionAssert.AreEquivalent(new[] { "Order", "ITotal", "Invoice" }, r.RenamedClasses.ToArray());
        Assert.Contains("Also renamed in:", r.Message);
        // Minor 7: each class says why it was renamed.
        Assert.Contains("ITotal (interface member)", r.Message);
        Assert.Contains("Invoice (implements ITotal.Total)", r.Message);
        AssertCompiles();
    }

    [TestMethod]
    public void An_unrelated_property_of_the_same_name_is_untouched()
    {
        AppProject();
        Write("App/Invoice.cs", "namespace App;\r\npublic class Invoice { public decimal Total { get; set; } }\r\n");
        Write("App/OrderService.cs", """
            namespace App;
            public class OrderService
            {
                public int Run(Order order)
                {
                    var Total = 1;
                    return Total + (int)order.Total;
                }
            }
            """);
        var invoice = Bytes("App/Invoice.cs");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        CollectionAssert.AreEqual(invoice, Bytes("App/Invoice.cs"));
        Assert.Contains("var Total = 1;", Read("App/OrderService.cs"));
        Assert.Contains("Total + (int)order.Amount", Read("App/OrderService.cs"));
        AssertCompiles();
    }

    [TestMethod]
    public void A_clash_in_another_family_class_refuses_and_changes_nothing()
    {
        InterfaceFamily();
        Write("App/Invoice.cs", "using Lib;\r\nnamespace App;\r\npublic class Invoice : ITotal\r\n{\r\n    public decimal Total { get; set; }\r\n    public decimal Amount { get; set; }\r\n}\r\n");
        var before = Directory.EnumerateFiles(_workspace, "*.cs", SearchOption.AllDirectories)
            .ToDictionary(f => f, File.ReadAllBytes);

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsFalse(r.Ok);
        Assert.Contains("Invoice", r.Message);
        Assert.IsEmpty(r.Warnings);
        Assert.IsEmpty(r.RenamedClasses);
        foreach (var (file, bytes) in before)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file), file);
    }

    [TestMethod]
    public void A_string_and_a_razor_page_are_warned_not_changed()
    {
        AppProject();
        Write("App/OrderService.cs", "namespace App;\r\npublic class OrderService { public string Key = \"Total\"; }\r\n");
        Write("App/Pages/Order.razor", "<p>@order.Total</p>\r\n");
        var service = Bytes("App/OrderService.cs");
        var razor = Bytes("App/Pages/Order.razor");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        CollectionAssert.AreEqual(service, Bytes("App/OrderService.cs"));
        CollectionAssert.AreEqual(razor, Bytes("App/Pages/Order.razor"));
        var all = string.Join(" | ", r.Warnings);
        Assert.Contains("OrderService.cs", all);
        Assert.Contains("Order.razor", all);
    }

    [TestMethod]
    public void Saved_json_data_is_warned()
    {
        AppProject();
        Write("data/orders.json", "[{\"Total\": 5}]");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        var all = string.Join(" | ", r.Warnings);
        Assert.Contains("Saved data in " + Path.Combine("data", "orders.json") + " still has 'Total'", all);
        Assert.Contains("under 'Amount'", all);
        Assert.Contains("[{\"Total\": 5}]", Read("data/orders.json"));
    }

    [TestMethod]
    public void A_name_in_an_anonymous_object_or_a_named_argument_is_not_reported_as_unbound()
    {
        AppProject();
        Write("App/OrderService.cs", """
            namespace App;
            public class OrderService
            {
                public void Pay(decimal Total) { }
                public void Run(Order order)
                {
                    var a = new { Total = 1 };
                    Pay(Total: 1);
                }
            }
            """);

        var ws = SymbolRename.CompileWorkspace(_workspace);
        var family = MemberFamily.Find(ws, "Order", "Total", MemberKind.Property);
        var edits = SymbolRename.Collect(ws, family.SymbolIds, "Total", "Amount", _workspace);

        Assert.IsEmpty(edits.Unbound, string.Join(", ", edits.Unbound));

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        var service = Read("App/OrderService.cs");
        Assert.Contains("new { Total = 1 }", service);
        Assert.Contains("Pay(Total: 1)", service);
        AssertCompiles();
    }

    [TestMethod]
    public void A_rename_that_only_changes_the_case_is_allowed_and_one_other_file_is_singular()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/Order.cs", "namespace App; public class Order { public decimal amount { get; set; } }");
        Write("App/OrderService.cs", "namespace App; public class OrderService { public decimal Get(Order o) => o.amount; }");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "amount", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        Assert.Contains("References updated in 1 other file: OrderService.cs.", r.Message);
        Assert.Contains("o.Amount", Read("App/OrderService.cs"));
        AssertCompiles();
    }

    [TestMethod]
    public void Saved_data_in_a_build_folder_is_not_reported_and_the_path_is_relative()
    {
        AppProject();
        Write("data/orders.json", "{\"Total\": 1}");
        Write("App/bin/Debug/old.json", "{\"Total\": 1}");
        Write("node_modules/x/y.json", "{\"Total\": 1}");

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        var all = string.Join(" | ", r.Warnings);
        Assert.Contains(Path.Combine("data", "orders.json"), all);
        Assert.DoesNotContain("old.json", all);
        Assert.DoesNotContain("y.json", all);
    }

    [TestMethod]
    public void A_clash_in_another_part_of_a_partial_family_class_refuses_and_changes_nothing()
    {
        InterfaceFamily();
        Write("App/Invoice.cs", "using Lib; namespace App; public partial class Invoice : ITotal { public decimal Total { get; set; } }");
        Write("App/Invoice.Validation.cs", "namespace App; public partial class Invoice { public decimal Amount => 0; }");
        var before = Directory.EnumerateFiles(_workspace, "*.cs", SearchOption.AllDirectories)
            .ToDictionary(f => f, File.ReadAllBytes);

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsFalse(r.Ok);
        Assert.Contains("Invoice", r.Message);
        foreach (var (file, bytes) in before)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file), file);
    }

    [TestMethod]
    public void A_family_file_that_is_not_utf8_refuses_and_changes_nothing()
    {
        InterfaceFamily();
        var invoice = Path.Combine(_workspace, "App/Invoice.cs");
        // 0xE9 is e-acute in Latin-1 and an invalid byte in UTF-8.
        File.WriteAllBytes(invoice, [.. File.ReadAllBytes(invoice), .. "// caf"u8.ToArray(), 0xE9]);
        var before = Directory.EnumerateFiles(_workspace, "*.cs", SearchOption.AllDirectories)
            .ToDictionary(f => f, File.ReadAllBytes);

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsFalse(r.Ok);
        foreach (var (file, bytes) in before)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file), file);
    }

    [TestMethod]
    public void A_method_call_and_method_group_in_another_class_are_renamed()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/Order.cs", "namespace App;\r\npublic class Order\r\n{\r\n    public void Ship() { }\r\n}\r\n");
        Write("App/OrderService.cs", """
            using System;
            namespace App;
            public class OrderService
            {
                public void Run(Order order)
                {
                    order.Ship();
                    Action a = order.Ship;
                    a();
                }
            }
            """);

        var r = ClassMethodEditService.Rename(_workspace, "Order", "Ship", "Dispatch");

        Assert.IsTrue(r.Ok, r.Message);
        foreach (var f in new[] { "App/Order.cs", "App/OrderService.cs" })
        {
            Assert.IsFalse(Mentions(Read(f), "Ship"), f);
            Assert.IsTrue(Mentions(Read(f), "Dispatch"), f);
        }

        Assert.Contains("Method 'Ship' renamed to 'Dispatch' in 'Order'.", r.Message);
        Assert.Contains("References updated in 1 other file: OrderService.cs.", r.Message);
        AssertCompiles();
    }

    [TestMethod]
    public void An_override_chain_renamed_from_the_base_renames_every_override()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/Shape.cs", "namespace Lib; public abstract class Shape { public abstract int Size(); }");
        Write("App/App.csproj", string.Format(Csproj, Ref("Core")));
        Write("App/Shapes.cs", """
            using Lib;
            namespace App;
            public class Box : Shape { public override int Size() => 1; }
            public class BigBox : Box { public override int Size() => 2; }
            """);

        var r = ClassMethodEditService.Rename(_workspace, "Shape", "Size", "Measure");

        Assert.IsTrue(r.Ok, r.Message);
        Assert.AreEqual("Shape", r.RenamedClasses[0]);
        CollectionAssert.AreEquivalent(new[] { "Shape", "Box", "BigBox" }, r.RenamedClasses.ToArray());
        Assert.Contains("Box (overrides Shape.Size)", r.Message);
        Assert.Contains("BigBox (overrides Box.Size)", r.Message);
        Assert.IsFalse(Mentions(Read("App/Shapes.cs"), "Size"));
        Assert.IsFalse(Mentions(Read("Core/Shape.cs"), "Size"));
        AssertCompiles();
    }

    [TestMethod]
    public void An_unlinked_overload_is_warned_and_kept()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/I.cs", "namespace Lib; public interface I { void Save(string s); }");
        Write("App/App.csproj", string.Format(Csproj, Ref("Core")));
        Write("App/Classes.cs", """
            using Lib;
            namespace App;
            public class C : I { public void Save(string s) { } public void Save(int i) { } }
            public class D : I { public void Save(string s) { } public void Save(int i) { } }
            """);

        var r = ClassMethodEditService.Rename(_workspace, "C", "Save", "Store");

        Assert.IsTrue(r.Ok, r.Message);
        Assert.Contains("(2 overloads)", r.Message);
        Assert.Contains("Save(int) in D was not renamed: it is not part of the family.", string.Join(" | ", r.Warnings));
        // C is the named class: every overload of the name follows, and C is not warned about.
        Assert.IsFalse(r.Warnings.Any(w => w.Contains("in C ", StringComparison.Ordinal)), string.Join(" | ", r.Warnings));
        var classes = Read("App/Classes.cs");
        Assert.Contains("public class C : I { public void Store(string s) { } public void Store(int i) { } }", classes);
        Assert.Contains("public class D : I { public void Store(string s) { } public void Save(int i) { } }", classes);
        Assert.Contains("void Store(string s)", Read("Core/I.cs"));
        AssertCompiles();
    }

    [TestMethod]
    // Spec: an interface member renamed from an explicit implementation renames the family.
    public void An_interface_property_renamed_from_an_explicit_implementation_renames_the_family()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/IShape.cs", "namespace Lib;\r\npublic interface IShape { int Area { get; } }\r\n");
        Write("App/App.csproj", string.Format(Csproj, Ref("Core")));
        Write("App/Circle.cs", "using Lib;\r\nnamespace App;\r\npublic class Circle : IShape { public int Area => 1; }\r\n");
        Write("App/Square.cs", "using Lib;\r\nnamespace App;\r\npublic class Square : IShape { int IShape.Area => 2; }\r\n");
        Write("App/Use.cs", "using Lib;\r\nnamespace App;\r\npublic class Use { public int Sum(IShape s, Circle c) => s.Area + c.Area; }\r\n");

        var r = ClassPropertyRenameService.Rename(_workspace, "Square", "Area", "Size");

        Assert.IsTrue(r.Ok, r.Message);
        Assert.AreEqual("Square", r.RenamedClasses[0]);
        CollectionAssert.AreEquivalent(new[] { "Square", "IShape", "Circle" }, r.RenamedClasses.ToArray());
        Assert.Contains("Circle (implements IShape.Area)", r.Message);
        Assert.Contains("int IShape.Size => 2;", Read("App/Square.cs"));
        Assert.Contains("s.Size + c.Size", Read("App/Use.cs"));
        foreach (var f in new[] { "Core/IShape.cs", "App/Circle.cs", "App/Square.cs", "App/Use.cs" })
            Assert.IsFalse(Mentions(Read(f), "Area"), f);
        AssertCompiles();
    }

    [TestMethod]
    // Spec: an override chain renamed from the most derived override renames the base too.
    public void An_override_chain_renamed_from_the_override_renames_the_chain()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/Shape.cs", "namespace Lib; public abstract class Shape { public abstract int Size(); }");
        Write("App/App.csproj", string.Format(Csproj, Ref("Core")));
        Write("App/Shapes.cs", """
            using Lib;
            namespace App;
            public class Box : Shape { public override int Size() => 1; }
            public class BigBox : Box { public override int Size() => 2; }
            public class Use { public int Run(Shape s, BigBox b) => s.Size() + b.Size(); }
            """);

        var r = ClassMethodEditService.Rename(_workspace, "BigBox", "Size", "Measure");

        Assert.IsTrue(r.Ok, r.Message);
        Assert.AreEqual("BigBox", r.RenamedClasses[0]);
        CollectionAssert.AreEquivalent(new[] { "BigBox", "Box", "Shape" }, r.RenamedClasses.ToArray());
        Assert.Contains("Box (overrides Shape.Size)", r.Message);
        Assert.Contains("Shape (overridden by Box.Size)", r.Message);
        Assert.IsFalse(Mentions(Read("App/Shapes.cs"), "Size"));
        Assert.IsFalse(Mentions(Read("Core/Shape.cs"), "Size"));
        AssertCompiles();
    }

    private Dictionary<string, byte[]> AllBytes() =>
        Directory.EnumerateFiles(_workspace, "*.cs", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);

    private static void AssertRefusedUnchanged(MemberRenameResult r, Dictionary<string, byte[]> before, string mentions)
    {
        Assert.IsFalse(r.Ok, r.Message);
        Assert.Contains(mentions, r.Message);
        Assert.IsEmpty(r.Warnings);
        Assert.IsEmpty(r.RenamedClasses);
        foreach (var (file, bytes) in before)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file), file);
    }

    [TestMethod]
    // P1: Special already has Amount; Total * 2 and s.Total would both have become Special.Amount.
    public void A_derived_class_that_already_has_the_new_name_refuses()
    {
        AppProject();
        Write("App/Special.cs", """
            namespace App;
            public class Special : Order
            {
                public decimal Amount { get; set; }
                public decimal Twice => Total * 2;
                public decimal Get(Special s) => s.Total;
            }
            """);
        var before = AllBytes();

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        AssertRefusedUnchanged(r, before, "Special");
    }

    [TestMethod]
    // P1b: the new Order.Amount would hide Base.Amount, and o.Amount + o.Total would add it twice.
    public void A_base_class_that_already_has_the_new_name_refuses()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/Base.cs", "namespace App;\r\npublic class Base { public decimal Amount { get; set; } }\r\n");
        Write("App/Order.cs", "namespace App;\r\npublic class Order : Base { public decimal Total { get; set; } }\r\n");
        Write("App/Use.cs", "namespace App;\r\npublic class Use { public decimal Sum(Order o) => o.Amount + o.Total; }\r\n");
        var before = AllBytes();

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        AssertRefusedUnchanged(r, before, "Base");
    }

    [TestMethod]
    // P2: the parameter Amount would capture the renamed use: Total + Amount -> Amount + Amount.
    public void A_parameter_with_the_new_name_at_a_use_refuses()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/Order.cs", "namespace App;\r\npublic class Order\r\n{\r\n    public decimal Total { get; set; }\r\n    public decimal Add(decimal Amount) => Total + Amount;\r\n}\r\n");
        var before = AllBytes();

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        AssertRefusedUnchanged(r, before, Path.Combine("App", "Order.cs") + ":5");
    }

    [TestMethod]
    // P5: d.Log("x") called Base.Log(object); after the rename it would call D.Log(string).
    public void A_method_renamed_to_an_inherited_methods_name_refuses()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/Base.cs", "namespace App;\r\npublic class Base { public void Log(object o) { } }\r\n");
        Write("App/D.cs", "namespace App;\r\npublic class D : Base { public void Write(string s) { } }\r\n");
        Write("App/Use.cs", "namespace App;\r\npublic class Use { public void Run(D d) { d.Log(\"x\"); d.Write(\"y\"); } }\r\n");
        var before = AllBytes();

        var r = ClassMethodEditService.Rename(_workspace, "D", "Write", "Log");

        AssertRefusedUnchanged(r, before, "Base");
    }

    [TestMethod]
    // E1: d.Log("x") called the extension Ext.Log and is not a use of Write, so nothing edits it;
    // after the rename the instance method D.Log would win.
    public void An_extension_method_call_that_the_new_name_would_take_over_refuses()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/D.cs", "namespace App;\r\npublic class D { public void Write(string s) { } }\r\n");
        Write("App/Ext.cs", "namespace App;\r\npublic static class Ext { public static void Log(this D d, string s) { } }\r\n");
        Write("App/Use.cs", "namespace App;\r\npublic class Use\r\n{\r\n    public void Run(D d) { d.Log(\"x\"); }\r\n}\r\n");
        var before = AllBytes();

        var r = ClassMethodEditService.Rename(_workspace, "D", "Write", "Log");

        AssertRefusedUnchanged(r, before, Path.Combine("App", "Use.cs") + ":4");
    }

    [TestMethod]
    // Round 3: the implementing part of a partial method has its own location; both parts are one
    // member and one overload.
    public void A_partial_method_is_renamed_in_both_parts()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/D.cs", "namespace App;\r\npublic partial class D\r\n{\r\n    public partial void Write(string s);\r\n}\r\n");
        Write("App/D.Impl.cs", "namespace App;\r\npublic partial class D\r\n{\r\n    public partial void Write(string s) { }\r\n}\r\n");
        Write("App/Use.cs", "namespace App;\r\npublic class Use { public void Run(D d) => d.Write(\"x\"); }\r\n");

        var r = ClassMethodEditService.Rename(_workspace, "D", "Write", "Emit");

        Assert.IsTrue(r.Ok, r.Message);
        Assert.DoesNotContain("overloads", r.Message);
        foreach (var f in new[] { "App/D.cs", "App/D.Impl.cs", "App/Use.cs" })
        {
            Assert.IsFalse(Mentions(Read(f), "Write"), f);
            Assert.IsTrue(Mentions(Read(f), "Emit"), f);
        }

        AssertCompiles();
    }

    [TestMethod]
    // Round 3: a C# 13 partial property, declared in one file and implemented in another.
    public void A_partial_property_is_renamed_in_both_parts()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/D.cs", "namespace App;\r\npublic partial class D\r\n{\r\n    public partial decimal Total { get; set; }\r\n}\r\n");
        Write("App/D.Impl.cs", "namespace App;\r\npublic partial class D\r\n{\r\n    private decimal _total;\r\n    public partial decimal Total { get => _total; set => _total = value; }\r\n}\r\n");
        Write("App/Use.cs", "namespace App;\r\npublic class Use { public decimal Get(D d) => d.Total; }\r\n");

        var r = ClassPropertyRenameService.Rename(_workspace, "D", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        foreach (var f in new[] { "App/D.cs", "App/D.Impl.cs", "App/Use.cs" })
        {
            Assert.IsFalse(Mentions(Read(f), "Total"), f);
            Assert.IsTrue(Mentions(Read(f), "Amount"), f);
        }

        AssertCompiles();
    }

    [TestMethod]
    // The checks above must not refuse what cannot change meaning: a type named like the new
    // name, a local of that name read on the right of an initialiser, an unrelated class's member.
    public void Names_that_cannot_capture_a_use_do_not_refuse()
    {
        AppProject();
        Write("App/Amount.cs", "namespace App;\r\npublic class Amount { }\r\n");
        Write("App/Other.cs", "namespace App;\r\npublic class Other { public decimal Amount { get; set; } }\r\n");
        Write("App/OrderService.cs", """
            namespace App;
            public class OrderService
            {
                public Order Make()
                {
                    decimal Amount = 3;
                    return new Order { Total = Amount };
                }
            }
            """);

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        Assert.IsTrue(r.Ok, r.Message);
        Assert.Contains("new Order { Amount = Amount }", Read("App/OrderService.cs"));
        AssertCompiles();
    }

    [TestMethod]
    // P7: Invoice's Total is declared by its record parameter. It was reported renamed, i.Total
    // was renamed, and Invoice.cs was left as it was (CS0535, CS1061).
    public void A_positional_record_parameter_in_the_family_refuses()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/ITotal.cs", "namespace App;\r\npublic interface ITotal { decimal Total { get; } }\r\n");
        Write("App/Invoice.cs", "namespace App;\r\npublic record Invoice(decimal Total) : ITotal;\r\n");
        Write("App/Order.cs", "namespace App;\r\npublic class Order : ITotal { public decimal Total { get; set; } }\r\n");
        Write("App/Use.cs", "namespace App;\r\npublic class Use { public decimal Get(ITotal i) => i.Total; }\r\n");
        var before = AllBytes();

        var r = ClassPropertyRenameService.Rename(_workspace, "Order", "Total", "Amount");

        AssertRefusedUnchanged(r, before, "'Total' in Invoice is a positional record parameter");
    }

    [TestMethod]
    // Minor 8: D's save(int) is not in the family and keeps its name, so after a case-only rename
    // D would hold Save and save, which every later edit has to refuse as ambiguous.
    public void A_case_only_rename_beside_an_unlinked_overload_in_a_family_class_is_refused()
    {
        Write("Core/Core.csproj", string.Format(Csproj, ""));
        Write("Core/I.cs", "namespace Lib; public interface I { void save(string s); }");
        Write("App/App.csproj", string.Format(Csproj, Ref("Core")));
        Write("App/C.cs", "using Lib; namespace App; public class C : I { public void save(string s) { } }");
        Write("App/D.cs", "using Lib; namespace App; public class D : I { public void save(string s) { } public void save(int i) { } }");
        var before = Directory.EnumerateFiles(_workspace, "*.cs", SearchOption.AllDirectories)
            .ToDictionary(f => f, File.ReadAllBytes);

        var r = ClassMethodEditService.Rename(_workspace, "C", "save", "Save");

        Assert.IsFalse(r.Ok, r.Message);
        Assert.Contains("'D' already has a method named 'save'", r.Message);
        Assert.IsEmpty(r.Warnings);
        Assert.IsEmpty(r.RenamedClasses);
        foreach (var (file, bytes) in before)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file), file);
    }

    [TestMethod]
    public void Overriding_a_framework_method_is_refused()
    {
        Write("App/App.csproj", string.Format(Csproj, ""));
        Write("App/Item.cs", "namespace App; public class Item { public override string ToString() => \"\"; }");
        var before = Bytes("App/Item.cs");

        var r = ClassMethodEditService.Rename(_workspace, "Item", "ToString", "Describe");

        Assert.IsFalse(r.Ok);
        Assert.Contains("from the framework", r.Message);
        Assert.IsEmpty(r.Warnings);
        Assert.IsEmpty(r.RenamedClasses);
        CollectionAssert.AreEqual(before, Bytes("App/Item.cs"));
    }
}
