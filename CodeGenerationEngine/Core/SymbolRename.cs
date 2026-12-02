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
internal sealed record CollectedEdits(List<(string Path, string Text)> Edits, List<string> Unbound, List<string> StringUses)
{
    /// <summary>
    /// The renamed uses where the new name already means something else (a parameter, a local,
    /// an inherited member), as "relative path:line (what it means)": renamed, each would bind to
    /// that instead.
    /// </summary>
    public List<string> Captured { get; } = [];

    /// <summary>The spans renamed in each edited file (full path), in order, in the text as it was.</summary>
    public Dictionary<string, List<TextSpan>> Spans { get; } = new(StringComparer.OrdinalIgnoreCase);
}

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

    /// <param name="keys">When given, a symbol is in the set by its <see cref="MemberFamily.Key"/>
    /// (id and declaring file), so a same-id member of an unlinked project is not renamed; else by
    /// its documentation id.</param>
    public static CollectedEdits Collect(
        WorkspaceCompilations ws, IReadOnlySet<string> symbolIds, string oldName, string newName, string workspaceRoot,
        IReadOnlySet<string>? keys = null)
    {
        var result = new CollectedEdits([], [], []);
        Func<ISymbol, bool> inSet = keys is null
            ? s => symbolIds.Contains(MemberFamily.Id(Definition(s)))
            : s => keys.Contains(MemberFamily.Key(Definition(s)));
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
                            && Declared(model, p, inSet):
                            spans.Add(p.Identifier.Span);
                            break;

                        case MethodDeclarationSyntax m when m.Identifier.Text == oldName
                            && Declared(model, m, inSet):
                            spans.Add(m.Identifier.Span);
                            break;

                        case SimpleNameSyntax s when s.Identifier.Text == oldName:
                            switch (Classify(model, s, inSet, out var bound))
                            {
                                case Use.Renamed:
                                    spans.Add(s.Identifier.Span);
                                    if (Capture(model, s, bound!, inSet, newName) is { } what)
                                    {
                                        var at = tree.GetLineSpan(s.Span).StartLinePosition.Line + 1;
                                        var captured = $"{Path.GetRelativePath(workspaceRoot, path)}:{at} ({what})";
                                        if (!result.Captured.Contains(captured))
                                            result.Captured.Add(captured);
                                    }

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
                {
                    var distinct = spans.Distinct().OrderBy(s => s.Start).ToList();
                    result.Spans[path] = distinct;
                    result.Edits.Add((path, text.WithChanges(distinct.Select(s => new TextChange(s, newName))).ToString()));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// The safety net after every other check: the workspace is compiled again in memory with the
    /// edits, and each place whose meaning would change is returned as "relative path:line" (in
    /// the text as it was). A renamed span must still bind to a member of the renamed family, and
    /// every identifier already called <paramref name="newName"/> in the projects the rename
    /// reaches must bind to what it bound to before (an extension method an instance method
    /// would now take over, for example). An identifier that had no symbol before is not compared.
    /// Last, an edited compilation may not have an error it did not have before ("path:line (CSxxxx)").
    /// </summary>
    public static List<string> Rebind(
        WorkspaceCompilations ws, IReadOnlyList<ProjectCompilation> scope, CollectedEdits collected,
        IReadOnlySet<string> keys, string oldName, string newName, string workspaceRoot)
    {
        var problems = new List<string>();
        if (collected.Edits.Count == 0)
            return problems;

        var texts = collected.Edits.ToDictionary(e => e.Path, e => e.Text, StringComparer.OrdinalIgnoreCase);
        var delta = newName.Length - oldName.Length;
        var renamed = keys.Select(k => RenamedKey(k, oldName, newName)).ToHashSet(StringComparer.Ordinal);

        // Each project with its edited files, against the edited compilations of the projects it
        // references, as CompileWorkspace built it (Projects are in dependency order).
        var edited = new Dictionary<Compilation, CSharpCompilation>(ReferenceEqualityComparer.Instance);
        var changedTrees = new Dictionary<SyntaxTree, SyntaxTree>();
        foreach (var project in ws.Projects)
        {
            var compilation = project.Compilation;
            foreach (var tree in project.Trees)
            {
                if (!string.IsNullOrEmpty(tree.FilePath) && texts.TryGetValue(Path.GetFullPath(tree.FilePath), out var text))
                {
                    var changed = tree.WithChangedText(SourceText.From(text));
                    compilation = compilation.ReplaceSyntaxTree(tree, changed);
                    changedTrees[tree] = changed;
                }
            }

            foreach (var reference in compilation.References.OfType<CompilationReference>().ToList())
            {
                if (edited.TryGetValue(reference.Compilation, out var now))
                    compilation = compilation.ReplaceReference(reference, now.ToMetadataReference());
            }

            if (!ReferenceEquals(compilation, project.Compilation))
                edited[project.Compilation] = compilation;
        }

        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in scope)
        {
            // Neither its files nor anything it references changed: nothing in it can bind anew.
            if (!edited.TryGetValue(project.Compilation, out var after))
                continue;

            foreach (var tree in project.Trees)
            {
                if (string.IsNullOrEmpty(tree.FilePath))
                    continue;

                var path = Path.GetFullPath(tree.FilePath);
                if (!done.Add(path))
                    continue;

                var spans = collected.Spans.TryGetValue(path, out var s) ? s : [];
                if (spans.Count == 0 && !tree.GetText().ToString().Contains(newName, StringComparison.Ordinal))
                    continue;

                var changedTree = changedTrees.TryGetValue(tree, out var c) ? c : tree;
                var before = project.Compilation.GetSemanticModel(tree);
                var model = after.GetSemanticModel(changedTree);
                var root = changedTree.GetRoot();

                void Problem(int oldPosition)
                {
                    var line = tree.GetLineSpan(new TextSpan(oldPosition, 0)).StartLinePosition.Line + 1;
                    var where = $"{Path.GetRelativePath(workspaceRoot, path)}:{line}";
                    if (!problems.Contains(where))
                        problems.Add(where);
                }

                // Every renamed span still names a member of the family, under its new name.
                for (var i = 0; i < spans.Count; i++)
                {
                    var token = root.FindToken(spans[i].Start + i * delta, findInsideTrivia: true);
                    IEnumerable<ISymbol?> symbols = token.Parent switch
                    {
                        PropertyDeclarationSyntax p when p.Identifier == token => [model.GetDeclaredSymbol(p)],
                        MethodDeclarationSyntax m when m.Identifier == token => [model.GetDeclaredSymbol(m)],
                        SimpleNameSyntax n => Bound(model.GetSymbolInfo(n)),
                        _ => [],
                    };

                    if (!symbols.Any(x => x is not null && renamed.Contains(MemberFamily.Key(Definition(x)))))
                        Problem(spans[i].Start);
                }

                // Every name that already was the new name binds as it did.
                foreach (var name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>()
                    .Where(n => n.Identifier.Text == newName))
                {
                    if (before.GetSymbolInfo(name).Symbol is not { } was)
                        continue;

                    var position = name.Identifier.SpanStart + spans.Count(x => x.Start < name.Identifier.SpanStart) * delta;
                    var now = root.FindToken(position).Parent is SimpleNameSyntax moved ? model.GetSymbolInfo(moved).Symbol : null;
                    if (now is null || BindKey(now) != BindKey(was))
                        Problem(name.SpanStart);
                }
            }
        }

        // Last: any error the edited compilation has that it did not have before, so no rename
        // reports success and leaves a project that does not build. Counted per error id and
        // file, as the edits move positions and change the names in the messages.
        foreach (var project in ws.Projects)
        {
            if (!edited.TryGetValue(project.Compilation, out var after))
                continue;

            static (string Id, string File) Where(Diagnostic d) =>
                (d.Id, d.Location.SourceTree?.FilePath is { Length: > 0 } f ? Path.GetFullPath(f) : string.Empty);

            var before = Errors(project.Compilation).GroupBy(Where).ToDictionary(g => g.Key, g => g.Count());
            foreach (var group in Errors(after).GroupBy(Where))
            {
                if (group.Count() <= (before.TryGetValue(group.Key, out var was) ? was : 0))
                    continue;

                var d = group.Last();
                var file = group.Key.File.Length == 0 ? project.Folder : group.Key.File;
                var line = d.Location.GetLineSpan().StartLinePosition.Line + 1;
                var where = $"{Path.GetRelativePath(workspaceRoot, file)}:{line} ({d.Id})";
                if (!problems.Contains(where))
                    problems.Add(where);
            }
        }

        return problems;
    }

    private static IEnumerable<Diagnostic> Errors(Compilation compilation) =>
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);

    private static IEnumerable<ISymbol?> Bound(SymbolInfo info) =>
        info.Symbol is { } symbol ? [symbol] : info.CandidateSymbols;

    // A member by its key; a local, parameter or other symbol with no id by its kind and name.
    private static string BindKey(ISymbol symbol)
    {
        var definition = Definition(symbol);
        return definition.GetDocumentationCommentId() is null
            ? $"{definition.Kind}:{definition.Name}"
            : MemberFamily.Key(definition);
    }

    // The key a family member has once renamed: "M:App.D.Write(System.String)@F" becomes
    // "M:App.D.Log(System.String)@F"; an explicit implementation "P:App.Sq.Lib#IShape#Area" keeps its
    // interface part, and a generic method its arity.
    private static string RenamedKey(string key, string oldName, string newName)
    {
        var at = key.LastIndexOf('@');
        var id = at < 0 ? key : key[..at];
        var file = at < 0 ? string.Empty : key[at..];
        var paren = id.IndexOf('(');
        var head = paren < 0 ? id : id[..paren];
        var tail = paren < 0 ? string.Empty : id[paren..];
        var cut = Math.Max(head.LastIndexOf('.'), head.LastIndexOf('#')) + 1;
        var member = head[cut..];
        if (member.StartsWith(oldName, StringComparison.Ordinal)
            && (member.Length == oldName.Length || member[oldName.Length] == '`'))
            member = newName + member[oldName.Length..];
        return head[..cut] + member + tail + file;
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

    private static bool Declared(SemanticModel model, SyntaxNode declaration, Func<ISymbol, bool> inSet) =>
        model.GetDeclaredSymbol(declaration) is { } symbol && inSet(symbol);

    private static Use Classify(SemanticModel model, SimpleNameSyntax name, Func<ISymbol, bool> inSet, out ISymbol? bound)
    {
        bound = null;
        var info = model.GetSymbolInfo(name);
        var symbols = info.Symbol != null ? [info.Symbol] : info.CandidateSymbols;

        foreach (var symbol in symbols)
        {
            if (inSet(symbol))
            {
                bound = symbol;
                return Use.Renamed;
            }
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

    // An extension method called as `x.Name()` is reduced; its id is the static method's.
    private static ISymbol Definition(ISymbol symbol) =>
        (symbol is IMethodSymbol { ReducedFrom: { } from } ? from : symbol).OriginalDefinition;

    /// <summary>
    /// What <paramref name="newName"/> already means where <paramref name="name"/> is used, when
    /// that is not in the renamed set, or null. Looked up in the receiver's type for <c>x.Name</c>,
    /// in the member's type for an initialiser or pattern name, and in the scope for a bare name,
    /// where a parameter, a local or an inherited member would win.
    /// </summary>
    private static string? Capture(SemanticModel model, SimpleNameSyntax name, ISymbol bound, Func<ISymbol, bool> inSet, string newName)
    {
        // A doc comment's cref is not code; nothing runs differently if it binds elsewhere.
        if (name.IsPartOfStructuredTrivia())
            return null;

        INamespaceOrTypeSymbol? container;
        var bare = false;
        switch (name.Parent)
        {
            case MemberAccessExpressionSyntax access when access.Name == name:
                container = model.GetTypeInfo(access.Expression).Type
                    ?? model.GetSymbolInfo(access.Expression).Symbol as INamespaceOrTypeSymbol;
                break;
            case MemberBindingExpressionSyntax binding when binding.Name == name:
                var receiver = binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault()?.Expression;
                var type = receiver is null ? null : model.GetTypeInfo(receiver).Type;
                container = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
                    ? nullable.TypeArguments[0]
                    : type;
                break;
            case QualifiedNameSyntax qualified when qualified.Right == name:
                container = model.GetSymbolInfo(qualified.Left).Symbol as INamespaceOrTypeSymbol;
                break;
            case AssignmentExpressionSyntax assignment when assignment.Left == name && assignment.Parent is InitializerExpressionSyntax:
            case NameColonSyntax or ExpressionColonSyntax or NameEqualsSyntax:
                container = bound.ContainingType;
                break;
            default:
                container = null;
                bare = true;
                break;
        }

        if (!bare && container is null)
            container = bound.ContainingType;

        foreach (var other in model.LookupSymbols(name.SpanStart, container, newName, includeReducedExtensionMethods: true))
        {
            if (inSet(other))
                continue;

            // A bare name finds the members of the enclosing types before anything declared in a
            // namespace, so a type or namespace of the new name cannot take the use.
            if (bare && (other is INamespaceSymbol || other.ContainingSymbol is INamespaceSymbol))
                continue;

            return other switch
            {
                IParameterSymbol => $"the parameter {newName}",
                ILocalSymbol => $"the local {newName}",
                IRangeVariableSymbol => $"the query variable {newName}",
                ITypeParameterSymbol => $"the type parameter {newName}",
                IMethodSymbol { MethodKind: MethodKind.LocalFunction } => $"the local function {newName}",
                _ when other.ContainingType is { } owner => $"{owner.Name}.{newName}",
                _ => newName,
            };
        }

        return null;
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
