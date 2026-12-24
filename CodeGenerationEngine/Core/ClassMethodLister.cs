using System.Text.RegularExpressions;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
    /// Parsed, not matched by a pattern: the pattern knew only <c>public T Name(</c>, so it left out
    /// every static, async and override method and every nullable, array or two-argument generic
    /// return type, and listed a method that was only in a comment.
    /// </para>
    /// </remarks>
    /// <param name="classFile">The file to read.</param>
    /// <param name="typeName">The type whose own methods are wanted; null for every type in the file.</param>
    public static IReadOnlyList<MethodSignature> MethodsIn(string classFile, string? typeName = null)
    {
        if (!File.Exists(classFile))
            return [];

        return
        [
            .. CSharpSyntaxTree.ParseText(File.ReadAllText(classFile)).GetRoot().DescendantNodes()
                .OfType<TypeDeclarationSyntax>()
                .Where(t => typeName == null || t.Identifier.Text.Equals(typeName, StringComparison.OrdinalIgnoreCase))
                .SelectMany(t => t.Members.OfType<MethodDeclarationSyntax>().Where(m => IsPublic(t, m)))
                .Select(m => new MethodSignature(
                    m.Identifier.Text, Collapse(m.ReturnType.ToString()), Collapse(m.ParameterList.Parameters.ToString())))
        ];
    }

    // An interface member is public without saying so, and add method writes it that way.
    private static bool IsPublic(TypeDeclarationSyntax type, MethodDeclarationSyntax method) =>
        method.Modifiers.Any(SyntaxKind.PublicKeyword)
        || (type is InterfaceDeclarationSyntax
            && method.ExplicitInterfaceSpecifier == null
            && !method.Modifiers.Any(m => m.Kind() is SyntaxKind.PrivateKeyword
                or SyntaxKind.ProtectedKeyword or SyntaxKind.InternalKeyword));

    // A parameter list written over several lines, shown on one.
    private static string Collapse(string parameters) =>
        Regex.Replace(parameters.Trim(), @"\s+", " ");

    /// <summary>
    /// The file a class lives in, or null.
    /// </summary>
    /// <remarks>
    /// Build output is skipped, or a stale copy under <c>obj</c> wins the race against the source and
    /// the reader is shown yesterday's members.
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

        var methods = MethodsIn(file, className);

        if (methods.Count == 0)
        {
            Output.Line("No methods found.");
            return CommandOutcome.NothingFound;
        }

        Output.List($"Methods in {className}", [.. methods.Select(m => m.Display)], ListLayout.Methods);
        return CommandOutcome.Succeeded;
    }
}
