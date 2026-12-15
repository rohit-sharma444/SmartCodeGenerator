using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Models;
using System.Text.RegularExpressions;

namespace CodeGenerationEngine.Core;

public static class CommandDictionary
{
    public static readonly Dictionary<string, string> Synonyms =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["entity"] = "class",
            ["model"] = "class",
            ["object"] = "class",

            ["function"] = "method",
            ["operation"] = "method",

            ["field"] = "property",
            ["attribute"] = "property",

            ["endpoint"] = "api",

            ["storage"] = "repository",

            ["manager"] = "service"
        };

    /// <summary>
    /// Normalizes the input text by replacing synonyms with their canonical forms.
    /// </summary>
    /// <param name="text"></param>
    /// <returns></returns>
    public static string Normalize(string text)
    {
        foreach (var pair in Synonyms)
        {
            text = Regex.Replace(text,
                $@"\b{Regex.Escape(pair.Key)}\b",
                pair.Value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        return text;
    }

    /// <summary>
    /// Every help entry, in the order help shows them. A view over
    /// <see cref="CommandRegistry.HelpEntries"/>: help text lives beside its command in
    /// CodeGenerationEngine/Commands, and host commands in HostCommands.cs.
    /// </summary>
    public static IReadOnlyList<CommandInfo> Commands => CommandRegistry.HelpEntries;

    /// <summary>Every category in the catalog, once each, in a stable order.</summary>
    public static IReadOnlyList<string> Categories { get; } =
        Commands.Select(c => c.Category)
            .Distinct()
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();

    /// <summary>One row of the overview's opening list: a catalog command and a one-line gloss.</summary>
    /// <param name="Command">Must match a <see cref="CommandInfo.Command"/> exactly.</param>
    /// <param name="Summary">Short enough that the row does not wrap on an 80-column console.</param>
    public sealed record StarterCommand(string Command, string Summary);

    /// <summary>
    /// The handful of commands the overview leads with.
    /// </summary>
    /// <remarks>
    /// Hand-picked rather than derived: ranking the catalog by anything measurable just produces
    /// alphabetical noise, and what a new user needs first is a judgement. Each entry names a real
    /// catalog row and a test asserts as much — a curated list is exactly the sort of thing that
    /// rots into advertising a renamed command.
    /// <para>
    /// The summaries are written here rather than taken from <see cref="CommandInfo.Description"/>
    /// because those are reference prose — the one for <c>build app:</c> is over 200 characters,
    /// which wraps into four lines and undoes the point of a one-screen overview.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<StarterCommand> Starters { get; } =
    [
        new("build app: <description>", "describe a system, get an app"),
        new("build app", "guided, or from data you have"),
        new("create class <class name> with properties", "add a class"),
        new("use project", "switch the active project"),
        new("validate project", "compile it, report real errors"),
    ];

    /// <summary>
    /// What the tool does without being asked, which no command table can show.
    /// </summary>
    /// <remarks>
    /// Here rather than written out in each renderer, for the reason the command list itself is:
    /// help, the command reference and the manual appendix are three renderings of one catalog,
    /// and the manual's appendix has already drifted once from being maintained separately.
    /// <para>
    /// Two lines, because <see cref="GetOverview"/> is a one-screen answer and a third would be
    /// paid for out of the categories below it. The detail lives in the manual.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<StarterCommand> Unprompted { get; } =
    [
        // Both summaries fit an eighty-column console after the indent and the command column,
        // which leaves 56 characters. A test pins that; the first draft ran to 161 and wrapped.
        new("relationships", "offered after most commands, not class creation"),
        new("show relationships", "draws what is related to what, as boxes and arrows"),
    ];

    /// <summary>The heading those two sit under, in all three renderings.</summary>
    private const string UnpromptedHeading = "Set for you";

    /// <summary>
    /// The width every help rendering is written to.
    /// </summary>
    /// <remarks>
    /// Eighty, because that is the narrowest console anyone still uses and a line longer than the
    /// window is re-wrapped by the terminal at whatever column it runs out of — which is how the
    /// catalog came to be printed as ragged two-line entries with the second line starting
    /// mid-sentence under the left margin.
    /// </remarks>
    private const int ConsoleWidth = 80;

    /// <summary>
    /// One catalog entry: the command, then what it does, then how it is typed.
    /// </summary>
    /// <remarks>
    /// The command gets a line of its own rather than a column. Entries here run to 45 characters
    /// (<c>create class &lt;class name&gt; with properties</c>), which leaves a column layout
    /// about thirty for the description — so every description overflowed, and the overflow is
    /// what made the output look broken. Stacked and indented, nothing wraps and the commands
    /// still make a single scannable edge.
    /// </remarks>
    private static IEnumerable<string> Entry(CommandInfo command)
    {
        yield return "  " + command.Command;

        foreach (var line in Wrap(command.Description, ConsoleWidth - 6))
            yield return "      " + line;

        // One line, never wrapped. An example is meant to be copied and typed back, and one
        // folded across two lines is one the reader has to reassemble by hand. The catalog keeps
        // them short enough to fit instead, which a test pins.
        yield return "      e.g. " + command.Example;
        yield return string.Empty;
    }

    /// <summary>A heading and the rule under it, sized to the heading rather than the screen.</summary>
    /// <remarks>
    /// A rule of eighty dashes under a five-letter word is the heaviest thing in the output and
    /// draws the eye to a separator rather than to the heading it belongs to.
    /// </remarks>
    private static IEnumerable<string> Heading(string text)
    {
        yield return text.ToUpperInvariant();
        yield return new string('-', Math.Max(text.Length, 12));
        yield return string.Empty;
    }

    /// <summary>
    /// Breaks text on whitespace so no line passes <paramref name="width"/>.
    /// </summary>
    /// <remarks>
    /// A word longer than the width is left alone rather than cut: it will be a command name or a
    /// path, and a broken one is worse than a long line.
    /// </remarks>
    private static List<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        var line = new System.Text.StringBuilder();

        foreach (var word in (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                lines.Add(line.ToString());
                line.Clear();
            }

            if (line.Length > 0)
                line.Append(' ');

            line.Append(word);
        }

        if (line.Length > 0)
            lines.Add(line.ToString());

        return lines.Count == 0 ? [string.Empty] : lines;
    }

    /// <summary>How many categories are listed per line of the overview.</summary>
    private const int CategoriesPerRow = 4;

    /// <summary>
    /// The one-screen answer to <c>help</c>: somewhere to start, then the categories.
    /// </summary>
    /// <remarks>
    /// <see cref="GetHelpText"/> is around 250 lines, which scrolls the prompt — and the command
    /// the banner just told the user to type — off the top of the screen. That is a poor first
    /// answer to "what can this do?", so the full catalog moved behind <c>help all</c>.
    /// </remarks>
    public static string GetOverview()
    {
        var lines = new List<string>
        {
            "Smart Code Generator — commands",
            string.Empty,
            "  Start here",
        };

        // Derived, not a magic 42: a longer starter command would otherwise push its summary
        // out of alignment with the rest.
        var commandWidth = Starters.Max(s => s.Command.Length) + 2;

        foreach (var starter in Starters)
            lines.Add("    " + starter.Command.PadRight(commandWidth) + starter.Summary);

        lines.Add(string.Empty);
        lines.Add("  " + UnpromptedHeading);

        var unpromptedWidth = Unprompted.Max(s => s.Command.Length) + 2;

        foreach (var offer in Unprompted)
            lines.Add("    " + offer.Command.PadRight(unpromptedWidth) + offer.Summary);

        lines.Add(string.Empty);
        lines.Add("  Categories — `help <name>` for one");

        var labels = Categories
            .Select(c => $"{c} ({Commands.Count(x => x.Category == c)})")
            .ToList();

        var width = labels.Max(l => l.Length) + 3;

        for (var i = 0; i < labels.Count; i += CategoriesPerRow)
        {
            var row = labels.Skip(i).Take(CategoriesPerRow)
                .Select(l => l.PadRight(width));

            lines.Add("    " + string.Concat(row).TrimEnd());
        }

        lines.Add(string.Empty);
        lines.Add($"  help all    every command in one list ({Commands.Count})");

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// The commands under <paramref name="topic"/> — a category name, or a command name — or null
    /// if it names neither.
    /// </summary>
    /// <remarks>
    /// Null rather than an empty string or the whole catalog, so the caller can say what was not
    /// understood and list the alternatives. Answering an unrecognized topic with everything is
    /// the failure this whole change is about.
    /// <para>
    /// A command name is accepted as well as a category because <c>help approve</c> is what
    /// someone stuck on one command actually types, and refusing it on the grounds that it is not
    /// a category would be pedantry.
    /// </para>
    /// </remarks>
    public static string? GetTopicHelp(string? topic)
    {
        var wanted = TopicKey(topic);

        if (wanted.Length == 0)
            return null;

        var category = Categories.FirstOrDefault(c => TopicKey(c) == wanted);

        if (category is not null)
            return Render(category, Commands.Where(c => c.Category == category));

        // The overview's "Set for you" heading, which is no category of the command table.
        if (TopicKey(UnpromptedHeading) == wanted)
            return string.Join(Environment.NewLine, UnpromptedSection()).TrimEnd();

        // Prefix, not equality: catalog entries carry their arguments ("approve [target]
        // [sqlite]"), and nobody types those to ask about one.
        var named = Commands
            .Where(c => TopicKey(c.Command).StartsWith(wanted, StringComparison.Ordinal))
            .ToList();

        // Then anywhere in the command: "business validation" is in each of add, show and
        // remove business validation, and none of them starts with it. Not for a short topic,
        // which would be found inside nearly every command.
        if (named.Count == 0 && wanted.Length >= 4)
            named = [.. Commands.Where(c => TopicKey(c.Command).Contains(wanted, StringComparison.Ordinal))];

        return named.Count == 0 ? null : Render(topic!.Trim(), named);
    }

    /// <summary>Case- and space-insensitive, so "Build App", "build app" and "buildapp" are one
    /// topic.</summary>
    private static string TopicKey(string? text)
        => new((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c))
            .Select(char.ToLowerInvariant).ToArray());

    private static string Render(string heading, IEnumerable<CommandInfo> commands)
    {
        var lines = new List<string>();

        lines.AddRange(Heading(heading));

        foreach (var command in commands.OrderBy(c => c.Command, StringComparer.Ordinal))
            lines.AddRange(Entry(command));

        return string.Join(Environment.NewLine, lines).TrimEnd();
    }

    /// <summary>
    /// The "Set for you" section as <c>help all</c> and <c>help set for you</c> print it.
    /// </summary>
    private static List<string> UnpromptedSection()
    {
        var lines = new List<string>();
        lines.AddRange(Heading(UnpromptedHeading));

        foreach (var offer in Unprompted)
        {
            lines.Add("  " + offer.Command);

            foreach (var line in Wrap(offer.Summary, ConsoleWidth - 6))
                lines.Add("      " + line);

            lines.Add(string.Empty);
        }

        // Said here and not in the overview, which has no room for it: a scripted run is never
        // asked anything, and someone whose pipeline never shows the offer needs to know that is
        // deliberate rather than broken.
        foreach (var line in Wrap(
                     "A piped or scripted run is never asked: with nobody at the keyboard there "
                     + "is nobody to answer, so the offer does not appear at all.",
                     ConsoleWidth - 2))
        {
            lines.Add("  " + line);
        }

        lines.Add(string.Empty);
        return lines;
    }

    /// <summary>
    /// Every command, grouped by category. What <c>help all</c> prints.
    /// </summary>
    /// <remarks>
    /// Bare <c>help</c> shows <see cref="GetOverview"/> instead. This stayed exactly as it was so
    /// that the guarantee worth keeping — that every catalog entry is reachable from one screen of
    /// output — still has something to be asserted against.
    /// </remarks>
    public static string GetHelpText()
    {
        var lines = new List<string>
        {
            "Smart Code Generator — every command",
            string.Empty
        };

        lines.AddRange(UnpromptedSection());

        foreach (var group in Commands
                     .OrderBy(c => c.Category)
                     .GroupBy(c => c.Category))
        {
            lines.AddRange(Heading($"{group.Key} ({group.Count()})"));

            foreach (var command in group.OrderBy(c => c.Command))
                lines.AddRange(Entry(command));
        }

        return string.Join(Environment.NewLine, lines).TrimEnd();
    }

    /// <summary>
    /// Renders the command catalog as a Markdown document, grouped by category.
    /// This is the single source of truth for <c>docs/commands.md</c>; a test asserts
    /// the committed file matches (regenerate with <c>UPDATE_COMMAND_DOCS=1</c>).
    /// Uses LF line endings so the output is stable across platforms.
    /// </summary>
    public static string GetMarkdownReference()
    {
        var lines = new List<string>
        {
            "# Command Reference",
            string.Empty,
            "<!-- Generated from CommandDictionary.GetMarkdownReference(). Do not edit by hand.",
            "     Regenerate: `UPDATE_COMMAND_DOCS=1 dotnet test CodeGenerator.Tests`. -->",
            string.Empty
        };

        foreach (var group in Commands
                     .OrderBy(c => c.Category)
                     .GroupBy(c => c.Category))
        {
            lines.Add($"## {group.Key}");
            lines.Add(string.Empty);
            lines.Add("| Command | Description | Example |");
            lines.Add("| --- | --- | --- |");

            foreach (var command in group.OrderBy(c => c.Command))
                lines.Add(
                    $"| `{Cell(command.Command)}` | {Cell(command.Description)} "
                    + $"| `{Cell(command.Example)}` |");

            lines.Add(string.Empty);
        }

        // Not every behaviour is a command. The relationship offer is raised by the tool itself
        // after a command finishes, so it has no row in any table above and would otherwise be
        // invisible to anyone reading only this file. Rendered from the same two entries `help`
        // shows, so the two cannot drift.
        lines.Add($"## {UnpromptedHeading}");
        lines.Add(string.Empty);

        foreach (var offer in Unprompted)
            lines.Add($"- `{Cell(offer.Command)}` — {Cell(offer.Summary)}");

        lines.Add(string.Empty);
        lines.Add(
            "A piped or scripted run is never asked. See \"Relationships between classes\" in "
            + "the user manual for what a relationship is and what each answer writes.");
        lines.Add(string.Empty);

        return string.Join("\n", lines) + "\n";
    }

    /// <summary>
    /// The same catalog as HTML, for the user manual's command-reference appendix.
    /// </summary>
    /// <remarks>
    /// The appendix was maintained by hand and fell behind: it offered four window layouts after a
    /// fifth became the default, and listed the optional-layer options without <c>nologin</c>. Two
    /// copies of one catalog is one copy too many, so it is generated from the same list
    /// <see cref="GetMarkdownReference"/> uses, in the same order, and a test keeps the committed
    /// HTML in step.
    /// <para>
    /// Only the tables. The chapter heading and its introduction are prose and stay in the source
    /// document, between the markers the test looks for.
    /// </para>
    /// </remarks>
    public static string GetHtmlReference()
    {
        var lines = new List<string>();

        foreach (var group in Commands
                     .OrderBy(c => c.Category)
                     .GroupBy(c => c.Category))
        {
            lines.Add($"<h3>{Html(group.Key)}</h3>");
            lines.Add("<table>");
            lines.Add("<tr><th>Command</th><th>Description</th><th>Example</th></tr>");

            foreach (var command in group.OrderBy(c => c.Command))
                lines.Add(
                    $"<tr><td><code>{Html(command.Command)}</code></td>"
                    + $"<td>{Html(command.Description)}</td>"
                    + $"<td><code>{Html(command.Example)}</code></td></tr>");

            lines.Add("</table>");
        }

        return string.Join("\n", lines) + "\n";
    }

    /// <summary>Escapes a value for an HTML table cell.
    ///
    /// Every command that documents an argument carries angle brackets, and Word's HTML
    /// converter reads <c>&lt;class name&gt;</c> as a tag and drops it — the text simply is
    /// not in the .docx, with nothing in the conversion log to say so.</summary>
    private static string Html(string value)
        => value.Replace("&", "&amp;", StringComparison.Ordinal)
                .Replace("<", "&lt;", StringComparison.Ordinal)
                .Replace(">", "&gt;", StringComparison.Ordinal)
                .Replace("\"", "&quot;", StringComparison.Ordinal)
                .Replace("'", "&#x27;", StringComparison.Ordinal);

    /// <summary>Escapes a value for a Markdown table cell.
    ///
    /// A bare <c>|</c> ends the cell, so a command documenting alternatives —
    /// <c>ai mode &lt;retrieval|generative|hybrid&gt;</c> — silently renders as five
    /// columns and breaks the whole row. Backticks do not protect it; the escape is
    /// still required inside a code span.</summary>
    private static string Cell(string value) => value.Replace("|", @"\|");
}