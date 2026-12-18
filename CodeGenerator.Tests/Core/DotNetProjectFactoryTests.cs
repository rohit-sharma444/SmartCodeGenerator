using CodeGenerationEngine.Factory;
using CodeGenerationEngine.Models;

namespace CodeGenerator.Tests.Core;

[TestClass]
public class DotNetProjectFactoryTests
{
    /// <summary>
    /// .NET 10 carries System.ComponentModel.DataAnnotations itself. The factory used to run
    /// `dotnet add package System.ComponentModel.Annotations` on every project anyway: 2-3 s
    /// asking nuget.org for a package that adds nothing, twice for every `build app:` (the app
    /// and its tests), and a warning with no network.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_net10_project_gets_no_annotations_package()
    {
        var folder = Path.Combine(@"C:\cg-t", "f" + Guid.NewGuid().ToString("N")[..8], "Lib");

        try
        {
            var created = DotNetProjectFactory.CreateProject(new ProjectRequest
            {
                ProjectName = "Lib",
                OutputFolder = folder,
                ProjectType = DotNetProjectType.ClassLibrary,
                Framework = "net10.0"
            });

            Assert.IsTrue(created.Success, created.Message);

            var csproj = File.ReadAllText(Path.Combine(folder, "Lib.csproj"));
            Assert.DoesNotContain("System.ComponentModel.Annotations", csproj);
            Assert.DoesNotContain("Warning", created.Message);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true); }
            catch (IOException) { }
        }
    }
}
