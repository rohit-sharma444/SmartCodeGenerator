using CodeGenerationEngine.Core;

namespace CodeGenerator.Tests.Core;

[TestClass]
public sealed class ProjectCompilerTests
{
    private string _workspace = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _workspace = Path.Combine(Path.GetTempPath(), "cg_compile_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workspace);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private void Write(string name, string code) =>
        File.WriteAllText(Path.Combine(_workspace, name), code);

    [TestMethod]
    public void Reports_success_for_a_clean_workspace()
    {
        Write("Customer.cs", "namespace Shop { public class Customer { public int Id { get; set; } } }");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsTrue(result.Success, result.Report());
        Assert.AreEqual(1, result.FileCount);
        Assert.IsEmpty(result.Errors);
    }

    // A generated app's own test project reported an error for every xunit name in it. A restored
    // project says which assemblies its packages bring.
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Uses_the_packages_of_a_restored_project(bool restored)
    {
        // Not an assembly this test run has: those are in the runtime reference set already.
        var package = Compiler.CompileSources([("Widget.cs", "namespace Lib { public class Widget { } }")]).AssemblyBytes!;
        Write("App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Lib\" Version=\"1.0.0\" /></ItemGroup></Project>");
        Write("Uses.cs", "namespace App { public class Uses { public Lib.Widget Value { get; set; } = new(); } }");

        if (restored)
        {
            var folder = Path.Combine(_workspace, "packages");
            Directory.CreateDirectory(Path.Combine(folder, "lib", "1.0.0", "lib", "net10.0"));
            File.WriteAllBytes(Path.Combine(folder, "lib", "1.0.0", "lib", "net10.0", "Lib.dll"), package);
            Directory.CreateDirectory(Path.Combine(_workspace, "obj"));
            File.WriteAllText(Path.Combine(_workspace, "obj", "project.assets.json"), $$"""
                {
                  "targets": { "net10.0": { "Lib/1.0.0": { "type": "package",
                    "compile": { "lib/net10.0/Lib.dll": {}, "lib/net10.0/_._": {} } } } },
                  "libraries": { "Lib/1.0.0": { "type": "package", "path": "lib/1.0.0" } },
                  "packageFolders": { {{System.Text.Json.JsonSerializer.Serialize(folder)}}: {} }
                }
                """);
        }

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.AreEqual(restored, result.Success, result.Report());
        if (!restored)
            StringAssert.Contains(result.Report(), "App.csproj uses packages that are not restored");
    }

    [TestMethod]
    public void A_project_outside_the_folder_is_referenced_but_not_reported_on()
    {
        foreach (var name in new[] { "App", "App.Tests" })
            Directory.CreateDirectory(Path.Combine(_workspace, name));
        Write("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
        Write("App/Order.cs", "namespace App { public class Order { } }");
        Write("App/Program.cs", "System.Console.WriteLine();");
        Write("App/Broken.cs", "namespace App { public class Broken { public Missing M; } }");
        Write("App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"..\\App\\App.csproj\" /></ItemGroup></Project>");
        Write("App.Tests/OrderTests.cs", "namespace App.Tests { public class OrderTests { public Order Value = new(); } }");

        var broken = ProjectCompiler.CompileWorkspace(Path.Combine(_workspace, "App.Tests"));
        Assert.DoesNotContain("Missing", broken.Report());

        Write("App/Broken.cs", "namespace App { public class Broken { } }");
        var result = ProjectCompiler.CompileWorkspace(Path.Combine(_workspace, "App.Tests"));

        Assert.IsTrue(result.Success, result.Report());
        Assert.AreEqual(1, result.FileCount);
    }

    // One compilation over all files, so a type declared in another file resolves.
    // Compiler.Compile(string) is one tree per call and would report CS0246 here.
    [TestMethod]
    public void Resolves_a_type_declared_in_another_file()
    {
        Write("Customer.cs", "namespace Shop { public class Customer { public Address Home { get; set; } = new(); } }");
        Write("Address.cs", "namespace Shop { public class Address { public string City { get; set; } = \"\"; } }");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsTrue(result.Success, result.Report());
        Assert.AreEqual(2, result.FileCount);
    }

    [TestMethod]
    public void Reports_a_real_diagnostic_with_file_and_line()
    {
        Write("Broken.cs", "namespace Shop\n{\n    public class Broken { public int Id { get; set } }\n}");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsFalse(result.Success);
        Assert.IsNotEmpty(result.Errors);
        StringAssert.Contains(result.Errors[0], "Broken.cs");
        StringAssert.Contains(result.Errors[0], "(3,");
    }

    [TestMethod]
    public void Caps_the_reported_diagnostics_but_reports_the_total()
    {
        for (var i = 0; i < 30; i++)
            Write($"Broken{i}.cs", $"public class Broken{i} {{ public int Id {{ get; set }} }}");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsFalse(result.Success);
        Assert.HasCount(ProjectCompiler.MaxReportedErrors, result.Errors);
        Assert.IsGreaterThan(ProjectCompiler.MaxReportedErrors, result.TotalErrors,
            $"Expected more than {ProjectCompiler.MaxReportedErrors} errors, got {result.TotalErrors}.");
        StringAssert.Contains(result.Report(), result.TotalErrors.ToString());
    }

    [TestMethod]
    public void An_empty_workspace_succeeds_and_says_it_found_nothing()
    {
        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsTrue(result.Success);
        Assert.AreEqual(0, result.FileCount);
        StringAssert.Contains(result.Report(), "No C# files");
    }

    [TestMethod]
    public void A_missing_root_fails_rather_than_claiming_success()
    {
        var result = ProjectCompiler.CompileWorkspace(Path.Combine(_workspace, "nope"));

        Assert.IsFalse(result.Success);
    }

    // bin/ and obj/ hold generated duplicates of the same types; compiling them
    // produces CS0101 noise that has nothing to do with the user's code.
    [TestMethod]
    public void Skips_bin_and_obj()
    {
        Write("Customer.cs", "namespace Shop { public class Customer { } }");
        var obj = Path.Combine(_workspace, "obj");
        Directory.CreateDirectory(obj);
        File.WriteAllText(Path.Combine(obj, "Customer.cs"), "namespace Shop { public class Customer { } }");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.AreEqual(1, result.FileCount);
        Assert.IsTrue(result.Success, result.Report());
    }

    private void WriteProject(string folder, string csproj)
    {
        Directory.CreateDirectory(Path.Combine(_workspace, folder));
        File.WriteAllText(Path.Combine(_workspace, folder, folder + ".csproj"), csproj);
    }

    private void WriteIn(string folder, string name, string code) =>
        File.WriteAllText(Path.Combine(_workspace, folder, name), code);

    private const string ConsoleCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType>"
        + "<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>"
        + "<Nullable>enable</Nullable></PropertyGroup></Project>";

    // dotnet new console writes Program.cs as Console.WriteLine("Hello, World!") with no using:
    // the SDK's implicit global usings supply System. Every fresh console project reported CS0103.
    [TestMethod]
    public void A_fresh_console_project_compiles_with_the_sdk_implicit_usings()
    {
        WriteProject("App", ConsoleCsproj);
        WriteIn("App", "Program.cs", "Console.WriteLine(\"Hello, World!\");");
        WriteIn("App", "Order.cs",
            "namespace App; public class Order { public List<string> Lines { get; } = new(); "
            + "public decimal Total { get; set; } public Task Save() => File.WriteAllTextAsync(\"x\", \"\"); }");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsTrue(result.Success, result.Report());
    }

    [TestMethod]
    public void A_project_without_implicit_usings_still_needs_its_own()
    {
        WriteProject("Lib", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>"
            + "<TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        WriteIn("Lib", "A.cs", "namespace Lib; public class A { public void M() => Console.WriteLine(); }");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Report(), "CS0103");
    }

    // Two projects may each declare Shop.Customer; they are two assemblies, not a duplicate.
    [TestMethod]
    public void Each_project_compiles_on_its_own()
    {
        WriteProject("One", ConsoleCsproj);
        WriteProject("Two", ConsoleCsproj);
        WriteIn("One", "Customer.cs", "namespace Shop; public class Customer { }");
        WriteIn("Two", "Customer.cs", "namespace Shop; public class Customer { }");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsTrue(result.Success, result.Report());
        Assert.AreEqual(2, result.FileCount);
    }

    [TestMethod]
    public void A_project_sees_the_types_of_a_project_it_references()
    {
        WriteProject("Core", ConsoleCsproj.Replace("<OutputType>Exe</OutputType>", ""));
        WriteProject("App", ConsoleCsproj.Replace("</Project>",
            "<ItemGroup><ProjectReference Include=\"..\\Core\\Core.csproj\" /></ItemGroup></Project>"));
        WriteIn("Core", "Customer.cs", "namespace Core; public class Customer { public string Name { get; set; } = \"\"; }");
        WriteIn("App", "Program.cs", "var c = new Core.Customer(); Console.WriteLine(c.Name);");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsTrue(result.Success, result.Report());
    }

    [TestMethod]
    public void Validate_project_is_recognized()
    {
        Assert.AreEqual(
            CodeGenerationEngine.Models.IntentType.ValidateProject,
            NaturalLanguageBridge.CommandFront.Parse("validate project", "").Intent);
    }

    // Every console/webapi/worker app `build app:` generates has a Program.cs using
    // top-level statements (see AppScaffolding/ConsoleProgramTemplate.cs). Compiling
    // top-level statements as a library is CS8805, which is an error but not the
    // user's defect -- it is an artifact of how ProjectCompiler chooses to compile.
    [TestMethod]
    public void A_top_level_statement_Program_does_not_report_a_spurious_error()
    {
        Write("Program.cs", "System.Console.WriteLine(\"hello\");");
        Write("Customer.cs", "namespace Shop { public class Customer { public int Id { get; set; } } }");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.IsTrue(result.Success, result.Report());
        Assert.AreEqual(2, result.FileCount);
    }

    // `delete class` moves the file to DeletedClasses/<Name>_<timestamp>.cs without
    // renaming the type inside it. Re-creating a class of that name must not collide
    // with its own deliberately-deleted predecessor as a CS0101 duplicate.
    [TestMethod]
    public void Skips_DeletedClasses()
    {
        Write("Customer.cs", "namespace Shop { public class Customer { } }");
        var deleted = Path.Combine(_workspace, "DeletedClasses");
        Directory.CreateDirectory(deleted);
        File.WriteAllText(Path.Combine(deleted, "Customer_20260101120000.cs"),
            "namespace Shop { public class Customer { } }");

        var result = ProjectCompiler.CompileWorkspace(_workspace);

        Assert.AreEqual(1, result.FileCount);
        Assert.IsTrue(result.Success, result.Report());
    }
}
