using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace CodeGenerationEngine.Core;

/// <summary>One project of the workspace, compiled with the projects it references.</summary>
internal sealed record ProjectCompilation(string Folder, CSharpCompilation Compilation, IReadOnlyList<SyntaxTree> Trees)
{
    /// <summary>The project's .csproj (full path), or null when the workspace has none.</summary>
    public string? Csproj { get; init; }

    /// <summary>The .csproj of every project this one references, directly or through another.</summary>
    public IReadOnlySet<string> References { get; init; } = new HashSet<string>();
}

/// <summary>Every project compiled, referenced projects first, and the files those compilations read.</summary>
internal sealed record WorkspaceCompilations(IReadOnlyList<ProjectCompilation> Projects, IReadOnlySet<string> CoveredFiles);

/// <summary>
/// The new text of each file a rename changes, the uses that could not be bound (so cannot be
/// told from a use of the renamed symbol) as "relative path:line", and the files holding the old
/// name in a string.
/// </summary>
internal sealed record CollectedEdits(List<(string Path, string Text)> Edits, List<string> Unbound, List<string> StringUses);

/// <summary>
/// The engine shared by every rename that finds its references by binding: it compiles the whole
/// workspace as its project graph, renames each identifier that binds to a symbol in a given set,
/// and writes the result so that a failure leaves every file as it was.
/// </summary>
/// <remarks>
/// A project is compiled with metadata references to the projects it references, so a type that
/// lives in another project (an interface in a core library) binds in the project that uses it.
/// Without that, a use of a member through such a type has no symbol and would be left behind
/// silently. The references are followed transitively, as MSBuild does: a test project that
/// references only App still sees App's own references.
/// </remarks>
internal static class SymbolRename
{
    public static WorkspaceCompilations CompileWorkspace(string workspaceRoot)
    {
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projects = new List<ProjectCompilation>();

        var csprojs = Directory.EnumerateFiles(workspaceRoot, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !InBuildFolder(p))
            .Select(Path.GetFullPath)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (csprojs.Count == 0)
        {
            var compilation = ClassRenameService.Compile("RenameProbe", workspaceRoot, null, [], out var trees);
            AddCovered(covered, trees);
            projects.Add(new ProjectCompilation(workspaceRoot, compilation, trees));
            return new WorkspaceCompilations(projects, covered);
        }

        var references = csprojs.ToDictionary(p => p, ReferencedProjects, StringComparer.OrdinalIgnoreCase);
        var compiled = new Dictionary<string, CSharpCompilation>(StringComparer.OrdinalIgnoreCase);
        var closures = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Depth first, so a project is compiled after the projects it references. A reference back
        // to a project still being visited is a cycle; it is left out, so the rest still binds.
        void Visit(string csproj)
        {
            if (compiled.ContainsKey(csproj) || !visiting.Add(csproj))
                return;

            foreach (var dependency in references[csproj].Where(references.ContainsKey))
                Visit(dependency);

            // Each compiled reference and, transitively, the projects it references.
            var closure = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in references[csproj].Where(compiled.ContainsKey))
            {
                closure.Add(d);
                closure.UnionWith(closures[d]);
            }

            closure.Remove(csproj);
            var extra = closure
                .Where(compiled.ContainsKey)
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => (MetadataReference)compiled[d].ToMetadataReference())
                .ToList();
            var folder = Path.GetDirectoryName(csproj)!;
            var compilation = ClassRenameService.Compile("RenameProbe" + compiled.Count, folder, folder, extra, out var trees);
            compiled[csproj] = compilation;
            closures[csproj] = closure;
            AddCovered(covered, trees);
            projects.Add(new ProjectCompilation(folder, compilation, trees) { Csproj = csproj, References = closure });
        }

        foreach (var csproj in csprojs)
            Visit(csproj);

        return new WorkspaceCompilations(projects, covered);
    }

    public static CollectedEdits Collect(
        WorkspaceCompilations ws, IReadOnlySet<string> symbolIds, string oldName, string newName, string workspaceRoot)
    {
        var result = new CollectedEdits([], [], []);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var project in ws.Projects)
        {
            foreach (var tree in project.Trees)
            {
                if (string.IsNullOrEmpty(tree.FilePath))
                    continue;

                var path = Path.GetFullPath(tree.FilePath);

                // Nested project folders are read by both; one edit per file.
                if (!done.Add(path))
                    continue;

                var text = tree.GetText();
                if (!text.ToString().Contains(oldName, StringComparison.Ordinal))
                    continue;

                var model = project.Compilation.GetSemanticModel(tree);
                var spans = new List<TextSpan>();

                foreach (var n in tree.GetRoot().DescendantNodes(descendIntoTrivia: true))
                {
                    switch (n)
                    {
                        case PropertyDeclarationSyntax p when p.Identifier.Text == oldName
                            && Declared(model, p, symbolIds):
                            spans.Add(p.Identifier.Span);
                            break;

                        case MethodDeclarationSyntax m when m.Identifier.Text == oldName
                            && Declared(model, m, symbolIds):
                            spans.Add(m.Identifier.Span);
                            break;

                        case SimpleNameSyntax s when s.Identifier.Text == oldName:
                            switch (Classify(model, s, symbolIds))
                            {
                                case Use.Renamed:
                                    spans.Add(s.Identifier.Span);
                                    break;
                                case Use.Unbound:
                                    var line = tree.GetLineSpan(s.Span).StartLinePosition.Line + 1;
                                    var where = $"{Path.GetRelativePath(workspaceRoot, path)}:{line}";
                                    if (!result.Unbound.Contains(where))
                                        result.Unbound.Add(where);
                                    break;
                            }

                            break;

                        case LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression)
                            && l.Token.ValueText == oldName:
                            var file = Path.GetFileName(path);
                            if (!result.StringUses.Contains(file))
                                result.StringUses.Add(file);
                            break;
                    }
                }

                if (spans.Count > 0)
                    result.Edits.Add((path, text.WithChanges(spans.Distinct().Select(s => new TextChange(s, newName))).ToString()));
            }
        }

        return result;
    }

    // Writes the edits and moves the files; on any failure puts every file back as it was, so the
    // refusal that says nothing was changed is true.
    public static bool Apply(
        List<(string Path, string Text)> edits, List<(string From, string To)> moves, string oldName, out string message)
    {
        message = string.Empty;
        var originals = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, _) in edits)
            originals[path] = File.ReadAllBytes(path);

        var moved = new List<(string From, string To)>();
        try
        {
            foreach (var (path, text) in edits)
                Validation.SourceFileText.Rewrite(path, text);

            foreach (var (from, to) in moves)
            {
                File.Move(from, to);
                moved.Add((from, to));
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var notPutBack = new List<string>();

            for (var i = moved.Count - 1; i >= 0; i--)
            {
                try
                {
                    File.Move(moved[i].To, moved[i].From);
                }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    notPutBack.Add(moved[i].To);
                }
            }

            foreach (var (path, bytes) in originals)
            {
                try
                {
                    if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                        File.WriteAllBytes(path, bytes);
                }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    notPutBack.Add(path);
                }
            }

            message = notPutBack.Count == 0
                ? $"{ex.Message} '{oldName}' was not renamed; nothing was changed."
                : $"{ex.Message} '{oldName}' was not renamed, and these files could not be put back: "
                    + $"{string.Join(", ", notPutBack.Distinct(StringComparer.OrdinalIgnoreCase))}. 'undo' puts them back.";
            return false;
        }
    }

    private enum Use { Other, Renamed, Unbound }

    private static bool Declared(SemanticModel model, SyntaxNode declaration, IReadOnlySet<string> ids) =>
        model.GetDeclaredSymbol(declaration)?.OriginalDefinition.GetDocumentationCommentId() is { } id && ids.Contains(id);

    private static Use Classify(SemanticModel model, SimpleNameSyntax name, IReadOnlySet<string> ids)
    {
        var info = model.GetSymbolInfo(name);
        var symbols = info.Symbol != null ? [info.Symbol] : info.CandidateSymbols;

        foreach (var symbol in symbols)
        {
            // An extension method called as `x.Name()` is reduced; its id is the static method's.
            var definition = (symbol is IMethodSymbol { ReducedFrom: { } from } ? from : symbol).OriginalDefinition;
            if (definition.GetDocumentationCommentId() is { } id && ids.Contains(id))
                return Use.Renamed;
        }

        // A name that binds to something else is not ours to report; one that binds to nothing
        // might be a use of the symbol hidden by a type that did not compile.
        if (symbols.Length > 0)
            return Use.Other;

        ExpressionSyntax? receiver = null;
        switch (name.Parent)
        {
            case MemberAccessExpressionSyntax access when access.Name == name:
                receiver = access.Expression;
                break;
            case MemberBindingExpressionSyntax binding when binding.Name == name:
                receiver = binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault()?.Expression;
                break;
            case QualifiedNameSyntax or AliasQualifiedNameSyntax or NameMemberCrefSyntax:
                return Use.Other;
        }

        if (receiver == null)
            return Use.Unbound;

        var type = model.GetTypeInfo(receiver).Type;
        return type == null || type.TypeKind == TypeKind.Error ? Use.Unbound : Use.Other;
    }

    private static bool InBuildFolder(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}");

    private static void AddCovered(HashSet<string> covered, IEnumerable<SyntaxTree> trees)
    {
        foreach (var tree in trees.Where(t => !string.IsNullOrEmpty(t.FilePath)))
            covered.Add(Path.GetFullPath(tree.FilePath));
    }

    // The full paths of the .csproj files this project has a ProjectReference to.
    private static List<string> ReferencedProjects(string csproj)
    {
        var dir = Path.GetDirectoryName(csproj)!;
        try
        {
            return XDocument.Load(csproj).Descendants()
                .Where(e => e.Name.LocalName == "ProjectReference")
                .Select(e => e.Attribute("Include")?.Value)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => Path.GetFullPath(Path.Combine(dir, v!.Replace('\\', Path.DirectorySeparatorChar))))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return [];
        }
    }
}
