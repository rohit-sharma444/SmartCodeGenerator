using CodeGenerationEngine.Models;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeGenerationEngine.Core;

public static class AnalyzeProjectCommand
{
    public static CommandReport Execute(ParsedCommand command, string workspace)
    {
        var projectName = command.ProjectName;

        if (string.IsNullOrWhiteSpace(projectName))
            projectName = ProjectManager.CurrentProject?.ProjectName;

        if (string.IsNullOrWhiteSpace(projectName))
            return CommandReport.Failed("No project selected.");

        var projectPath = Directory
            .GetDirectories(workspace)
            .FirstOrDefault(d =>
                Path.GetFileName(d)
                    .Equals(projectName,
                        StringComparison.OrdinalIgnoreCase));

        if (projectPath == null)
            return CommandReport.Failed($"Project '{projectName}' not found.");

        // The project's own source: build output under obj (and kept copies of deleted classes) were
        // counted too, and the file count was printed as "Classes: 2" above the real "Classes: 1".
        var csFiles = ClassFiles.Under(projectPath).ToArray();
        if (csFiles.Length == 0)
            return CommandReport.Failed($"Project '{projectName}' has no source files to analyze.");

        var sb = new StringBuilder();

        sb.AppendLine($"Project: {projectName}");
        sb.AppendLine();

        sb.AppendLine($"Files: {csFiles.Length}");

        // By name: the partial declarations of one class (Customer.cs, Customer.Validation.cs) are one class.
        var classNames = new HashSet<string>(StringComparer.Ordinal);
        int propertyCount = 0;
        int methodCount = 0;

        foreach (var file in csFiles)
        {
            var code = File.ReadAllText(file);
            var tree = CSharpSyntaxTree.ParseText(code);
            var root = tree.GetRoot();

            classNames.UnionWith(root.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Select(c => string.Join(".", c.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text))));
            propertyCount += root.DescendantNodes()
                .OfType<PropertyDeclarationSyntax>()
                .Count();
            methodCount += root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Count();
        }

        sb.AppendLine($"Classes: {classNames.Count}");
        sb.AppendLine($"Properties: {propertyCount}");
        sb.AppendLine($"Methods: {methodCount}");

        var folders = Directory
            .GetDirectories(projectPath, "*",
                SearchOption.AllDirectories)
            .Length;

        sb.AppendLine($"Folders: {folders}");

        return CommandReport.Done(sb.ToString());
    }

    private static int CountProperties(string code)
    {
        return Regex.Matches(
            code,
            @"\{\s*get;\s*set;\s*\}")
            .Count;
    }

    private static int CountMethods(string code)
    {
        return Regex.Matches(
            code,
            @"(public|private|protected|internal)\s+.*?\(")
            .Count;
    }
}