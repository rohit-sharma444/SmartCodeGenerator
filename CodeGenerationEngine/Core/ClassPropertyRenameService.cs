using System.Text.RegularExpressions;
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

            var ws = SymbolRename.CompileWorkspace(workspaceRoot);
            var family = MemberFamily.Find(ws, className, name, MemberKind.Property);
            if (family.Refusal is { } refusal)
                return Refused(refusal);

            // The named class first, then the others as the family lists them.
            var classes = family.Members.Select(m => m.ClassName)
                .Prepend(className).Distinct(StringComparer.Ordinal).ToList();

            // The clash checks run for every class of the family: a rename that fits the named
            // class can still collide in an implementer.
            foreach (var familyClass in classes)
            {
                if (familyClass != className
                    && !ClassMethodEditService.TryLoadParts(workspaceRoot, familyClass, out parts, out failure))
                    return Refused(failure);

                var own = familyClass == className
                    ? property
                    : ClassMethodEditService.PropertyNamed(parts, name)?.Property;
                var except = own is null ? [] : new[] { own };

                if (parts.Any(p => p.Node.Members.OfType<PropertyDeclarationSyntax>()
                        .Any(x => x != own && x.Identifier.Text.Equals(newName, StringComparison.Ordinal))))
                    return Refused($"Property '{newName}' already exists in '{familyClass}'.");

                if (MemberNames.Taken(parts, newName, except) is { } taken)
                    return Refused(taken);
            }

            var collected = SymbolRename.Collect(ws, family.SymbolIds, name, newName, workspaceRoot);

            // Every file is read strictly before the first is written, so a refusal leaves the
            // workspace untouched.
            if (Relationships.RelationshipWriter.Unreadable(collected.Edits.Select(e => e.Path)) is { } unreadable)
                return Refused(unreadable);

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

            return new MemberRenameResult(true, message, Warnings(workspaceRoot, ws, collected, name, newName), classes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refused(ex.Message);
        }
    }

    private static MemberRenameResult Refused(string message) => new(false, message, [], []);

    private static List<string> Warnings(
        string workspaceRoot, WorkspaceCompilations ws, CollectedEdits collected, string oldName, string newName)
    {
        var warnings = new List<string>();

        if (collected.Unbound.Count > 0)
            warnings.Add($"These uses of '{oldName}' could not be checked and were not renamed: "
                + $"{ClassRenameService.Shown(collected.Unbound)}.");

        warnings.AddRange(ClassRenameService.Warnings(
            workspaceRoot, ws.CoveredFiles, collected.StringUses, oldName, newName));

        // Saved data is keyed by the property name; the app reads nothing under the new one.
        var key = new Regex($@"""{Regex.Escape(oldName)}""\s*:");
        var data = new List<string>();
        foreach (var f in Directory.EnumerateFiles(workspaceRoot, "*.json", SearchOption.AllDirectories))
        {
            var sep = Path.DirectorySeparatorChar;
            if (f.Contains($"{sep}bin{sep}") || f.Contains($"{sep}obj{sep}") || f.Contains($"{sep}.codegen{sep}"))
                continue;

            try
            {
                if (key.IsMatch(File.ReadAllText(f)))
                    data.Add(Path.GetFileName(f));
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
