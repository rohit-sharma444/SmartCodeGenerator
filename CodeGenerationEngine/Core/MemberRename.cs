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
    /// <summary>
    /// Why newName cannot be used in a class (all its parts), or null. <paramref name="renamed"/>
    /// tells the declarations that are being renamed from those that only share the old name.
    /// </summary>
    internal delegate string? ClashCheck(
        IReadOnlyList<ClassPart> parts, string className, Func<MemberDeclarationSyntax, bool> renamed);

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
    /// <param name="namedRenamed">The named class's declarations that are being renamed.</param>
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
        Func<MemberDeclarationSyntax, bool> namedRenamed,
        Action<List<string>, MemberFamilyResult> kindWarnings)
    {
        // The named class's clash checks come first: they are cheap, and today's messages
        // must not wait for a compile of the workspace.
        if (clashIn(parts, className, namedRenamed) is { } clash)
            return Refused(clash);

        var ws = SymbolRename.CompileWorkspace(workspaceRoot);

        // The type the edit commands found (its file and declaration), not the first type of the
        // name in the workspace.
        var family = MemberFamily.Find(ws, parts[0], name, kind);
        if (family.Refusal is { } refusal)
            return Refused(refusal);

        // The same checks for every other class of the family: a rename that fits the named
        // class can still collide in an implementer. Every part of the type is read from the
        // syntax the compiler holds, so a partial class is checked across all its files and
        // two types of one name in different namespaces stay apart. Only the family's own
        // declarations count as renamed: an unlinked overload keeps the old name.
        var namedFiles = parts.Select(p => Path.GetFullPath(p.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<(string, string)>();
        foreach (var member in family.Members)
        {
            var file = Path.GetFullPath(member.File);
            var typeId = member.Type is null ? member.ClassName : MemberFamily.Id(member.Type);
            if ((typeId == family.NamedTypeId && namedFiles.Contains(file)) || !seen.Add((typeId, file)))
                continue;

            var memberParts = PartsOf(member);
            if (memberParts.Count == 0)
                return Refused($"The declaration of {member.ClassName} could not be read, so '{name}' was not renamed.");

            bool Renamed(MemberDeclarationSyntax m) =>
                family.Declarations.Contains((Path.GetFullPath(m.SyntaxTree.FilePath), m.Span));

            if (clashIn(memberParts, member.ClassName, Renamed) is { } other)
                return Refused(other);
        }

        // A name the new member would share with a base or derived class's member: code that
        // used one would silently use the other.
        if (MemberFamily.Rebinding(family, name, newName) is { } rebinding)
            return Refused(rebinding);

        var classes = family.Members.Select(m => m.ClassName)
            .Prepend(className).Distinct(StringComparer.Ordinal).ToList();

        // Only the projects that can see the family: another project's type of the same full
        // name is another type.
        var collected = SymbolRename.Collect(
            ws with { Projects = family.Scope }, family.SymbolIds, name, newName, workspaceRoot, family.SymbolKeys);

        // A renamed use where the new name already means something else would compile and do
        // something else: Total + Amount with a parameter Amount becomes Amount + Amount.
        if (collected.Captured.Count > 0)
            return Refused($"'{name}' cannot be renamed to '{newName}': where '{name}' is used, '{newName}' already means "
                + $"something else, so the code would change meaning: {ClassRenameService.Shown(collected.Captured)}.");

        // The safety net: compiled again with the edits in memory, every renamed use must still
        // name the family and every existing use of the new name must bind as before.
        var rebound = SymbolRename.Rebind(ws, family.Scope, collected, family.SymbolKeys, name, newName, workspaceRoot);
        if (rebound.Count > 0)
            return Refused($"'{name}' cannot be renamed to '{newName}': after the rename, code would use a different "
                + $"member or no longer compile at {ClassRenameService.Shown(rebound)}.");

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
        // Each other class with why it was renamed: "Invoice (implements ITotal.Total)".
        var also = classes.Skip(1)
            .Select(c => family.Members.FirstOrDefault(m => m.ClassName == c && m.Reason.Length > 0) is { } m
                ? $"{c} ({m.Reason})"
                : c)
            .ToList();

        var message = $"{noun} '{name}' renamed to '{newName}' in '{className}'{overloadNote}."
            + (also.Count > 0 ? $" Also renamed in: {string.Join(", ", also)}." : string.Empty)
            + (others.Count > 0
                ? $" References updated in {others.Count} other file{(others.Count == 1 ? "" : "s")}: "
                    + $"{ClassRenameService.Shown(others.Select(f => Path.GetFileName(f)))}."
                : string.Empty);

        return new MemberRenameResult(true, message, warnings, classes);
    }

    // Every declaration of the type that holds the family member, whatever file it is in.
    private static List<ClassPart> PartsOf(FamilyMember member)
    {
        var parts = new List<ClassPart>();
        if (member.Type is null)
            return parts;

        foreach (var r in member.Type.DeclaringSyntaxReferences)
        {
            if (r.GetSyntax() is TypeDeclarationSyntax node
                && !parts.Any(p => p.Node.SyntaxTree == node.SyntaxTree && p.Node.Span == node.Span))
                parts.Add(new ClassPart(r.SyntaxTree.FilePath, node.SyntaxTree.GetRoot(), node));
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
