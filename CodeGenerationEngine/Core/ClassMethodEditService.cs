using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGenerationEngine.Core;

/// <summary>
/// Deletes or renames a method declared in one class. Delete changes the declaration only; rename
/// is <see cref="MemberRename"/>. Files are written back with their layout intact.
/// </summary>
public static class ClassMethodEditService
{
    /// <summary>
    /// Removes the method. Refuses when the name is overloaded: which one the user meant
    /// cannot be told from a name, and deleting all of them would take more than was asked.
    /// </summary>
    public static bool DeleteMethod(string workspaceRoot, string className, string methodName, out string message)
    {
        if (!TryLoadParts(workspaceRoot, className, out var parts, out message))
            return false;

        // As declared, for the messages: "order" found Order.
        className = parts[0].Node.Identifier.Text;

        var matches = MethodsNamed(parts, methodName);

        if (matches.Count == 0)
        {
            message = NotFound(parts, methodName, "Method");
            return false;
        }

        var name = matches[0].Member.Identifier.Text;

        if (matches.Count > 1)
        {
            message = $"'{className}' has {matches.Count} methods named '{name}', so none was removed:"
                + string.Concat(matches.Select(m => Environment.NewLine + "  " + Signature(m.Member)));
            return false;
        }

        var (part, method) = matches[0];
        var root = MemberRemoval.Remove(part.Root, method);

        return TryWrite(part.File, root, $"Method '{name}' removed from '{className}'.", out message);
    }

    /// <summary>
    /// Renames the method (every overload of it in the named class, since they share the one name,
    /// in whichever of the class's partial files each one is), every reference to it in the
    /// workspace, and the methods it is tied to: the interface method it implements, the other
    /// implementations, the overrides. Text the binding cannot see is reported as a warning.
    /// </summary>
    public static bool RenameMethod(
        string workspaceRoot, string className, string oldName, string newName, out string message)
    {
        var result = Rename(workspaceRoot, className, oldName, newName);
        message = result.Message;
        return result.Ok;
    }

    public static MemberRenameResult Rename(string workspaceRoot, string className, string oldName, string newName) =>
        MemberRename.Guard(() =>
        {
            if (!TryLoadParts(workspaceRoot, className, out var parts, out var failure))
                return MemberRename.Refused(failure);

            var matches = MethodsNamed(parts, oldName);

            if (matches.Count == 0)
                return MemberRename.Refused(NotFound(parts, oldName, "Method"));

            // As declared, for the messages: "order" found Order.
            className = parts[0].Node.Identifier.Text;
            var name = matches[0].Member.Identifier.Text;

            if (MemberNames.NotAnIdentifier(newName, "method") is { } bad)
                return MemberRename.Refused(bad);

            // A partial method's two parts (declaration and implementation) are one overload.
            var count = matches.Count(m => !IsPartialImplementation(m.Member, matches.Select(x => x.Member)));
            var overloads = count > 1 ? $" ({count} overloads)" : string.Empty;

            return MemberRename.Run(
                workspaceRoot, parts, className, name, newName, MemberKind.Method, "Method", overloads,
                (classParts, declared, renamed) => MethodClashIn(classParts, declared, renamed, newName),
                m => m is MethodDeclarationSyntax method && method.Identifier.Text == name,
                (warnings, family) =>
                {
                    // Overloads of the name in a class the rename reaches that nothing ties to
                    // the family keep their name; a call to one is not a call to the family.
                    foreach (var unlinked in family.UnlinkedOverloads)
                        warnings.Add($"{unlinked.Signature} in {unlinked.ClassName} was not renamed: it is not part of the family.");
                });
        });

    // Why newName cannot be used in this class (all its parts), or null. The methods being
    // renamed are those renamed says: in the named class every overload of the name, in another
    // class of the family only its family members (an unlinked overload keeps the old name).
    private static string? MethodClashIn(
        IReadOnlyList<ClassPart> parts, string className, Func<MemberDeclarationSyntax, bool> renamed, string newName)
    {
        if (parts.Any(p => p.Node.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.Text.Equals(newName, StringComparison.Ordinal))))
            return $"Method '{newName}' already exists in '{className}'.";

        var own = parts.SelectMany(p => p.Node.Members.OfType<MethodDeclarationSyntax>()).Where(renamed);
        return MemberNames.Taken(parts, newName, own);
    }

    // The implementing part of a partial method whose declaring part (no body, same parameter
    // types) is among the others.
    private static bool IsPartialImplementation(MethodDeclarationSyntax method, IEnumerable<MethodDeclarationSyntax> all)
    {
        static bool Partial(MethodDeclarationSyntax m) => m.Modifiers.Any(SyntaxKind.PartialKeyword);
        static bool HasBody(MethodDeclarationSyntax m) => m.Body != null || m.ExpressionBody != null;
        static string Types(MethodDeclarationSyntax m) =>
            string.Join(",", m.ParameterList.Parameters.Select(p => p.Type?.ToString() ?? string.Empty));

        return Partial(method) && HasBody(method)
            && all.Any(o => o != method && Partial(o) && !HasBody(o) && Types(o) == Types(method));
    }

    private static List<(ClassPart Part, MethodDeclarationSyntax Member)> MethodsNamed(
        IReadOnlyList<ClassPart> parts, string name) =>
        [.. Named(parts.SelectMany(p => p.Node.Members.OfType<MethodDeclarationSyntax>().Select(m => (Part: p, Member: m))),
            x => x.Member.Identifier.Text, name)];

    /// <summary>
    /// The items called <paramref name="wanted"/>: the exact spelling first, else a different case of
    /// it, as remove property has always matched. A different case that fits two different names
    /// (Save and SAVE) matches neither, since which was meant cannot be told.
    /// </summary>
    internal static List<T> Named<T>(IEnumerable<T> items, Func<T, string> nameOf, string wanted)
    {
        var all = items.ToList();
        var exact = all.Where(i => nameOf(i).Equals(wanted, StringComparison.Ordinal)).ToList();
        if (exact.Count > 0)
            return exact;

        var loose = all.Where(i => nameOf(i).Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return loose.Select(nameOf).Distinct(StringComparer.Ordinal).Count() == 1 ? loose : [];
    }

    /// <summary>The declared name of the method called <paramref name="name"/> in any part, or null.</summary>
    internal static string? MethodNamed(IReadOnlyList<ClassPart> parts, string name) =>
        MethodsNamed(parts, name) is { Count: > 0 } found ? found[0].Member.Identifier.Text : null;

    /// <summary>The first property called <paramref name="name"/> in any part, with its part.</summary>
    internal static (ClassPart Part, PropertyDeclarationSyntax Property)? PropertyNamed(
        IReadOnlyList<ClassPart> parts, string name)
    {
        var found = Named(
            parts.SelectMany(p => p.Node.Members.OfType<PropertyDeclarationSyntax>().Select(m => (Part: p, Member: m))),
            x => x.Member.Identifier.Text, name);
        return found.Count > 0 ? (found[0].Part, found[0].Member) : null;
    }

    /// <summary>
    /// Why no <paramref name="kind"/> called <paramref name="wanted"/> was found: none has the name
    /// in any case, or it fits two that differ only in case (Email and email), which
    /// <see cref="Named"/> refuses to choose between.
    /// </summary>
    internal static string NotFound(IReadOnlyList<ClassPart> parts, string wanted, string kind)
    {
        var className = parts.Count > 0 ? parts[0].Node.Identifier.Text : wanted;
        var fits = parts.SelectMany(p => p.Node.Members)
            .Where(m => kind == "Method" ? m is MethodDeclarationSyntax : m is PropertyDeclarationSyntax)
            .Select(m => m is MethodDeclarationSyntax md ? md.Identifier.Text : ((PropertyDeclarationSyntax)m).Identifier.Text)
            .Where(n => n.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // "show properties" lists it, so "not found" alone reads as a mistake.
        if (kind == "Property" && fits.Count == 0
            && parts.FirstOrDefault(p => p.Node is RecordDeclarationSyntax { ParameterList: { } list }
                && list.Parameters.Any(x => x.Identifier.Text.Equals(wanted, StringComparison.OrdinalIgnoreCase))) is { } part)
            return $"'{wanted}' is a positional parameter of record '{className}', which this command cannot change. "
                + $"Edit the record's declaration in {Path.GetFileName(part.File)}.";

        return fits.Count > 1
            ? $"'{wanted}' is ambiguous in '{className}': it fits {string.Join(" and ", fits)}. Type the name with its exact case."
            : $"{kind} '{wanted}' not found in '{className}'.";
    }

    private static string Signature(MethodDeclarationSyntax method) =>
        $"{method.ReturnType} {method.Identifier.Text}{method.ParameterList}";

    /// <summary>
    /// The class's declaration in <c>&lt;Class&gt;.cs</c> first, then, when it is partial, its other
    /// partial declarations in the workspace: a member added by hand to Order.Logic.cs is as much the
    /// class's as one in Order.cs. Every part in the same namespace, a second one in Order.cs
    /// included; the parts of one file share its root.
    /// </summary>
    internal static bool TryLoadParts(
        string workspaceRoot, string className, out List<ClassPart> parts, out string message)
    {
        parts = [];
        if (!TryLoad(workspaceRoot, className, out var file, out var root, out var classNode, out message))
            return false;

        parts.Add(new ClassPart(file, root, classNode));
        if (!classNode.Modifiers.Any(SyntaxKind.PartialKeyword))
            return true;

        var name = classNode.Identifier.Text;
        var ns = NamespaceOf(classNode);

        bool IsPart(TypeDeclarationSyntax c) =>
            c.Kind() == classNode.Kind()
            && c.Identifier.Text.Equals(name, StringComparison.Ordinal)
            && c.Modifiers.Any(SyntaxKind.PartialKeyword)
            && NamespaceOf(c) == ns;

        // The other parts in the class's own file.
        parts.AddRange(root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(c => c != classNode && IsPart(c))
            .Select(c => new ClassPart(file, root, c)));

        // Parts in the class's own project: another project's partial of the same name is
        // another class.
        foreach (var other in ClassFiles.Under(TypeResolution.ProjectFolderOf(workspaceRoot, file) ?? ClassFiles.SearchRoot(workspaceRoot)))
        {
            if (string.Equals(Path.GetFullPath(other), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
                continue;

            if (!TryReadCandidate(other, out var text, out var notUtf8))
                continue;

            if (!text.Contains("partial", StringComparison.Ordinal) || !text.Contains(name, StringComparison.Ordinal))
                continue;

            var otherRoot = CSharpSyntaxTree.ParseText(text).GetRoot();
            var found = otherRoot.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(IsPart).ToList();

            if (found.Count == 0)
                continue;

            // A part of the class an edit may write, in a file that is not UTF-8: refused, not
            // skipped (the member would be "not found") and not decoded wrong.
            if (notUtf8 != null)
            {
                parts = [];
                message = notUtf8.Message;
                return false;
            }

            parts.AddRange(found.Select(part => new ClassPart(other, otherRoot, part)));
        }

        return true;
    }

    // The namespace and any enclosing types: a nested partial Order is not the top-level one.
    private static string NamespaceOf(TypeDeclarationSyntax node) =>
        string.Join(".", node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()))
        + "/" + string.Join(".", node.Ancestors().OfType<TypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text));

    // Find the class's file by name, then the class in it - or the interface: create interface
    // writes one, and its members are edited by the same commands.
    internal static bool TryLoad(
        string workspaceRoot, string className,
        out string file, out SyntaxNode root, out TypeDeclarationSyntax classNode, out string message)
    {
        file = string.Empty;
        root = null!;
        classNode = null!;
        message = string.Empty;

        try
        {
            // In the selected project, and refused when more than one file has the name.
            if (!ClassFiles.TryFind(workspaceRoot, className, out var found, out message))
                return false;

            if (found != null)
            {
                file = found;

                // Strictly: a file that is not UTF-8 throws NotUtf8Exception, an IOException, and
                // the edit is refused below with its message.
                root = CSharpSyntaxTree.ParseText(Validation.SourceFileText.Load(file)).GetRoot();

                if (DeclarationOf(root, className) is { } node)
                {
                    classNode = node;
                    return true;
                }
            }

            // Not in a file of its name: a record, struct or interface declared in another type's
            // file (OrderLine in Order.cs) is listed by show properties, and was "not found" here.
            foreach (var other in ClassFiles.Under(ClassFiles.SearchRoot(workspaceRoot)))
            {
                if (!TryReadCandidate(other, out var text, out var notUtf8))
                    continue;

                if (!text.Contains(className, StringComparison.OrdinalIgnoreCase))
                    continue;

                var otherRoot = CSharpSyntaxTree.ParseText(text).GetRoot();
                if (DeclarationOf(otherRoot, className) is { } node)
                {
                    if (notUtf8 != null)
                        throw notUtf8;

                    file = other;
                    root = otherRoot;
                    classNode = node;
                    return true;
                }
            }

            // A member edit on an enum: it has values, not members.
            if (EnumValueService.MemberEditRefusalFor(workspaceRoot, className) is { } enumRefusal)
            {
                message = enumRefusal;
                return false;
            }

            message = found == null
                ? $"Class '{className}' not found."
                : $"Class '{className}' not found in {Path.GetFileName(found)}.";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// A file looked through for a declaration: its text, decoded strictly when it can be. A file
    /// that is not UTF-8 is still read (leniently), so a search can find the class in it, and
    /// <paramref name="notUtf8"/> says so: the caller refuses an edit of that file rather than
    /// skipping it. False only when the file cannot be read at all.
    /// </summary>
    private static bool TryReadCandidate(string path, out string text, out Validation.NotUtf8Exception? notUtf8)
    {
        notUtf8 = null;
        try
        {
            text = Validation.SourceFileText.Load(path);
            return true;
        }
        catch (Validation.NotUtf8Exception ex)
        {
            notUtf8 = ex;
            text = File.ReadAllText(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            text = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// The class, interface, record or struct called <paramref name="name"/> in
    /// <paramref name="root"/>: the exact spelling before another case, a top-level one before a
    /// nested one.
    /// </summary>
    private static TypeDeclarationSyntax? DeclarationOf(SyntaxNode root, string name) =>
        root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Where(t => t.Identifier.Text.Equals(name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.Identifier.Text.Equals(name, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(t => t.Parent is TypeDeclarationSyntax ? 1 : 0)
            .FirstOrDefault();

    internal static bool TryWrite(string file, SyntaxNode root, string success, out string message)
    {
        try
        {
            Validation.SourceFileText.Rewrite(file, root.ToFullString());
            message = success;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = ex.Message;
            return false;
        }
    }
}

/// <summary>
/// One declaration of a class or an interface: the file, its parsed root, and the type node in it.
/// </summary>
internal sealed record ClassPart(string File, SyntaxNode Root, TypeDeclarationSyntax Node);
