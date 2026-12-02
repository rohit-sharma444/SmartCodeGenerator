using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace CodeGenerationEngine.Core;

internal enum MemberKind { Property, Method }

/// <summary>
/// One member of a family: the class that declares it, its file, a signature for messages, and
/// why it belongs ("implements ITotal.Total"; empty for the named class's own member).
/// </summary>
internal sealed record FamilyMember(string ClassName, string File, string Signature)
{
    public string Reason { get; init; } = string.Empty;

    /// <summary>The type that declares the member, from the compilation it is source in.</summary>
    internal INamedTypeSymbol? Type { get; init; }
}

/// <summary>
/// The documentation-comment ids of every member that must be renamed together, the members for
/// messages, same-named overloads that are not linked, and why the family cannot be renamed.
/// </summary>
internal sealed record MemberFamilyResult(
    IReadOnlySet<string> SymbolIds,
    IReadOnlyList<FamilyMember> Members,
    IReadOnlyList<FamilyMember> UnlinkedOverloads,
    string? Refusal)
{
    /// <summary>
    /// The projects whose code can use a member of the family: each project that declares one and
    /// every project that references it, transitively. Only these are searched for uses.
    /// </summary>
    public IReadOnlyList<ProjectCompilation> Scope { get; init; } = [];

    /// <summary>
    /// The family as <see cref="MemberFamily.Key"/>s: a documentation id with the file that
    /// declares it, so a member of the same full name in another project is not taken for it.
    /// </summary>
    public IReadOnlySet<string> SymbolKeys { get; init; } = new HashSet<string>();

    /// <summary>The full path and span of every declaration of a family member.</summary>
    public IReadOnlySet<(string File, TextSpan Span)> Declarations { get; init; } = new HashSet<(string, TextSpan)>();

    /// <summary>The id of the named type, so its own clash check is not run twice.</summary>
    internal string NamedTypeId { get; init; } = string.Empty;

    /// <summary>Every type the search looked at: those of the projects that can see the family.</summary>
    internal IReadOnlyList<INamedTypeSymbol> ScopeTypes { get; init; } = [];
}

/// <summary>
/// Finds "member X of class C" as a set of symbols: the member, the interface members it
/// implements, the other implementations of those, and the overrides up and down the chain.
/// </summary>
/// <remarks>
/// A project that references another sees its types through a metadata reference, so one member is
/// a different ISymbol object in each compilation. Every comparison here is by documentation
/// comment id. The named class is the declaration the edit commands found (its file and span),
/// not the first type of that name: two projects can each have an Order, and a nested Aaa.Order is
/// not the top-level one. Two unrelated projects can even declare the same full name, so the ids
/// of their members collide; the search is therefore kept to the projects that can see the
/// family.
/// </remarks>
internal static class MemberFamily
{
    private static readonly SymbolDisplayFormat SignatureFormat = SymbolDisplayFormat.MinimallyQualifiedFormat;

    /// <summary>
    /// The family of the member called <paramref name="memberName"/> in the type declared by
    /// <paramref name="named"/> (a declaration parsed from the type's file).
    /// </summary>
    public static MemberFamilyResult Find(WorkspaceCompilations ws, ClassPart named, string memberName, MemberKind kind)
    {
        var className = named.Node.Identifier.Text;
        var file = Path.GetFullPath(named.File);

        var owner = OwnerOf(ws, file);
        var tree = owner?.Trees.FirstOrDefault(t => SamePath(t.FilePath, file));
        if (owner is null || tree is null)
            return Refused($"Class '{className}' was not found.");

        var node = tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(t => t.Identifier.Text == className)
            .OrderBy(t => t.Span == named.Node.Span ? 0 : 1)
            .ThenBy(t => t.Parent is TypeDeclarationSyntax ? 1 : 0)
            .FirstOrDefault();
        if (node is null || owner.Compilation.GetSemanticModel(tree).GetDeclaredSymbol(node) is not INamedTypeSymbol type)
            return Refused($"Class '{className}' was not found.");

        return Find(ws, owner, type, memberName, kind);
    }

    /// <summary>
    /// As above, for the one source type called <paramref name="className"/> in the workspace;
    /// refused when no type or more than one has the name. For tests and probes.
    /// </summary>
    public static MemberFamilyResult Find(WorkspaceCompilations ws, string className, string memberName, MemberKind kind)
    {
        var found = ws.Projects
            .SelectMany(p => SourceTypes(p).Where(t => t.Name == className).Select(t => (Project: p, Type: t)))
            .GroupBy(x => Id(x.Type))
            .ToList();
        if (found.Count != 1)
            return Refused($"Class '{className}' was not found.");

        var (owner, type) = found[0].OrderByDescending(x => x.Project.Folder.Length).First();
        return Find(ws, owner, type, memberName, kind);
    }

    private static MemberFamilyResult Find(
        WorkspaceCompilations ws, ProjectCompilation owner, INamedTypeSymbol type, string memberName, MemberKind kind)
    {
        var named = Members(type, kind).ToList();
        var first = Pick(named, SimpleName, memberName);
        if (first is null)
            return Refused($"{type.Name} has no {(kind == MemberKind.Property ? "property" : "method")} '{memberName}'.");

        var name = SimpleName(first);

        // By key, not by id: Alpha and Beta can both declare Shop.Order, and only the named
        // project's member starts the family; another joins only through a real link.
        var namedKeys = named.Where(m => SimpleName(m) == name).Select(Key).ToList();

        // The projects that can hold a family member: those the declaring projects reference (a
        // base type, an interface) and those that reference them (an implementer, an override, a
        // use). A member found in a further project widens the search, until nothing is added.
        var declaring = new HashSet<ProjectCompilation> { owner };
        List<(ProjectCompilation Project, INamedTypeSymbol Type)> types;
        List<Candidate> candidates;
        HashSet<string> keys;
        while (true)
        {
            var scope = declaring.SelectMany(d => Up(ws, d).Concat(Down(ws, d))).ToHashSet();
            types = [.. ws.Projects.Where(scope.Contains).SelectMany(p => SourceTypes(p).Select(t => (p, t)))];
            (candidates, keys) = Close(types, name, kind, namedKeys);

            var more = candidates.Where(c => keys.Contains(c.Key)).Select(c => c.Project).Where(declaring.Add).ToList();
            if (more.Count == 0)
                break;
        }

        var family = candidates.Where(c => keys.Contains(c.Key)).ToList();
        var namedTypeId = Id(type);
        var namedTypeKey = Key(type);

        string? refusal = null;
        foreach (var (_, symbol, _, _, links) in family)
        {
            foreach (var l in links.Where(l => !l.Locations.Any(x => x.IsInSource)))
            {
                var verb = l.ContainingType.TypeKind == TypeKind.Interface ? "implements" : "overrides";
                refusal ??= $"'{name}' {verb} {l.ContainingType.Name}.{name} from the framework, so it cannot be renamed.";
            }

            // Only a member the user declared as a property or method can be renamed: a positional
            // record's property is declared by its parameter, and renaming its uses alone leaves
            // the record without the new name.
            var declared = symbol.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).ToList();
            if (declared.Any(d => d is ParameterSyntax))
                refusal ??= $"'{name}' in {symbol.ContainingType.Name} is a positional record parameter, so it cannot be renamed.";
            else if (symbol.IsImplicitlyDeclared || declared.Count == 0
                || declared.Any(d => d is not (PropertyDeclarationSyntax or MethodDeclarationSyntax)))
                refusal ??= $"'{name}' in {symbol.ContainingType.Name} is declared by the compiler, so it cannot be renamed.";
        }

        var members = new List<FamilyMember>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in family.OrderBy(c => Key(c.Symbol.ContainingType) == namedTypeKey ? 0 : 1))
        {
            if (seen.Add(c.Key))
                members.Add(Describe(c.Symbol) with { Reason = ReasonFor(c, family, keys, namedTypeKey) });
        }

        // Overloads that a reached class declares but no link ties to the family.
        var unlinked = new List<FamilyMember>();
        if (kind == MemberKind.Method)
        {
            var reached = family.Select(c => Key(c.Symbol.ContainingType)).ToHashSet(StringComparer.Ordinal);
            foreach (var c in candidates.Where(c => !keys.Contains(c.Key)))
                if (reached.Contains(Key(c.Symbol.ContainingType)) && seen.Add(c.Key))
                    unlinked.Add(Describe(c.Symbol));
        }

        var declarations = new HashSet<(string, TextSpan)>();
        foreach (var r in family.SelectMany(c => DeclarationsOf(c.Symbol)))
            if (!string.IsNullOrEmpty(r.SyntaxTree.FilePath))
                declarations.Add((Path.GetFullPath(r.SyntaxTree.FilePath), r.Span));

        // Uses of a member can only be in the project that declares it or one that references it.
        var collect = declaring.SelectMany(d => Down(ws, d)).ToHashSet();

        var ids = keys.Select(IdOfKey).ToHashSet(StringComparer.Ordinal);
        return new MemberFamilyResult(ids, members, unlinked, refusal)
        {
            SymbolKeys = keys,
            Scope = [.. ws.Projects.Where(collect.Contains)],
            Declarations = declarations,
            NamedTypeId = namedTypeId,
            ScopeTypes = [.. types.Select(t => t.Type)],
        };
    }

    /// <summary>
    /// Why <paramref name="newName"/> would change what existing code means, or null: a base type
    /// or an interface of a family class already has a member of that name (the renamed member
    /// would hide it, or be hidden), or a class that derives from or implements one has.
    /// </summary>
    public static string? Rebinding(MemberFamilyResult family, string oldName, string newName)
    {
        var familyTypes = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        foreach (var t in family.Members.Select(m => m.Type).OfType<INamedTypeSymbol>())
            familyTypes.TryAdd(Key(t), t);

        string Refusal(string where) =>
            $"'{newName}' already exists in {where}, so '{oldName}' cannot be renamed to it: "
            + "existing code would then use a different member.";

        foreach (var t in familyTypes.Values)
        {
            foreach (var b in BasesOf(t).Where(b => !familyTypes.ContainsKey(Key(b))))
            {
                // A base's private member is not inherited, so nothing can bind to it by mistake.
                if (b.GetMembers(newName).Any(m => m.DeclaredAccessibility != Accessibility.Private))
                    return Refusal($"{b.Name}, a base type of {t.Name}");
            }
        }

        foreach (var t in family.ScopeTypes.Where(t => !familyTypes.ContainsKey(Key(t))))
        {
            var from = BasesOf(t).FirstOrDefault(b => familyTypes.ContainsKey(Key(b)));
            if (from is not null && t.GetMembers(newName).Any())
                return Refusal($"{t.Name}, which {(from.TypeKind == TypeKind.Interface ? "implements" : "derives from")} {from.Name}");
        }

        return null;
    }

    private sealed record Candidate(ProjectCompilation Project, ISymbol Symbol, string Id, string Key, List<ISymbol> Links);

    // Every candidate in the given types, and the keys of the family closed over their links.
    private static (List<Candidate>, HashSet<string>) Close(
        List<(ProjectCompilation Project, INamedTypeSymbol Type)> types, string name, MemberKind kind, List<string> namedKeys)
    {
        var candidates = new List<Candidate>();
        foreach (var (project, t) in types)
        {
            foreach (var m in Members(t, kind).Where(m => SimpleName(m) == name))
            {
                var links = new List<ISymbol>();
                switch (m)
                {
                    case IPropertySymbol p:
                        links.AddRange(p.ExplicitInterfaceImplementations);
                        if (p.OverriddenProperty is { } op)
                            links.Add(op);
                        break;
                    case IMethodSymbol ms:
                        links.AddRange(ms.ExplicitInterfaceImplementations);
                        if (ms.OverriddenMethod is { } om)
                            links.Add(om);
                        break;
                }

                candidates.Add(new Candidate(project, m, Id(m), Key(m), links));
            }
        }

        // Interface members and their implementations, found from the implementing type so that a
        // member inherited from a base class (class D : Base, I) is tied to the interface too.
        var byKey = candidates.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Links);
        foreach (var (_, t) in types)
        {
            foreach (var iface in t.AllInterfaces)
            {
                foreach (var im in iface.GetMembers(name).Where(x => IsKind(x, kind)))
                {
                    var impl = t.FindImplementationForInterfaceMember(im);
                    if (impl is not null && IsKind(impl, kind) && SimpleName(impl) == name
                        && byKey.TryGetValue(Key(impl), out var links) && links.All(l => Key(l) != Key(im)))
                        links.Add(im);
                }
            }
        }

        var keys = new HashSet<string>(namedKeys, StringComparer.Ordinal);

        // Close over the links in both directions until nothing is added.
        bool grew;
        do
        {
            grew = false;
            foreach (var c in candidates)
            {
                if (keys.Contains(c.Key) || c.Links.Any(l => keys.Contains(Key(l))))
                {
                    grew |= keys.Add(c.Key);
                    foreach (var l in c.Links)
                        grew |= keys.Add(Key(l));
                }
            }
        }
        while (grew);

        return (candidates, keys);
    }

    // "implements ITotal.Total", "interface member", "overrides Shape.Size", "overridden by Box.Size".
    private static string ReasonFor(Candidate c, List<Candidate> family, HashSet<string> keys, string namedTypeKey)
    {
        if (Key(c.Symbol.ContainingType) == namedTypeKey)
            return string.Empty;

        if (c.Symbol.ContainingType.TypeKind == TypeKind.Interface)
            return "interface member";

        var overridden = c.Symbol switch
        {
            IPropertySymbol p => p.OverriddenProperty,
            IMethodSymbol m => (ISymbol?)m.OverriddenMethod,
            _ => null,
        };
        if (overridden is not null && keys.Contains(Key(overridden)))
            return $"overrides {overridden.ContainingType.Name}.{SimpleName(overridden)}";

        if (c.Links.FirstOrDefault(l => l.ContainingType.TypeKind == TypeKind.Interface && keys.Contains(Key(l))) is { } iface)
            return $"implements {iface.ContainingType.Name}.{SimpleName(iface)}";

        if (family.FirstOrDefault(o => o.Links.Any(l => Key(l) == c.Key) && o.Symbol.IsOverride) is { } over)
            return $"overridden by {over.Symbol.ContainingType.Name}.{SimpleName(over.Symbol)}";

        return string.Empty;
    }

    private static MemberFamilyResult Refused(string message) => new(new HashSet<string>(), [], [], message);

    // The project that owns a file: of the projects that read it (a nested project folder is read
    // by both), the one in the deepest folder.
    internal static ProjectCompilation? OwnerOf(WorkspaceCompilations ws, string file) =>
        ws.Projects.Where(p => p.Trees.Any(t => SamePath(t.FilePath, file)))
            .OrderByDescending(p => p.Folder.Length)
            .FirstOrDefault();

    // The project and the projects it references, transitively.
    private static IEnumerable<ProjectCompilation> Up(WorkspaceCompilations ws, ProjectCompilation p) =>
        ws.Projects.Where(q => q == p || (q.Csproj is not null && p.References.Contains(q.Csproj)));

    // The project and the projects that reference it, transitively.
    private static IEnumerable<ProjectCompilation> Down(WorkspaceCompilations ws, ProjectCompilation p) =>
        ws.Projects.Where(q => q == p || (p.Csproj is not null && q.References.Contains(p.Csproj)));

    private static bool SamePath(string? a, string b) =>
        !string.IsNullOrEmpty(a) && string.Equals(Path.GetFullPath(a), b, StringComparison.OrdinalIgnoreCase);

    // The base classes up the chain and every interface, as their definitions.
    private static IEnumerable<INamedTypeSymbol> BasesOf(INamedTypeSymbol t)
    {
        for (var b = t.BaseType; b is not null; b = b.BaseType)
            yield return b.OriginalDefinition;

        foreach (var i in t.AllInterfaces)
            yield return i.OriginalDefinition;
    }

    private static List<INamedTypeSymbol> SourceTypes(ProjectCompilation project)
    {
        var result = new List<INamedTypeSymbol>();

        void Walk(INamespaceOrTypeSymbol container)
        {
            foreach (var m in container.GetMembers())
            {
                if (m is INamespaceSymbol ns)
                    Walk(ns);
                else if (m is INamedTypeSymbol t)
                {
                    if (t.Locations.Any(l => l.IsInSource))
                        result.Add(t);
                    Walk(t);
                }
            }
        }

        Walk(project.Compilation.Assembly.GlobalNamespace);
        return result;
    }

    // Exact case first, else the one case-insensitive match; several such matches are ambiguous.
    private static T? Pick<T>(IReadOnlyCollection<T> items, Func<T, string> nameOf, string wanted) where T : class
    {
        var exact = items.FirstOrDefault(i => nameOf(i) == wanted);
        if (exact is not null)
            return exact;

        var loose = items.Where(i => string.Equals(nameOf(i), wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return loose.Count == 1 ? loose[0] : null;
    }

    private static IEnumerable<ISymbol> Members(INamedTypeSymbol type, MemberKind kind) =>
        type.GetMembers().Where(m => IsKind(m, kind));

    private static bool IsKind(ISymbol s, MemberKind kind) => kind == MemberKind.Property
        ? s is IPropertySymbol { IsIndexer: false }
        : s is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation };

    // An explicit implementation is named "Ns.IShape.Area"; the member name is the last part.
    private static string SimpleName(ISymbol s)
    {
        var dot = s.Name.LastIndexOf('.');
        return dot < 0 ? s.Name : s.Name[(dot + 1)..];
    }

    internal static string Id(ISymbol s) => s.OriginalDefinition.GetDocumentationCommentId() ?? s.OriginalDefinition.ToDisplayString();

    /// <summary>
    /// The documentation id with the file that declares the symbol ("P:Shop.Order.Total@C:\A\ORDER.CS"),
    /// or the id alone for a symbol not in source. The same declaration seen from two compilations
    /// (one through a project reference) has one key; two projects that each declare Shop.Order
    /// have two.
    /// </summary>
    internal static string Key(ISymbol s)
    {
        var definition = DefinitionPart(s.OriginalDefinition);
        var file = definition.Locations
            .Where(l => l.IsInSource && !string.IsNullOrEmpty(l.SourceTree?.FilePath))
            .Select(l => Path.GetFullPath(l.SourceTree!.FilePath).ToUpperInvariant())
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
        return file is null ? Id(definition) : $"{Id(definition)}@{file}";
    }

    /// <summary>
    /// The declaring part of a partial method or property: the implementing part is the same
    /// member, though it is declared (and located) in another file.
    /// </summary>
    internal static ISymbol DefinitionPart(ISymbol s) => s switch
    {
        IMethodSymbol { PartialDefinitionPart: { } part } => part,
        IPropertySymbol { PartialDefinitionPart: { } part } => part,
        _ => s,
    };

    // The declaration of the member and, for a partial one, of its implementing part.
    private static IEnumerable<SyntaxReference> DeclarationsOf(ISymbol s) => s switch
    {
        IMethodSymbol { PartialImplementationPart: { } impl } => s.DeclaringSyntaxReferences.Concat(impl.DeclaringSyntaxReferences),
        IPropertySymbol { PartialImplementationPart: { } impl } => s.DeclaringSyntaxReferences.Concat(impl.DeclaringSyntaxReferences),
        _ => s.DeclaringSyntaxReferences,
    };

    /// <summary>The documentation id part of a <see cref="Key"/>.</summary>
    internal static string IdOfKey(string key)
    {
        var at = key.LastIndexOf('@');
        return at < 0 ? key : key[..at];
    }

    private static FamilyMember Describe(ISymbol symbol)
    {
        var file = symbol.Locations.FirstOrDefault(l => l.IsInSource)?.SourceTree?.FilePath ?? string.Empty;
        var signature = symbol is IMethodSymbol m
            ? $"{SimpleName(m)}({string.Join(", ", m.Parameters.Select(p => p.Type.ToDisplayString(SignatureFormat)))})"
            : SimpleName(symbol);
        return new FamilyMember(symbol.ContainingType.Name, file, signature) { Type = symbol.ContainingType };
    }
}
