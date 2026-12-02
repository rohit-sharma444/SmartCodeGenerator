using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGenerationEngine.Core;

/// <summary>
/// The outcome of renaming a member: whether it was done, what to tell the user, the warnings for
/// code the rename could not reach, and the declared name of every class or interface whose member
/// was renamed (the named class first).
/// </summary>
public sealed record MemberRenameResult(
    bool Ok, string Message, IReadOnlyList<string> Warnings, IReadOnlyList<string> RenamedClasses);

/// <summary>
/// Renames a property, every reference to it in the workspace, and the properties it is tied to
/// (the interface property it implements, the other implementations, the overrides). Uses are
/// found by binding, so an unrelated property of the same name is left alone. Text the binding
/// cannot see (strings, pages, saved data) is not changed; each is reported as a warning.
/// </summary>
public static class ClassPropertyRenameService
{
    public static bool RenameProperty(
        string workspaceRoot,
        string className,
        string oldName,
        string newName,
        out string message)
    {
        var result = Rename(workspaceRoot, className, oldName, newName);
        message = result.Message;
        return result.Ok;
    }

    public static MemberRenameResult Rename(string workspaceRoot, string className, string oldName, string newName)
    {
        try
        {
            if (!ClassMethodEditService.TryLoadParts(workspaceRoot, className, out var parts, out var failure))
                return Refused(failure);

            // Exact name first, then another case of it, in any of the class's partial files, as
            // remove property finds it.
            if (ClassMethodEditService.PropertyNamed(parts, oldName) is not (var part, var property))
                return Refused(ClassMethodEditService.NotFound(parts, oldName, "Property"));

            // As declared, for the messages: "item" found Item.
            className = part.Node.Identifier.Text;
            var name = property.Identifier.Text;

            if (MemberNames.NotAnIdentifier(newName, "property") is { } bad)
                return Refused(bad);

            // The named class's clash checks come first: they are cheap, and today's messages
            // must not wait for a compile of the workspace.
            if (ClashIn(parts, className, property, newName) is { } clash)
                return Refused(clash);

            var ws = SymbolRename.CompileWorkspace(workspaceRoot);
            var family = MemberFamily.Find(ws, className, name, MemberKind.Property);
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

                var memberParts = PartsOf(ws, member);
                var own = memberParts.SelectMany(p => p.Node.Members.OfType<PropertyDeclarationSyntax>())
                    .FirstOrDefault(x => x.Identifier.Text == name);

                if (ClashIn(memberParts, member.ClassName, own, newName) is { } other)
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

            if (!SymbolRename.Apply(collected.Edits, [], name, out var applied))
                return Refused(applied);

            var declaring = family.Members.Select(m => Path.GetFullPath(m.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var others = collected.Edits.Select(e => e.Path).Where(f => !declaring.Contains(f)).ToList();
            var also = classes.Skip(1).ToList();

            var message = $"Property '{name}' renamed to '{newName}' in '{className}'."
                + (also.Count > 0 ? $" Also renamed in: {string.Join(", ", also)}." : string.Empty)
                + (others.Count > 0
                    ? $" References updated in {others.Count} other file{(others.Count == 1 ? "" : "s")}: "
                        + $"{ClassRenameService.Shown(others.Select(f => Path.GetFileName(f)))}."
                    : string.Empty);

            return new MemberRenameResult(true, message, warnings, classes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Validation.NotUtf8Exception)
        {
            return Refused(ex.Message);
        }
    }

    private static MemberRenameResult Refused(string message) => new(false, message, [], []);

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

    // Why newName cannot be used in this class (all its parts), or null. own is the property being renamed.
    private static string? ClashIn(IReadOnlyList<ClassPart> parts, string className, PropertyDeclarationSyntax? own, string newName)
    {
        if (parts.Any(p => p.Node.Members.OfType<PropertyDeclarationSyntax>()
                .Any(x => x != own && x.Identifier.Text.Equals(newName, StringComparison.Ordinal))))
            return $"Property '{newName}' already exists in '{className}'.";

        return MemberNames.Taken(parts, newName, own is null ? [] : [own]);
    }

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

        // Saved data is keyed by the property name; the app reads nothing under the new one.
        var key = new Regex($@"""{Regex.Escape(oldName)}""\s*:");
        var data = new List<string>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var f in Directory.EnumerateFiles(workspaceRoot, "*.json", options))
        {
            var relative = Path.GetRelativePath(workspaceRoot, f);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var folders = segments[..^1];
            if (folders.Any(x => x.Equals("bin", StringComparison.OrdinalIgnoreCase)
                    || x.Equals("obj", StringComparison.OrdinalIgnoreCase)
                    || x.Equals(".codegen", StringComparison.OrdinalIgnoreCase)
                    || x.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
                || relative.Contains($"wwwroot{Path.DirectorySeparatorChar}lib{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                if (key.IsMatch(File.ReadAllText(f)))
                    data.Add(relative);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        if (data.Count > 0)
            warnings.Add($"Saved data in {ClassRenameService.Shown(data)} still has '{oldName}'; "
                + $"the app will not read that value under '{newName}'.");

        return warnings;
    }
}
