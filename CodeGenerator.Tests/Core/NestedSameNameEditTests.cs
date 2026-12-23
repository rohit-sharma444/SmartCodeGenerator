using CodeGenerationEngine.Core;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// A file holding a top-level type and, nested in another type, one of the same name. The command
/// finds the top-level one (as rename and remove already do), and the edit has to land there too:
/// it went into the nested Invoice.Line, the first of that name in the file.
/// </summary>
[TestClass]
public sealed class NestedSameNameEditTests
{
    private const string InvoiceSource =
        "namespace Shop;\n\npublic class Invoice\n{\n    public class Line\n    {\n    }\n}\n\n"
        + "public class Line\n{\n    public int Qty { get; set; }\n}\n";

    private string _root = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "cg_nest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Shop.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(_root, "Invoice.cs"), InvoiceSource);
    }

    [TestCleanup]
    public void TearDown()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private TypeDeclarationSyntax Type(bool nested) =>
        CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(_root, "Invoice.cs"))).GetRoot()
            .DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "Line" && (c.Parent is TypeDeclarationSyntax) == nested);

    [TestMethod]
    public void A_property_goes_into_the_top_level_type()
    {
        Assert.IsTrue(ClassPropertyService.AddProperty(_root, "Line", "Price", "decimal", out var message), message);

        Assert.IsTrue(Type(nested: false).Members.OfType<PropertyDeclarationSyntax>().Any(p => p.Identifier.Text == "Price"));
        Assert.IsFalse(Type(nested: true).Members.Any());
    }
    [TestMethod]
    public void A_base_type_goes_onto_the_top_level_type()
    {
        File.WriteAllText(Path.Combine(_root, "EntityBase.cs"), "namespace Shop;\n\npublic class EntityBase { }\n");

        Assert.IsTrue(ClassInheritanceService.AddInheritance(_root, "Line", "EntityBase", out var message), message);

        Assert.IsNotNull(Type(nested: false).BaseList);
        Assert.IsNull(Type(nested: true).BaseList);
    }
}
