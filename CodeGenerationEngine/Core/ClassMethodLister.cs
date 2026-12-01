using System.Text.RegularExpressions;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;

namespace CodeGenerationEngine.Core;

/// <summary>
/// Utility class to list public methods of a specified class within a given workspace.
/// </summary>
public static class ClassMethodLister
{
    /// <summary>
    /// The public methods declared in a class file, as data.
    /// </summary>
    /// <remarks>
    /// Nothing is printed. <see cref="ListMethods"/> prints from this, and the chat page's project
    /// tree draws from it, so the tree and the command cannot disagree about what a class declares.
    /// <para>
    /// Regex, not Roslyn, because that is what this class has always used and changing it would
    /// change what <c>show methods</c> prints. It sees <c>public T Name(</c> and nothing else: no
    /// private members, no expression-bodied members, and a constructor reads as a method whose
    /// type is the class name.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<MethodSignature> MethodsIn(string classFile)
    {
        if (!File.Exists(classFile))
            return [];

        var code = File.ReadAllText(classFile);

        return
        [
            .. Regex.Matches(code, @"public\s+([\w<>]+)\s+(\w+)\s*\(([^)]*)")
                .Select(m => new MethodSignature(m.Groups[2].Value, m.Groups[1].Value, Collapse(m.Groups[3].Value))),
            .. InterfaceMethodsWithoutModifier(code)
        ];
    }

    // An interface member is public without saying so, and add method writes it that way
    // (double Area();), which the regex above cannot see. Only those: one written public is
    // already matched.
    private static IEnumerable<MethodSignature> InterfaceMethodsWithoutModifier(string code)
    {
        if (!code.Contains("interface", StringComparison.Ordinal))
            return [];

        return Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InterfaceDeclarationSyntax>()
            .SelectMany(i => i.Members.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>())
            .Where(m => m.Modifiers.Count == 0)
            .Select(m => new MethodSignature(
                m.Identifier.Text, m.ReturnType.ToString(), Collapse(m.ParameterList.Parameters.ToString())));
    }

    // A parameter list written over several lines, shown on one.
    private static string Collapse(string parameters) =>
        Regex.Replace(parameters.Trim(), @"\s+", " ");

    /// <summary>
    /// The file a class lives in, or null.
    /// </summary>
    /// <remarks>
    /// First match by filename, which is the convention the whole tool works on: a class is a
    /// <c>.cs</c> file with its name. Build output is skipped, or a stale copy under <c>obj</c>
    /// wins the race against the source and the reader is shown yesterday's members.
    /// <para>
    /// <c>DeletedClasses</c> is skipped for the same reason and one more: it is skipped by
    /// <c>ProjectManager.ClassNamesIn</c> as well, so a name that lives only in there is never
    /// asked about — while a live class with a backup of an older namesake beside it was resolving
    /// to the backup, that folder sorting before nearly every folder a project has.
    /// </para>
    /// <para>
    /// The rule for which files count now lives in <see cref="ClassFiles"/>; this delegates to it
    /// so the two cannot drift apart again.
    /// </para>
    /// </remarks>
    public static string? FileOf(string searchRoot, string className) =>
        ClassFiles.FileOf(searchRoot, className);

    public static CommandOutcome ListMethods(string workspaceRoot, string className)
    {
        // Through the lookup the edit commands use: the selected project's class, and a name two
        // files share refused. The tree draws one project folder at a time through FileOf.
        if (!ClassFiles.TryFindToRead(workspaceRoot, className, out var file, out var ambiguous))
        {
            Output.Error(ambiguous);
            return CommandOutcome.Failed;
        }

        if (file == null)
        {
            Output.Warning($"Class '{className}' not found.");
            return CommandOutcome.Failed;
        }

        var methods = MethodsIn(file);

        if (methods.Count == 0)
        {
            Output.Line("No methods found.");
            return CommandOutcome.NothingFound;
        }

        Output.Line();
        Output.Line($"Methods in {className}:");
        Output.Line();

        foreach (var method in methods)
        {
            Output.Line(method.Display);
        }
        return CommandOutcome.Succeeded;
    }
}
