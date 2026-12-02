using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGenerationEngine.Core;

/// <summary>
/// The steps rename property and rename method share once the named class's own checks have
/// passed: the family, the clash checks over every class of it, the warnings, the write and the
/// message. What differs between the two (the word in the message, the clash rule, the extra
/// warnings) is passed in.
/// </summary>
internal static class MemberRename
{
    /// <summary>Why newName cannot be used in a class (all its parts), or null.</summary>
    internal delegate string? ClashCheck(IReadOnlyList<ClassPart> parts, string className);

    internal static MemberRenameResult Refused(string message) => new(false, message, [], []);

    /// <summary>
    /// Runs <paramref name="rename"/>, turning a file that cannot be read or written into a
    /// refusal that says why.
    /// </summary>
    internal static MemberRenameResult Guard(Func<MemberRenameResult> rename)
    {
        try
        {
            return rename();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Validation.NotUtf8Exception)
        {
            return Refused(ex.Message);
        }
    }

    /// <param name="parts">Every part of the named class.</param>
    /// <param name="className">The class as declared, for messages.</param>
    /// <param name="name">The member as declared.</param>
    /// <param name="noun">"Property" or "Method", as the message starts.</param>
    /// <param name="overloadNote">Text for after the class name in the message, or empty.</param>
    /// <param name="clashIn">The kind's rule for a name that is taken in a class.</param>
    /// <param name="kindWarnings">Warnings only this kind has, added after the shared ones.</param>
    internal static MemberRenameResult Run(
        string workspaceRoot,
        IReadOnlyList<ClassPart> parts,
        string className,
        string name,
        string newName,
        MemberKind kind,
        string noun,
        string overloadNote,
        ClashCheck clashIn,
        Action<List<string>, MemberFamilyResult> kindWarnings)
    {
        // The named class's clash checks come first: they are cheap, and today's messages
        // must not wait for a compile of the workspace.
        if (clashIn(parts, className) is { } clash)
            return Refused(clash);

        var ws = SymbolRename.CompileWorkspace(workspaceRoot);
        var family = MemberFamily.Find(ws, className, name, kind);
        if (family.Refusal is { } refusal)
            return Refused(refusal);

        // The same checks for every other class of the family: a rename that fits the named
        // class can still collide in an implementer. The type is found in the compilation from
        // the file that declares the family member, and every part of it is read from the
        // syntax the compiler holds, so a partial class is checked across all its files and
        // two types of one name in different namespaces stay apart.
        var namedFiles = parts.Select(p => Path.GetFullPath(p.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<(string, string)>();
        foreach (var member in family.Members)
        {
            var file = Path.GetFullPath(member.File);
            if ((member.ClassName == className && namedFiles.Contains(file)) || !seen.Add((member.ClassName, file)))
                continue;

            if (clashIn(PartsOf(ws, member), member.ClassName) is { } other)
                return Refused(other);
        }

        var classes = family.Members.Select(m => m.ClassName)
            .Prepend(className).Distinct(StringComparer.Ordinal).ToList();

        var collected = SymbolRename.Collect(ws, family.SymbolIds, name, newName, workspaceRoot);

        // Every file is read strictly before the first is written, so a refusal leaves the
        // workspace untouched.
        if (Relationships.RelationshipWriter.Unreadable(collected.Edits.Select(e => e.Path)) is { } unreadable)
            return Refused(unreadable);

        // Before Apply: a folder that cannot be read must not turn a rename that is done into
        // a refusal.
        var warnings = Warnings(workspaceRoot, ws, collected, name, newName);
        kindWarnings(warnings, family);

        if (!SymbolRename.Apply(collected.Edits, [], name, out var applied))
            return Refused(applied);

        var declaring = family.Members.Select(m => Path.GetFullPath(m.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = collected.Edits.Select(e => e.Path).Where(f => !declaring.Contains(f)).ToList();
        var also = classes.Skip(1).ToList();

        var message = $"{noun} '{name}' renamed to '{newName}' in '{className}'{overloadNote}."
            + (also.Count > 0 ? $" Also renamed in: {string.Join(", ", also)}." : string.Empty)
            + (others.Count > 0
                ? $" References updated in {others.Count} other file{(others.Count == 1 ? "" : "s")}: "
                    + $"{ClassRenameService.Shown(others.Select(f => Path.GetFileName(f)))}."
                : string.Empty);

        return new MemberRenameResult(true, message, warnings, classes);
    }

    // Every declaration of the type that holds the family member, whatever file it is in.
    private static List<ClassPart> PartsOf(WorkspaceCompilations ws, FamilyMember member)
    {
        var parts = new List<ClassPart>();
        foreach (var project in ws.Projects)
        {
            foreach (var symbol in project.Compilation.GetSymbolsWithName(member.ClassName, SymbolFilter.Type)
                .OfType<INamedTypeSymbol>())
            {
                var refs = symbol.DeclaringSyntaxReferences;
                if (!refs.Any(r => string.Equals(Path.GetFullPath(r.SyntaxTree.FilePath), Path.GetFullPath(member.File),
                        StringComparison.OrdinalIgnoreCase)))
                    continue;

                foreach (var r in refs)
                {
                    if (r.GetSyntax() is TypeDeclarationSyntax node
                        && !parts.Any(p => p.Node.SyntaxTree == node.SyntaxTree && p.Node.Span == node.Span))
                        parts.Add(new ClassPart(r.SyntaxTree.FilePath, node.SyntaxTree.GetRoot(), node));
                }
            }
        }

        return parts;
    }

    // The warnings both kinds have: uses the binding could not check, and the text it cannot see.
    private static List<string> Warnings(
        string workspaceRoot, WorkspaceCompilations ws, CollectedEdits collected, string oldName, string newName)
    {
        var warnings = new List<string>();

        if (collected.Unbound.Count > 0)
            warnings.Add($"These uses of '{oldName}' could not be checked and were not renamed: "
                + $"{ClassRenameService.Shown(collected.Unbound)}.");

        try
        {
            warnings.AddRange(ClassRenameService.Warnings(
                workspaceRoot, ws.CoveredFiles, collected.StringUses, oldName, newName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"Some folders could not be read, so code in them was not checked for '{oldName}'.");
        }

        return warnings;
    }
}
