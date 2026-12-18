using CodeGenerationEngine.Helper;

namespace CodeGenerator.Tests.Helper;

[TestClass]
public class TargetFrameworksTests
{
    [TestMethod]
    [DataRow("net10.0")]
    [DataRow("net10.0-windows")]
    [DataRow("NET10.0-Windows10.0.19041.0")]
    [DataRow("net8.0")]
    [DataRow("net5.0")]
    [DataRow("netcoreapp3.0")]
    [DataRow("netcoreapp3.1")]
    [DataRow(" net9.0 ")]
    public void A_modern_framework_has_the_annotations_built_in(string tfm)
        => Assert.IsTrue(TargetFrameworks.HasDataAnnotationsBuiltIn(tfm), tfm);

    [TestMethod]
    [DataRow("netstandard2.0")]
    [DataRow("netstandard2.1")]
    [DataRow("netcoreapp2.1")]
    [DataRow("netcoreapp1.0")]
    [DataRow("net48")]
    [DataRow("net472")]
    [DataRow("net4.8")]
    [DataRow("net")]
    [DataRow("")]
    [DataRow("$(MyFramework)")]
    [DataRow("net99999999999.0")]
    public void An_old_or_unknown_framework_does_not(string tfm)
        => Assert.IsFalse(TargetFrameworks.HasDataAnnotationsBuiltIn(tfm), tfm);
}
