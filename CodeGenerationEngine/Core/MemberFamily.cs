using Microsoft.CodeAnalysis;

namespace CodeGenerationEngine.Core;

internal enum MemberKind { Property, Method }

/// <summary>One member of a family: the class that declares it, its file and a signature for messages.</summary>
internal sealed record FamilyMember(string ClassName, string File, string Signature);

/// <summary>
/// The documentation-comment ids of every member that must be renamed together, the members for
/// messages, same-named overloads that are not linked, and why the family cannot be renamed.
/// </summary>
internal sealed record MemberFamilyResult(
    IReadOnlySet<string> SymbolIds,
    IReadOnlyList<FamilyMember> Members,
    IReadOnlyList<FamilyMember> UnlinkedOverloads,
    string? Refusal);

/// <summary>
/// Finds "member X of class C" as a set of symbols: the member, the interface members it
/// implements, the other implementations of those, and the overrides up and down the chain.
/// </summary>
/// <remarks>
/// A project that references another sees its types through a metadata reference, so one member is
/// a different ISymbol object in each compilation. Every comparison here is by documentation
/// comment id, and every source type of every compilation is searched.
/// </remarks>
internal static class MemberFamily
{
    private static readonly SymbolDisplayFormat SignatureFormat = SymbolDisplayFormat.MinimallyQualifiedFormat;

    public static MemberFamilyResult Find(WorkspaceCompilations ws, string className, string memberName, MemberKind kind)
    {
        var types = SourceTypes(ws);
        var type = Pick(types, t => t.Name, className);
        if (type is null)
            return Refused($"Class '{className}' was not found.");

        var named = Members(type, kind).ToList();
        var first = Pick(named, SimpleName, memberName);
        if (first is null)
            return Refused($"{type.Name} has no {(kind == MemberKind.Property ? "property" : "method")} '{memberName}'.");

        var name = SimpleName(first);

        // Every candidate in the workspace that could belong, with the symbols it is tied to.
        var candidates = new List<(ISymbol Symbol, string Id, List<ISymbol> Links)>();
        foreach (var t in types)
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

                candidates.Add((m, Id(m), links));
            }
        }

        // Interface members and their implementations, found from the implementing type so that a
        // member inherited from a base class (class D : Base, I) is tied to the interface too.
        var byId = candidates.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().Links);
        foreach (var t in types)
        {
            foreach (var iface in t.AllInterfaces)
            {
                foreach (var im in iface.GetMembers(name).Where(x => IsKind(x, kind)))
                {
                    var impl = t.FindImplementationForInterfaceMember(im);
                    if (impl is not null && IsKind(impl, kind) && SimpleName(impl) == name
                        && byId.TryGetValue(Id(impl), out var links) && links.All(l => Id(l) != Id(im)))
                        links.Add(im);
                }
            }
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in named.Where(m => SimpleName(m) == name))
            ids.Add(Id(m));

        // Close over the links in both directions until nothing is added.
        bool grew;
        do
        {
            grew = false;
            foreach (var (_, id, links) in candidates)
            {
                if (ids.Contains(id) || links.Any(l => ids.Contains(Id(l))))
                {
                    grew |= ids.Add(id);
                    foreach (var l in links)
                        grew |= ids.Add(Id(l));
                }
            }
        }
        while (grew);

        string? refusal = null;
        foreach (var (_, id, links) in candidates)
        {
            if (!ids.Contains(id))
                continue;

            foreach (var l in links.Where(l => !l.Locations.Any(x => x.IsInSource)))
            {
                var verb = l.ContainingType.TypeKind == TypeKind.Interface ? "implements" : "overrides";
                refusal ??= $"'{name}' {verb} {l.ContainingType.Name}.{name} from the framework, so it cannot be renamed.";
            }
        }

        var members = new List<FamilyMember>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (symbol, id, _) in candidates
            .Where(c => ids.Contains(c.Id))
            .OrderBy(c => SymbolEqualityComparer.Default.Equals(c.Symbol.ContainingType, type) ? 0 : 1))
        {
            if (seen.Add(id))
                members.Add(Describe(symbol));
        }

        // Overloads that a reached class declares but no link ties to the family.
        var unlinked = new List<FamilyMember>();
        if (kind == MemberKind.Method)
        {
            var reached = candidates.Where(c => ids.Contains(c.Id)).Select(c => c.Symbol.ContainingType).ToList();
            foreach (var (symbol, id, _) in candidates.Where(c => !ids.Contains(c.Id)))
                if (reached.Any(r => SymbolEqualityComparer.Default.Equals(r, symbol.ContainingType)) && seen.Add(id))
                    unlinked.Add(Describe(symbol));
        }

        return new MemberFamilyResult(ids, members, unlinked, refusal);
    }

    private static MemberFamilyResult Refused(string message) => new(new HashSet<string>(), [], [], message);

    private static List<INamedTypeSymbol> SourceTypes(WorkspaceCompilations ws)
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

        foreach (var project in ws.Projects)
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

    private static string Id(ISymbol s) => s.OriginalDefinition.GetDocumentationCommentId() ?? s.OriginalDefinition.ToDisplayString();

    private static bool SameId(ISymbol? a, ISymbol b) => a is not null && Id(a) == Id(b);

    private static FamilyMember Describe(ISymbol symbol)
    {
        var file = symbol.Locations.FirstOrDefault(l => l.IsInSource)?.SourceTree?.FilePath ?? string.Empty;
        var signature = symbol is IMethodSymbol m
            ? $"{SimpleName(m)}({string.Join(", ", m.Parameters.Select(p => p.Type.ToDisplayString(SignatureFormat)))})"
            : SimpleName(symbol);
        return new FamilyMember(symbol.ContainingType.Name, file, signature);
    }
}
