using System.Text;
using System.Text.RegularExpressions;

namespace CodeGenerator.BuildFix;

/// <summary>
/// The words the user reads about fixing build errors. Pure, so both screens say the same thing.
/// Every line is plain ASCII, at most <see cref="Width"/> characters, and names files relative to the
/// project: the headline never claims more than <see cref="FixOutcome.Green"/> proves.
/// </summary>
internal static partial class BuildFixReport
{
    internal const int MaxShown = 10;

    internal const int Width = 78;

    internal const int DefaultIndex = 0;

    /// <summary>Where the originals go: see <see cref="FixSession"/> (folder, then one per round).</summary>
    internal const string BackupLocation = ".codegen\\fix-backups";

    /// <summary>The map in each backup folder: which .bak is which file.</summary>
    internal const string BackupMapName = "files.txt";

    /// <summary>Said when the fix stopped without a build to trust: the files may differ from the last build.</summary>
    internal const string NotRechecked = "The build was not re-checked after the failure.";

    /// <summary>Said instead of an offer when the build failed only because the app holds its own files.</summary>
    internal const string LockedOutput =
        "The app is still running, so the build could not replace its files. Stop the app, then build again.";

    /// <summary>Said instead of an offer when no error is in a C# file of the app that a fix may edit.</summary>
    internal const string NothingToFix =
        "None of the errors is in a C# file of the app, so no fix is offered.";

    /// <summary>
    /// Why no fix is offered for these errors, or null when one is (some error is fixable) or there
    /// is nothing to say (no errors could be read).
    /// </summary>
    internal static string? NoFixReason(IReadOnlyList<BuildDiagnostic> diagnostics, string projectPath)
    {
        if (diagnostics.Count == 0 || BuildDiagnostics.Fixable(diagnostics, projectPath) > 0)
            return null;

        return BuildDiagnostics.OutputLocked(diagnostics) ? LockedOutput : NothingToFix;
    }

    internal static IReadOnlyList<string> Options { get; } = ["Yes, fix them", "No, leave them"];

    internal static string Title(int errors)
        => $"The build failed with {errors} {(errors == 1 ? "error" : "errors")}. Fix them?";

    internal static bool Accepted(int? choice) => choice == 0;

    public static IReadOnlyList<string> Lines(FixOutcome outcome, string projectPath)
    {
        var stuck = outcome.Edits.Count(e => e.RestoreFailed);
        var applied = outcome.Edits.Where(e => !e.Reverted && !e.RestoreFailed).ToList();
        var undone = outcome.Edits.Count(e => e.Reverted);
        var left = outcome.Remaining.Count;
        var lines = new List<string>();

        if (outcome.Green)
        {
            lines.Add(applied.Count > 0
                ? $"The build now succeeds with {Count(applied.Count, "edit")} kept."
                : outcome.Edits.Count == 0
                    ? "The build succeeds. No edits were needed."
                    : stuck > 0
                        ? "The build succeeds."
                        : $"The build succeeds. No edits were kept: all {Count(undone, "edit")} made {(undone == 1 ? "was" : "were")} undone.");
        }
        else
        {
            lines.Add(outcome.Edits.Count == 0
                ? "Nothing could be fixed."
                : applied.Count > 0
                    ? $"Partly fixed: {Count(applied.Count, "edit")} kept."
                    : stuck > 0
                        ? "Nothing was fixed."
                        : $"Nothing was kept: all {Count(undone, "edit")} made {(undone == 1 ? "was" : "were")} undone.");
            lines.Add(outcome.BuildChecked
                ? $"The build still fails: {Errors(left)}."
                : NotRechecked);
        }

        if (stuck > 0)
            lines.Add($"  {Count(stuck, "edit")} could not be undone; check {(stuck == 1 ? "it" : "them")} by hand.");

        foreach (var edit in applied)
            AddWrapped(lines, EditedLine(edit, projectPath), projectPath);

        if (undone > 0 && applied.Count > 0)
            lines.Add($"  {Count(undone, "other edit")} {(undone == 1 ? "was" : "were")} undone.");

        if (!outcome.Green)
        {
            foreach (var d in outcome.Remaining.Take(MaxShown))
            {
                var where = d.File.Length == 0 ? string.Empty : $"{Display(d.File, projectPath)}({d.Line},{d.Column}): ";
                AddWrapped(lines, $"  {where}{d.Code}: {d.Message}", projectPath);
            }

            if (left > MaxShown)
                lines.Add($"  ... and {left - MaxShown} more");
        }

        foreach (var note in outcome.Notes)
            AddWrapped(lines, "  " + note, projectPath);

        if (outcome.Edits.Count > 0)
        {
            lines.Add($"  The original of each edited file is kept under {BackupLocation}");
            // FixSession makes a new folder per run, so after a second run the newest folder holds
            // files the first run had already edited: the true original is in the oldest.
            lines.Add($"  in one folder per fix run, named by date and time; {BackupMapName} names each.");
            lines.Add("  A file's true original is in the OLDEST folder that holds it, in its");
            lines.Add("  earliest round (r1 before r2 before r3).");
        }

        return lines;
    }

    private const int SnippetMax = 40;

    private static string EditedLine(FixEdit edit, string projectPath)
    {
        var where = Display(edit.File, projectPath);

        if (edit.Change is not { } c)
            return $"  Edited {where}: {edit.By}";

        var more = c.Lines > 1 ? $" (+{c.Lines - 1} more {(c.Lines == 2 ? "line" : "lines")})" : string.Empty;

        return $"  Edited {where} (line {c.Line}): \"{Snippet(c.Before, projectPath)}\" -> \"{Snippet(c.After, projectPath)}\"{more}";
    }

    /// <summary>One line of code, cleaned, with runs of blanks folded, cut to <see cref="SnippetMax"/> characters.</summary>
    private static string Snippet(string text, string projectPath)
    {
        var one = Regex.Replace(Clean(text, projectPath), @"\s+", " ").Trim();

        return one.Length <= SnippetMax ? one : one[..(SnippetMax - 3)] + "...";
    }

    private static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? string.Empty : "s")}";

    private static string Errors(int n)
        => n == 0 ? "its errors could not be read" : $"{n} {(n == 1 ? "error remains" : "errors remain")}";

    /// <summary>The path relative to the project; the bare file name when it is not inside it.</summary>
    private static string Display(string file, string projectPath)
    {
        try
        {
            var root = Path.GetFullPath(projectPath).TrimEnd('\\', '/');

            if (!Path.IsPathRooted(file))
                return file.Split('\\', '/').Contains("..") ? Path.GetFileName(file) : file;

            var full = Path.GetFullPath(file);

            return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? full[(root.Length + 1)..]
                : Path.GetFileName(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Path.GetFileName(file);
        }
    }

    // A path segment may hold spaces in a folder name (C:\Users\Jo Smith\...), never in the last one.
    private const string Seg = @"[^\\/\s'""<>|*?:]+";
    private const string DirSeg = Seg + @"(?: " + Seg + @")*";

    [GeneratedRegex(@"(?<!\w)[A-Za-z]:[\\/](?![\\/])(?:" + DirSeg + @"[\\/])*(?:" + Seg + ")?")]
    private static partial Regex DrivePath { get; }

    [GeneratedRegex(@"\\\\" + DirSeg + @"(?:\\(?:" + DirSeg + @"\\)*" + Seg + ")?")]
    private static partial Regex UncPath { get; }

    [GeneratedRegex(@"(?<![\w.:/\\])/(?:" + Seg + @"/)+(?:" + Seg + ")?")]
    private static partial Regex RootedPath { get; }

    /// <summary>
    /// Plain text only: no project folder, no other absolute path (reduced to its file name), and no
    /// control or non-ASCII character, so a line cannot carry a path or break the screen.
    /// </summary>
    internal static string Clean(string text, string projectPath)
    {
        // Strip the project root from the raw text first: the root pattern keeps the real
        // characters, so a non-ASCII folder name must not be turned into '?' before it matches.
        text = StripRoot(text, projectPath);
        text = Plain(text);

        return RootedPath.Replace(UncPath.Replace(DrivePath.Replace(text, LastSegment), LastSegment), LastSegment);
    }

    private static string StripRoot(string text, string projectPath)
    {
        try
        {
            var root = Path.GetFullPath(projectPath).TrimEnd('\\', '/');
            var pattern = string.Join(
                @"[\\/]+", root.Split('\\', '/').Select(Regex.Escape)) + @"[\\/]";

            return Regex.Replace(text, pattern, string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return text;
        }
    }

    private static string LastSegment(Match m)
        => m.Value.TrimEnd('\\', '/').Split('\\', '/')[^1];

    private static string Plain(string text)
    {
        var sb = new StringBuilder(text.Length);

        foreach (var c in text)
        {
            sb.Append(c switch
            {
                '\u2018' or '\u2019' or '\u201A' => "'",
                '\u201C' or '\u201D' or '\u201E' => "\"",
                '\u2013' or '\u2014' or '\u2212' => "-",
                '\u2026' => "...",
                '\u00A0' => " ",
                < ' ' or '\u007F' => " ",
                > '~' => "?",
                _ => c.ToString(),
            });
        }

        return sb.ToString();
    }

    /// <summary>Wraps at <see cref="Width"/> on spaces; a continuation is indented four more than its first line.</summary>
    private static void AddWrapped(List<string> lines, string text, string projectPath)
    {
        text = Clean(text, projectPath);

        var indent = text.Length - text.TrimStart().Length;
        var current = new string(' ', indent);
        var hasWord = false;

        foreach (var word in text.TrimStart().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var rest = word;

            while (rest.Length > 0)
            {
                var room = Width - current.Length - (hasWord ? 1 : 0);

                if (rest.Length <= room)
                {
                    current += (hasWord ? " " : string.Empty) + rest;
                    hasWord = true;
                    rest = string.Empty;
                }
                else if (hasWord)
                {
                    lines.Add(current);
                    current = new string(' ', indent + 4);
                    hasWord = false;
                }
                else
                {
                    // One word longer than a line: cut it.
                    lines.Add(current + rest[..room]);
                    rest = rest[room..];
                    current = new string(' ', indent + 4);
                }
            }
        }

        if (hasWord)
            lines.Add(current);
    }
}
