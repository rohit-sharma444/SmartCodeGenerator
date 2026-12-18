using System.Xml.Linq;
using CodeGenerationEngine.Core;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// What <see cref="ProjectFileUpdater"/> may put in a .csproj.
/// </summary>
/// <remarks>
/// It used to add an explicit <c>&lt;Compile Include="Order.cs"/&gt;</c> for every class generated.
/// Every project this tool creates is SDK-style, and the SDK globs <c>.cs</c> from the project
/// directory by default — so that entry is a duplicate, and the project stops building with
/// <c>NETSDK1022</c>. The tool reported "Compiled." because it compiles the class in isolation,
/// never the project.
/// <para>
/// Nothing covered this file before, which is how it shipped.
/// </para>
/// </remarks>
[TestClass]
public class ProjectFileUpdaterTests
{
    /// <summary>An SDK-style project, as every `dotnet new` template produces.</summary>
    private const string SdkProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
          </PropertyGroup>
        </Project>
        """;

    private static string NewProjectDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "scg-pfu-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(dir);

        return dir;
    }

    private static (string Csproj, string ClassFile) Scaffold(
        string directory, string code, string framework = "net10.0")
    {
        var csproj = Path.Combine(directory, "Shop.csproj");
        var classFile = Path.Combine(directory, "Order.cs");

        File.WriteAllText(csproj, SdkProject.Replace("net10.0", framework, StringComparison.Ordinal));
        File.WriteAllText(classFile, code);

        return (csproj, classFile);
    }

    private static IReadOnlyList<XElement> CompileItems(string csproj)
        => XDocument.Load(csproj)
            .Descendants()
            .Where(x => x.Name.LocalName == "Compile")
            .ToList();

    [TestMethod]
    public void NoCompileItemIsAddedForAGeneratedClass()
    {
        var directory = NewProjectDirectory();

        try
        {
            var (csproj, classFile) = Scaffold(directory, "public class Order { }");

            ProjectFileUpdater.Update(csproj, classFile, "public class Order { }");

            Assert.IsEmpty(CompileItems(csproj),
                "an explicit Compile item duplicates the SDK's default glob (NETSDK1022)");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void ARepeatedUpdateStillAddsNothing()
    {
        // Generating over an existing class is normal; two entries would be twice as broken.
        var directory = NewProjectDirectory();

        try
        {
            var (csproj, classFile) = Scaffold(directory, "public class Order { }");

            ProjectFileUpdater.Update(csproj, classFile, "public class Order { }");
            ProjectFileUpdater.Update(csproj, classFile, "public class Order { }");

            Assert.IsEmpty(CompileItems(csproj));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void TheAnnotationsPackageIsStillAddedWhenTheCodeNeedsIt()
    {
        // The other half of Update's job — on a framework without DataAnnotations built in, a
        // [Required] attribute needs that package reference. Removing the Compile item must not
        // take it out.
        var directory = NewProjectDirectory();

        try
        {
            var (csproj, classFile) = Scaffold(directory, "x", "netstandard2.0");

            ProjectFileUpdater.Update(csproj, classFile,
                "public class Order { [Required] public string Reference { get; set; } }");

            var packages = XDocument.Load(csproj)
                .Descendants()
                .Where(x => x.Name.LocalName == "PackageReference")
                .Select(x => x.Attribute("Include")?.Value)
                .ToList();

            CollectionAssert.Contains(packages, "System.ComponentModel.Annotations");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void ThatPackageIsNotAddedTwice()
    {
        var directory = NewProjectDirectory();

        try
        {
            var (csproj, classFile) = Scaffold(directory, "x", "netstandard2.0");

            const string code = "public class Order { [Required] public string R { get; set; } }";

            ProjectFileUpdater.Update(csproj, classFile, code);
            ProjectFileUpdater.Update(csproj, classFile, code);

            var count = XDocument.Load(csproj)
                .Descendants()
                .Count(x => x.Name.LocalName == "PackageReference"
                            && x.Attribute("Include")?.Value == "System.ComponentModel.Annotations");

            Assert.AreEqual(1, count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static int AnnotationReferences(string csproj)
        => XDocument.Load(csproj)
            .Descendants()
            .Count(x => x.Name.LocalName == "PackageReference"
                        && x.Attribute("Include")?.Value == "System.ComponentModel.Annotations");

    /// <summary>
    /// .NET 5 and later carry System.ComponentModel.DataAnnotations themselves: the package adds
    /// nothing, and the next restore would download it for no reason.
    /// </summary>
    [TestMethod]
    [DataRow("net10.0")]
    [DataRow("net10.0-windows")]
    [DataRow("net8.0;net10.0")]
    public void A_modern_project_gets_no_package_for_Required(string framework)
    {
        var directory = NewProjectDirectory();

        try
        {
            var (csproj, classFile) = Scaffold(directory, "x", framework);
            if (framework.Contains(';', StringComparison.Ordinal))
                File.WriteAllText(csproj, File.ReadAllText(csproj).Replace("TargetFramework>", "TargetFrameworks>", StringComparison.Ordinal));

            var before = File.ReadAllBytes(csproj);

            ProjectFileUpdater.Update(csproj, classFile,
                "public class Order { [Required] public string Reference { get; set; } }");

            CollectionAssert.AreEqual(before, File.ReadAllBytes(csproj));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>One old framework in a multi-target list is enough to need it.</summary>
    [TestMethod]
    public void A_project_that_also_targets_an_old_framework_still_gets_it()
    {
        var directory = NewProjectDirectory();

        try
        {
            var (csproj, classFile) = Scaffold(directory, "x", "net10.0;netstandard2.0");
            File.WriteAllText(csproj, File.ReadAllText(csproj).Replace("TargetFramework>", "TargetFrameworks>", StringComparison.Ordinal));

            ProjectFileUpdater.Update(csproj, classFile,
                "public class Order { [Required] public string Reference { get; set; } }");

            Assert.AreEqual(1, AnnotationReferences(csproj));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// A project file that does not name its framework (Directory.Build.props sets it) cannot be
    /// read here, so it keeps the old behaviour and gets the reference.
    /// </summary>
    [TestMethod]
    public void A_project_that_does_not_name_its_framework_still_gets_it()
    {
        var directory = NewProjectDirectory();

        try
        {
            var (csproj, classFile) = Scaffold(directory, "x");
            File.WriteAllText(csproj, "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n");

            ProjectFileUpdater.Update(csproj, classFile,
                "public class Order { [Required] public string Reference { get; set; } }");

            Assert.AreEqual(1, AnnotationReferences(csproj));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void TheProjectFileRemainsValidXmlAndKeepsItsSettings()
    {
        var directory = NewProjectDirectory();

        try
        {
            var (csproj, classFile) = Scaffold(directory, "x");

            ProjectFileUpdater.Update(csproj, classFile, "public class Order { }");

            var doc = XDocument.Load(csproj);

            Assert.AreEqual("Project", doc.Root!.Name.LocalName);
            Assert.Contains("net10.0", doc.ToString());
            Assert.Contains("Exe", doc.ToString());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void AMissingOrUnreadableProjectFileIsIgnored()
    {
        // Generating a class with no project selected is a supported flow; it must not throw.
        ProjectFileUpdater.Update(null, "Order.cs", "public class Order { }");
        ProjectFileUpdater.Update(string.Empty, "Order.cs", "public class Order { }");
        ProjectFileUpdater.Update(
            Path.Combine(Path.GetTempPath(), "scg-no-such-" + Guid.NewGuid().ToString("N") + ".csproj"),
            "Order.cs",
            "public class Order { }");
    }
}
