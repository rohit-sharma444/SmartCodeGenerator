using System.Text;
using CodeGenerationEngine.Models;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGenerationEngine.Core;

public static class AnalyzeClassCommand
{
    public static CommandReport Execute(
        ParsedCommand command,
        string workspace)
    {
        if (string.IsNullOrWhiteSpace(command.ClassName))
            return CommandReport.Failed("Please specify a class name.");

        // Found the way the edit commands find it: the selected project's class (this searched the
        // whole workspace and took the first file), and a name two files share refused.
        if (!ClassFiles.TryFindToRead(workspace, command.ClassName, out var file, out var ambiguous))
            return CommandReport.Failed(ambiguous);

        if (file == null)
            return CommandReport.Failed($"Class '{command.ClassName}' not found.");

        var code = File.ReadAllText(file);

        var tree = CSharpSyntaxTree.ParseText(code);
        var root = tree.GetRoot();

        // The declaration with the name asked for, not the first in the file: a Customer.cs that
        // declared CustomerNote first was reported as CustomerNote. Exact case first, as the file
        // was matched without case.
        var declarations = root
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .ToList();
        var classNode =
            declarations.FirstOrDefault(d => d.Identifier.Text.Equals(command.ClassName, StringComparison.Ordinal))
            ?? declarations.FirstOrDefault(d => d.Identifier.Text.Equals(command.ClassName, StringComparison.OrdinalIgnoreCase));

        if (classNode == null)
            return CommandReport.Failed($"{Path.GetFileName(file)} does not declare '{command.ClassName}'.");

        return CommandReport.Done(BuildReport(file, classNode, code));
    }

    private static string BuildReport(
        string file,
        TypeDeclarationSyntax classNode,
        string code)
    {
        var sb = new StringBuilder();

        var properties = classNode.Members
            .OfType<PropertyDeclarationSyntax>()
            .ToList();

        var methods = classNode.Members
            .OfType<MethodDeclarationSyntax>()
            .ToList();

        var fields = classNode.Members
            .OfType<FieldDeclarationSyntax>()
            .ToList();

        var constructors = classNode.Members
            .OfType<ConstructorDeclarationSyntax>()
            .ToList();

        var interfaces = classNode.BaseList?
            .Types
            .Select(x => x.ToString())
            .ToList() ?? [];

        sb.AppendLine($"Class: {classNode.Identifier.Text}");
        sb.AppendLine($"File : {Path.GetFileName(file)}");
        sb.AppendLine();

        sb.AppendLine($"Properties   : {properties.Count}");
        sb.AppendLine($"Methods      : {methods.Count}");
        sb.AppendLine($"Fields       : {fields.Count}");
        sb.AppendLine($"Constructors : {constructors.Count}");

        if (interfaces.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Inheritance:");

            foreach (var item in interfaces)
                sb.AppendLine($" - {item}");
        }

        sb.AppendLine();
        sb.AppendLine($"Lines Of Code: {code.Split('\n').Length}");

        AnalyzeWarnings(
            sb,
            classNode,
            methods,
            properties,
            code);

        return sb.ToString();
    }

    private static void AnalyzeWarnings(
        StringBuilder sb,
        TypeDeclarationSyntax classNode,
        List<MethodDeclarationSyntax> methods,
        List<PropertyDeclarationSyntax> properties,
        string code)
    {
        sb.AppendLine();
        sb.AppendLine("Warnings:");

        bool found = false;

        if (methods.Count > 20)
        {
            found = true;
            sb.AppendLine(
                $" ⚠ High method count ({methods.Count})");
        }

        if (properties.Count > 30)
        {
            found = true;
            sb.AppendLine(
                $" ⚠ High property count ({properties.Count})");
        }

        var lines = code.Split('\n').Length;

        if (lines > 500)
        {
            found = true;
            sb.AppendLine(
                $" ⚠ Large class ({lines} lines)");
        }

        var publicMethods = methods
            .Where(m =>
                m.Modifiers.Any(x =>
                    x.Text == "public"))
            .ToList();

        var undocumentedMethods = publicMethods
            .Count(m =>
                !m.GetLeadingTrivia()
                    .ToString()
                    .Contains("///"));

        if (undocumentedMethods > 0)
        {
            found = true;

            sb.AppendLine(
                $" ⚠ {undocumentedMethods} public methods missing XML comments");
        }

        if (!found)
            sb.AppendLine(" None");
    }
}