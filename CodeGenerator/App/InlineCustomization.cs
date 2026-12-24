using AppScaffolding;
using AppScaffolding.Screens;

namespace CodeGenerator.App;

/// <summary>What <see cref="InlineCustomization.Read"/> took off a line.</summary>
/// <param name="Remaining">The rest, for <c>InlineDataSource.Parse</c>.</param>
/// <param name="Customization">The options applied over the starting customization.</param>
/// <param name="Notes">One sentence for each option whose value was ignored.</param>
/// <param name="TitleTyped">Whether the line gave a title. The pattern alone cannot say: a company
/// brings one of its own, and <c>title "{app}"</c> equals the default.</param>
internal sealed record InlineOptions(
    string Remaining, AppCustomization Customization, IReadOnlyList<string> Notes, bool TitleTyped = false);

/// <summary>
/// Lifts the customization options off a `build app` line, leaving the rest for
/// <c>InlineDataSource.Parse</c>.
/// </summary>
/// <remarks>
/// Runs FIRST, and that ordering is not incidental: <c>InlineDataSource.Parse</c> treats
/// everything after `from &lt;format&gt;` as the location, right to the end of the line, because
/// Windows paths contain spaces. Options left on the line would be swallowed by the path.
/// <para>
/// Scanning is right to left and stops at the first token that is not part of a recognized
/// option — the rule <c>InlineDataSource</c> already uses to strip a trailing `normalize`. The
/// known cost is that a description whose final words spell a valid option is misread
/// ("track theme dark"); quoting or reordering avoids it, and
/// <c>InlineCustomizationTests.A_description_ending_in_an_option_is_misread</c> pins the
/// behaviour so it stays a decision rather than a surprise.
/// </para>
/// <para>
/// The same right-to-left scan applies to the data source's location: a QUOTED location is one
/// atomic token (the trailing quote hides any flag-shaped word inside it from the scan), but an
/// UNQUOTED location is not, so its final word can be misread as an option the same way a
/// description can. This is a ruled decision, not an oversight — a `--` separator or a
/// path-detection heuristic was considered and rejected. <b>A location containing spaces must be
/// quoted.</b> <c>InlineCustomizationTests.A_quoted_location_survives_intact</c> and
/// <c>InlineCustomizationTests.An_unquoted_location_ending_in_a_flag_word_is_truncated</c> pin
/// both halves of that rule.
/// </para>
/// <para>
/// A value an option cannot use (<c>theme mauve</c>) is ignored with a note, and the scan goes
/// on. It used to stop there, which put that option and every option to its left into the
/// description while the manual said the value was ignored.
/// </para>
/// </remarks>
internal static class InlineCustomization
{
    /// <summary>Options taking one value.</summary>
    internal static readonly string[] ValueKeys =
    [
        "company", "theme", "accent", "icon", "title", "namespace", "layout", "entry-template",
        "transactions", "masters",
    ];

    /// <summary>Options that are a bare word.</summary>
    internal static readonly string[] Flags =
        ["novalidation", "logging", "noseed", "nologin"];

    /// <summary>
    /// Splits <paramref name="tail"/> into what remains for the data-source parser and the
    /// customization it asked for, applied over <paramref name="start"/> — with a note for every
    /// value that was ignored.
    /// </summary>
    public static InlineOptions Read(string tail, AppCustomization start)
    {
        var text = (tail ?? string.Empty).Trim();
        var customization = start;
        var notes = new List<string>();
        var titleTyped = false;

        while (true)
        {
            var stripped = TryStripLast(text, ref customization, ref titleTyped, notes);

            if (stripped is null)
                break;

            text = stripped;
        }

        // Read right to left, so the notes are reversed back into the order they were typed.
        notes.Reverse();

        return new InlineOptions(text, customization, notes, titleTyped);
    }

    /// <summary>
    /// <see cref="Read"/> without its notes.
    /// </summary>
    public static (string Remaining, AppCustomization Customization) Split(
        string tail, AppCustomization start)
    {
        var read = Read(tail, start);

        return (read.Remaining, read.Customization);
    }

    /// <summary>
    /// Removes one trailing option from <paramref name="text"/>, applying it to
    /// <paramref name="customization"/>. Null when the line no longer ends in one.
    /// </summary>
    private static string? TryStripLast(
        string text, ref AppCustomization customization, ref bool titleTyped, List<string> notes)
    {
        if (text.Length == 0)
            return null;

        var (lastWord, beforeLast) = SplitLastToken(text);

        if (Flags.Contains(lastWord, StringComparer.OrdinalIgnoreCase))
        {
            customization = ApplyFlag(customization, lastWord);
            return beforeLast;
        }

        // A value option is two tokens, and the value may be a quoted phrase, so the value is
        // taken first and the key looked for behind it.
        var (value, beforeValue) = SplitLastToken(text);
        var (key, beforeKey) = SplitLastToken(beforeValue);

        if (!ValueKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
            return null;

        var unquoted = Unquote(value);

        // An empty value (transactions "") is not an option at all, and stops the scan.
        if (unquoted.Length == 0)
            return null;

        var (applied, problem) = ApplyValue(customization, key, unquoted, titleTyped);

        // An unusable value (theme mauve) is ignored and said, and the scan goes on. Stopping here
        // put this option and every one to its left into the description.
        if (applied is null)
            notes.Add($"Ignored {key.ToLowerInvariant()} '{unquoted}': {problem}");
        else
        {
            customization = applied;
            titleTyped |= key.Equals("title", StringComparison.OrdinalIgnoreCase);
        }

        return beforeKey;
    }

    private static AppCustomization ApplyFlag(AppCustomization customization, string flag)
        => flag.ToLowerInvariant() switch
        {
            "novalidation" => customization with { Validation = false },
            "logging" => customization with { Logging = true },
            "noseed" => customization with { SampleSeedData = false },
            "nologin" => customization with { Login = false },
            _ => customization,
        };

    /// <summary>The customization with <paramref name="key"/> set, or null and the reason when
    /// <paramref name="value"/> is not usable for it.</summary>
    private static (AppCustomization? Applied, string? Problem) ApplyValue(
        AppCustomization customization, string key, string value, bool titleTyped)
    {
        switch (key.ToLowerInvariant())
        {
            case "company":
                // Naming a company adopts the company title pattern unless a title was already
                // given. Options are read right to left, so a `title` later on the line has
                // already been applied by the time this runs — hence the check.
                return (customization with
                {
                    Company = value,
                    TitlePattern = !titleTyped && customization.TitlePattern == AppCustomization.AppPlaceholder
                        ? AppCustomization.CompanyTitlePattern
                        : customization.TitlePattern,
                }, null);

            case "transactions":
                return (customization with { Transactions = value }, null);

            case "masters":
                return (customization with { Masters = value }, null);

            case "theme":
                if (string.Equals(value, "light", StringComparison.OrdinalIgnoreCase))
                    return (customization with { Theme = AppTheme.Light }, null);
                if (string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase))
                    return (customization with { Theme = AppTheme.Dark }, null);
                return (null, "the theme is light or dark.");

            case "accent":
                return ThemePalette.IsValidHexColour(value)
                    ? (customization with { Accent = value }, null)
                    : (null, "an accent is a colour written #rrggbb.");

            case "icon":
                return (customization with { IconPath = value }, null);

            case "title":
                return (customization with { TitlePattern = value }, null);

            case "namespace":
                // "none" clears a remembered prefix, ahead of the validity check below: it is the
                // vocabulary the wizard already teaches for clearing a value, and inline would
                // otherwise have no way at all to turn one off from a piped run. `IsValid("none")`
                // is true, so without this ordering it would be accepted as a literal namespace
                // segment instead.
                if (string.Equals(value, "none", StringComparison.OrdinalIgnoreCase))
                    return (customization with { NamespacePrefix = string.Empty }, null);

                // Never taken as given: an invalid namespace does not compile.
                return NamespacePrefix.IsValid(value)
                    ? (customization with { NamespacePrefix = value }, null)
                    : (null, "that is not a C# namespace, so the code would not compile.");

            case "layout":
                return AppLayoutCatalog.TryResolve(value, out var layout)
                    ? (customization with { Layout = layout }, null)
                    : (null, $"the layouts are {AppLayoutCatalog.HelpOptions}.");

            case "entry-template":
                return EntryTemplateCatalog.TryResolve(value, out var entryTemplate)
                    ? (customization with { EntryTemplate = entryTemplate }, null)
                    : (null, $"the entry templates are {EntryTemplateCatalog.HelpOptions}.");

            default:
                return (null, "not an option.");
        }
    }

    /// <summary>
    /// The last token of <paramref name="text"/> and what precedes it. A token is a quoted
    /// phrase when the text ends in a quote, so `company "Codis Ltd"` is two tokens, not three.
    /// A lone quote character is not a closing partner for anything, so it is treated as an
    /// ordinary token rather than searched for an opening match — the search index would go
    /// negative.
    /// </summary>
    private static (string Token, string Before) SplitLastToken(string text)
    {
        var trimmed = text.TrimEnd();

        if (trimmed.Length == 0)
            return (string.Empty, string.Empty);

        if (trimmed.Length >= 2 && trimmed[^1] == '"')
        {
            var open = OpeningQuote(trimmed);

            if (open >= 0)
                return (trimmed[open..], trimmed[..open].TrimEnd());
        }

        var space = trimmed.LastIndexOf(' ');

        return space < 0
            ? (trimmed, string.Empty)
            : (trimmed[(space + 1)..], trimmed[..space].TrimEnd());
    }

    /// <summary>
    /// Where the quoted phrase that ends <paramref name="text"/> opens, or -1.
    /// </summary>
    /// <remarks>
    /// A doubled quote inside the phrase is one literal quote, so <c>"Codis ""Best"" Ltd"</c> is
    /// one token. Without it a value holding a quote had no way onto the line at all, and the
    /// workflow's replay line broke on any company that had one.
    /// </remarks>
    private static int OpeningQuote(string text)
    {
        var i = text.Length - 2;

        while (i >= 0)
        {
            if (text[i] != '"')
            {
                i--;
                continue;
            }

            if (i > 0 && text[i - 1] == '"')
            {
                i -= 2;
                continue;
            }

            return i;
        }

        return -1;
    }

    /// <summary>
    /// Strips the quotes from a fully-quoted token, and turns each doubled quote inside it back
    /// into one. An unmatched OPENING quote (a value like
    /// `"Codis` with no closing partner) is also dropped rather than kept: the alternative of
    /// rejecting the whole value was considered and rejected, because a stray quote character
    /// flowing into a generated title or project file is worse than tolerating an unbalanced
    /// quote the user probably mistyped.
    /// </summary>
    private static string Unquote(string text)
    {
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
            return text[1..^1].Replace("\"\"", "\"");

        return text.Length >= 1 && text[0] == '"' ? text[1..] : text;
    }
}
