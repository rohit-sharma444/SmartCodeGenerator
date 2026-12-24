using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGenerationEngine.Core;

/// <summary>
/// The <c>.cs</c> files under a workspace that count as its classes.
/// </summary>
/// <remarks>
/// One definition, because there were three. Build output is skipped, or a stale copy under
/// <c>obj</c> wins the race against the source and the reader is shown yesterday's members;
/// <c>DeletedClasses</c> is skipped because <c>ProjectManager.ClassNamesIn</c> skips it too, so a
/// name that lives only in there is never asked about — while a live class with a backup of an
/// older namesake beside it was resolving to the backup, that folder sorting before nearly every
/// folder a project has.
/// </remarks>
public static class ClassFiles
{
    public static IReadOnlyList<string> Under(string searchRoot)
    {
        if (string.IsNullOrWhiteSpace(searchRoot) || !Directory.Exists(searchRoot))
            return [];

        return
        [
            .. Directory
                .GetFiles(searchRoot, "*.cs", SearchOption.AllDirectories)
                .Where(f =>
                    !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                    && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                    && !f.Contains("DeletedClasses", StringComparison.OrdinalIgnoreCase))
        ];
    }

    /// <summary>
    /// The file under <paramref name="searchRoot"/> that declares a type called
    /// <paramref name="typeName"/> - a class, record, struct, interface or enum, not nested in
    /// another type - or null.
    /// </summary>
    /// <remarks>
    /// By declaration, not by file name: <c>create class OrderLine</c> made a second OrderLine
    /// beside the record declared in Order.cs, and <c>create class IAuditable</c> a second
    /// IAuditable beside the interface in EntityBase.cs.
    /// Deliberately by declaration and not by file name: it answers "is this name taken" for a
    /// type about to be created, not "which file did the user mean".
    /// </remarks>
    public static string? DeclaringFile(string searchRoot, string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
            return null;

        return Under(searchRoot).FirstOrDefault(f => TypesIn(f, typeName)
            .Any(t => t.Name.Equals(typeName, StringComparison.Ordinal)));
    }

    /// <summary>A type a file declares, not nested in another type.</summary>
    internal sealed record DeclaredType(string Name, string Namespace, bool Partial);

    private sealed record Parsed(DateTime Written, long Length, IReadOnlyList<DeclaredType> Types);

    // By path, and read again when the file's time or size differs: the chat tree asks for every
    // file of a project each time it is drawn.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Parsed> ParsedFiles =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The types <paramref name="file"/> declares, not nested in another type; none when it
    /// cannot be read, or when <paramref name="mentioning"/> is given and is not in its text.</summary>
    internal static IReadOnlyList<DeclaredType> TypesIn(string file, string? mentioning = null)
    {
        try
        {
            var info = new FileInfo(file);
            if (ParsedFiles.TryGetValue(info.FullName, out var known)
                && known.Written == info.LastWriteTimeUtc && known.Length == info.Length)
                return known.Types;

            var text = File.ReadAllText(file);
            if (mentioning != null && !text.Contains(mentioning, StringComparison.OrdinalIgnoreCase))
                return [];

            IReadOnlyList<DeclaredType> types =
            [
                .. CSharpSyntaxTree.ParseText(text).GetRoot()
                    .DescendantNodes(n => n is not BaseTypeDeclarationSyntax)
                    .OfType<BaseTypeDeclarationSyntax>()
                    .Where(t => t.Identifier.Text.Length > 0)
                    .Select(t => new DeclaredType(
                        t.Identifier.Text,
                        string.Join(".", t.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString())),
                        t.Modifiers.Any(SyntaxKind.PartialKeyword)))
            ];
            ParsedFiles[info.FullName] = new Parsed(info.LastWriteTimeUtc, info.Length, types);
            return types;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The name of the type <paramref name="file"/> declares as <paramref name="typed"/>, in
    /// its own casing, or null.</summary>
    public static string? DeclaredName(string file, string typed) =>
        TypesIn(file).Select(t => t.Name)
            .Where(n => n.Equals(typed, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Equals(typed, StringComparison.Ordinal) ? 0 : 1)
            .FirstOrDefault();

    /// <summary>The names <paramref name="file"/> is listed by: the types it declares, or its own
    /// name when it declares none (Program.cs).</summary>
    internal static IEnumerable<string> NamesIn(string file)
    {
        var types = TypesIn(file);
        return types.Count > 0 ? types.Select(t => t.Name) : [Path.GetFileNameWithoutExtension(file)];
    }

    /// <summary>
    /// The files of <paramref name="className"/>, in any case: those named after it, or, when none
    /// is, those that declare it. The parts of one partial class count as one file, the first.
    /// </summary>
    /// <remarks>
    /// Only the file name was looked at, so Person declared in People.cs was "not found" for show,
    /// rename, delete and validation, while add method and rename property did find it.
    /// </remarks>
    private static List<string> FilesOf(string searchRoot, string className)
    {
        var all = Under(searchRoot);
        var named = all
            .Where(f => Path.GetFileNameWithoutExtension(f).Equals(className, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (named.Count > 0)
            return named;

        var declaring = all
            .SelectMany(f => TypesIn(f, className)
                .Where(t => t.Name.Equals(className, StringComparison.OrdinalIgnoreCase))
                .Select(t => (File: f, Type: t)))
            .ToList();

        // Two types whose names differ only in case: the one typed exactly.
        if (declaring.Any(d => d.Type.Name.Equals(className, StringComparison.Ordinal)))
            declaring.RemoveAll(d => !d.Type.Name.Equals(className, StringComparison.Ordinal));

        var files = declaring.Select(d => d.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var oneClass = declaring.All(d => d.Type.Partial)
            && declaring.Select(d => d.Type.Namespace).Distinct(StringComparer.Ordinal).Count() == 1;

        return oneClass ? [files[0]] : files;
    }

    /// <summary>The file a class lives in, or null: the file named after it, which is the convention
    /// the whole tool works on, or else the file that declares it.</summary>
    /// <remarks>First match under any root the caller names, with no ambiguity refusal: for callers
    /// that already chose one project folder (the chat tree, restore). A command that reads or edits
    /// a class the user named goes through <see cref="TryFind(string, string, out string?, out string)"/>.</remarks>
    public static string? FileOf(string searchRoot, string className) =>
        string.IsNullOrWhiteSpace(className) ? null : FilesOf(searchRoot, className).FirstOrDefault();

    /// <summary>
    /// Where an edit command looks for a class: the selected project's folder when a project is
    /// selected inside <paramref name="workspaceRoot"/>, otherwise the whole workspace.
    /// </summary>
    /// <remarks>
    /// The edit commands searched the whole workspace and took the first file of the name, so with
    /// Alpha and Beta both holding a Customer and Beta selected, <c>add property</c>, <c>rename
    /// class</c> and <c>remove property</c> changed Alpha's, and <c>delete class</c> deleted both.
    /// </remarks>
    public static string SearchRoot(string workspaceRoot)
    {
        var project = ProjectManager.CurrentProject?.ProjectPath;
        if (!string.IsNullOrWhiteSpace(project) && Path.IsPathFullyQualified(project)
            && Directory.Exists(project) && Helper.PathHelper.IsWithin(project, workspaceRoot))
            return project;

        return workspaceRoot;
    }

    /// <summary>
    /// The one file of <paramref name="className"/> under <see cref="SearchRoot"/>, or null when
    /// there is none. False, with a message naming them, when more than one file has the name:
    /// which one was meant cannot be told, so nothing is to be changed.
    /// </summary>
    public static bool TryFind(string workspaceRoot, string className, out string? file, out string message) =>
        TryFind(workspaceRoot, className, " Nothing was changed.", out file, out message);

    /// <summary>
    /// <see cref="TryFind(string, string, out string?, out string)"/> for a command that only reads
    /// (list properties, list methods, show class, analyze class, show validation): the same file
    /// the edit commands would change, and the same refusal of a name two files share.
    /// </summary>
    /// <remarks>
    /// Each read command had its own search - the whole workspace, the workspace root, or the
    /// folder above the selected project - so with Alpha and Beta both holding a Customer and Beta
    /// selected, they showed Alpha's while the edits changed Beta's.
    /// </remarks>
    public static bool TryFindToRead(string workspaceRoot, string className, out string? file, out string message) =>
        TryFind(workspaceRoot, className, string.Empty, out file, out message);

    private static bool TryFind(
        string workspaceRoot, string className, string refused, out string? file, out string message)
    {
        file = null;
        message = string.Empty;

        if (string.IsNullOrWhiteSpace(className))
            return true;

        var root = SearchRoot(workspaceRoot);
        var matches = FilesOf(root, className);

        if (matches.Count > 1)
        {
            message = $"{matches.Count} files hold a class called '{className}': "
                + string.Join(", ", matches.Select(f => Path.GetRelativePath(workspaceRoot, f)))
                + "." + refused
                + (ReferenceEquals(root, workspaceRoot) ? " Select the project with 'use project <name>' and try again." : string.Empty);
            return false;
        }

        file = matches.FirstOrDefault();
        return true;
    }
}
