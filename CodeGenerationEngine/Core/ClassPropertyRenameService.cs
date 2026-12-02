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

    public static MemberRenameResult Rename(string workspaceRoot, string className, string oldName, string newName) =>
        MemberRename.Guard(() =>
        {
            if (!ClassMethodEditService.TryLoadParts(workspaceRoot, className, out var parts, out var failure))
                return MemberRename.Refused(failure);

            // Exact name first, then another case of it, in any of the class's partial files, as
            // remove property finds it.
            if (ClassMethodEditService.PropertyNamed(parts, oldName) is not (var part, var property))
                return MemberRename.Refused(ClassMethodEditService.NotFound(parts, oldName, "Property"));

            // As declared, for the messages: "item" found Item.
            className = part.Node.Identifier.Text;
            var name = property.Identifier.Text;

            if (MemberNames.NotAnIdentifier(newName, "property") is { } bad)
                return MemberRename.Refused(bad);

            return MemberRename.Run(
                workspaceRoot, parts, className, name, newName, MemberKind.Property, "Property", string.Empty,
                (classParts, declared, renamed) => ClashIn(classParts, declared, renamed, newName),
                m => m == property,
                (warnings, _) => AddDataWarning(warnings, workspaceRoot, name, newName));
        });

    // Why newName cannot be used in this class (all its parts), or null. The properties being
    // renamed are those renamed says.
    private static string? ClashIn(
        IReadOnlyList<ClassPart> parts, string className, Func<MemberDeclarationSyntax, bool> renamed, string newName)
    {
        var own = parts.SelectMany(p => p.Node.Members.OfType<PropertyDeclarationSyntax>()).Where(renamed).ToList();

        if (parts.Any(p => p.Node.Members.OfType<PropertyDeclarationSyntax>()
                .Any(x => !own.Contains(x) && x.Identifier.Text.Equals(newName, StringComparison.Ordinal))))
            return $"Property '{newName}' already exists in '{className}'.";

        return MemberNames.Taken(parts, newName, own);
    }

    // Saved data is keyed by the property name; the app reads nothing under the new one.
    private static void AddDataWarning(List<string> warnings, string workspaceRoot, string oldName, string newName)
    {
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

    }
}
