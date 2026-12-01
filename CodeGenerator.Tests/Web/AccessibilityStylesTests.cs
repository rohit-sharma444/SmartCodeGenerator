using System.Globalization;
using System.Text.RegularExpressions;

namespace CodeGenerator.Tests.Web;

/// <summary>
/// What the two stylesheets promise to someone who uses the keyboard or reads low-contrast text
/// with difficulty: a focus ring that can be seen, and quiet text that can still be read.
/// </summary>
[TestClass]
public class AccessibilityStylesTests
{
    private static string Stylesheet(string name)
    {
        var css = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "CodeGenerator", "wwwroot", name));

        // Comments first: one holding a brace or a comma would otherwise split a rule.
        return Regex.Replace(css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
    }

    private static List<(List<string> Selectors, string Body)> Rules(string css)
        => Regex.Matches(css, @"([^{}]+)\{([^}]*)\}")
            .Select(m => (Selectors: m.Groups[1].Value.Split(',').Select(x => x.Trim()).ToList(), Body: m.Groups[2].Value))
            .ToList();

    /// <remarks>
    /// The rings were a 3px box-shadow in --accent-wash, 1.17:1 against the white panel: drawn,
    /// and invisible. A solid outline in the accent is what carries focus now.
    /// </remarks>
    [TestMethod]
    [DataRow("workflow.css", "main.workflow :is(a")]
    [DataRow("chat.css", ":is(.chat, .val-page, .tree-menu) :is(a")]
    public void Keyboard_focus_draws_a_solid_ring_in_the_accent(string file, string selectorStart)
    {
        // Joined again: the selector's own :is() lists hold commas.
        var rule = Rules(Stylesheet(file)).Single(
            r => string.Join(", ", r.Selectors).StartsWith(selectorStart, StringComparison.Ordinal));

        StringAssert.Contains(string.Join(", ", rule.Selectors), ":focus-visible");
        Assert.IsTrue(
            Regex.IsMatch(rule.Body, @"outline\s*:\s*2px\s+solid\s+var\(--accent"),
            $"the focus rule in {file} draws no solid accent outline");
    }

    /// <remarks>
    /// The build panel is tabindex="-1" and takes focus by script when a step opens; a ring round
    /// it showed on every page load. Only things Tab reaches get the ring.
    /// </remarks>
    [TestMethod]
    [DataRow("workflow.css", "main.workflow :is(a")]
    [DataRow("chat.css", ":is(.chat, .val-page, .tree-menu) :is(a")]
    public void Script_focused_holders_get_no_ring(string file, string selectorStart)
    {
        var selector = string.Join(", ", Rules(Stylesheet(file)).Single(
            r => string.Join(", ", r.Selectors).StartsWith(selectorStart, StringComparison.Ordinal)).Selectors);

        StringAssert.Contains(selector, """[tabindex]:not([tabindex="-1"])""");
        Assert.IsFalse(Regex.IsMatch(selector, @"\[tabindex\](?!:not)"),
            $"the focus rule in {file} still rings every [tabindex], tabindex=\"-1\" included");
    }

    /// <remarks>
    /// --faint was #8a94a1, 3.07:1 on white and 2.67:1 on the page ground; warm's was 3.18:1. It
    /// carries real words - placeholders, provenance, hints - so it is held to the 4.5:1 that WCAG
    /// AA asks of body text, on every ground a theme paints it on.
    /// </remarks>
    [TestMethod]
    [DataRow(":root")]
    [DataRow(""":root:has(.workflow[data-theme="dark"])""")]
    [DataRow(""":root:has(.workflow[data-theme="contrast"])""")]
    [DataRow(""":root:has(.workflow[data-theme="warm"])""")]
    public void Faint_text_on_the_build_page_is_readable(string theme)
    {
        var tokens = Tokens(Stylesheet("workflow.css"), theme);

        foreach (var ground in new[] { "--surface", "--paper", "--machine" })
        {
            var ratio = Contrast(tokens["--faint"], tokens[ground]);
            Assert.IsGreaterThanOrEqualTo(4.5, ratio, $"{theme}: --faint on {ground} is {ratio:0.00}:1");
        }
    }

    [TestMethod]
    public void Faint_text_on_the_chat_page_is_readable()
    {
        var tokens = Tokens(Stylesheet("chat.css"), ".chat");

        foreach (var ground in new[] { "--panel", "--surface", "--sunken" })
        {
            var ratio = Contrast(tokens["--ink-faint"], tokens[ground]);
            Assert.IsGreaterThanOrEqualTo(4.5, ratio, $"--ink-faint on {ground} is {ratio:0.00}:1");
        }
    }

    /// <summary>
    /// Every text colour on the chat, validation and menu surfaces, against every ground the page
    /// paints it on, in every theme the drop-down offers. Light is the <c>.chat</c> block; the
    /// others are the blocks keyed on <c>.chat[data-theme="..."]</c>.
    /// </summary>
    /// <remarks>
    /// The pairs are the ones the rules draw: body text on the three grounds, the accent as a link
    /// and on its own wash, white-or-black on the accent's buttons, each verdict on its own wash
    /// (the badge) and on the panel (the validation page's results), and code on the sunken
    /// ground its blocks sit on.
    /// </remarks>
    [TestMethod]
    [DataRow("light")]
    [DataRow("dark")]
    [DataRow("contrast")]
    [DataRow("warm")]
    public void Text_on_the_chat_page_is_readable_in_every_theme(string theme)
    {
        ReadablePairs(theme);
    }

    /// <summary>
    /// The pairs a transcript's role-coloured lines and its Nothing found badge are drawn in, read
    /// from their rules rather than restated, in every theme.
    /// </summary>
    /// <remarks>
    /// A rule that sets no background of its own sits on the ground of the rule it refines
    /// (<c>.block-message</c>'s); a change to either rule is a change this test sees.
    /// </remarks>
    [TestMethod]
    [DataRow("light")]
    [DataRow("dark")]
    [DataRow("contrast")]
    [DataRow("warm")]
    public void Role_coloured_lines_and_the_nothing_found_badge_are_readable_in_every_theme(string theme)
    {
        var css = Stylesheet("chat.css");
        var tokens = ChatTheme(theme);

        string? Var(string body, string property)
        {
            var match = Regex.Match(body, @"(?<![-\w])" + property + @"\s*:\s*var\((--[a-z-]+)\)");
            return match.Success ? match.Groups[1].Value : null;
        }

        string Body(string selector)
        {
            var rule = Regex.Match(css, @"(?:^|\})\s*" + Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            Assert.IsTrue(rule.Success, $"no rule for {selector}");
            return rule.Groups[1].Value;
        }

        var baseBody = Body(".block-message");
        var checks = new[]
        {
            (Selector: ".block-message", Base: (string?)null),
            (Selector: ".block-message-success", Base: baseBody),
            (Selector: ".block-message-error", Base: baseBody),
            (Selector: ".block-message-warning", Base: baseBody),
            (Selector: ".block-message-detail", Base: baseBody),
            (Selector: ".turn-nothing-found .turn-verdict", Base: (string?)null),
        };

        foreach (var (selector, inherited) in checks)
        {
            var body = Body(selector);
            var ink = Var(body, "color") ?? (inherited is null ? null : Var(inherited, "color"));
            var ground = Var(body, "background") ?? (inherited is null ? null : Var(inherited, "background"));

            Assert.IsNotNull(ink, $"{selector}: no colour");
            Assert.IsNotNull(ground, $"{selector}: no background");

            var ratio = Contrast(tokens[ink], tokens[ground]);
            Assert.IsGreaterThanOrEqualTo(4.5, ratio, $"{theme}: {selector} draws {ink} on {ground} at {ratio:0.00}:1");
        }
    }

    private static void ReadablePairs(string theme)
    {
        var tokens = ChatTheme(theme);
        var pairs = new List<(string Ink, string Ground)>();

        foreach (var ink in new[] { "--ink", "--ink-soft", "--ink-faint", "--accent" })
            foreach (var ground in new[] { "--panel", "--surface", "--sunken" })
                pairs.Add((ink, ground));

        pairs.AddRange([
            ("--ink", "--accent-soft"), ("--accent", "--accent-soft"), ("--accent-ink", "--accent"),
            ("--done", "--done-soft"), ("--done", "--panel"),
            ("--failed", "--failed-soft"), ("--failed", "--panel"), ("--failed", "--sunken"),
            ("--unsure", "--unsure-soft"), ("--unsure", "--panel"),
        ]);

        foreach (var code in new[] { "--tok-keyword", "--tok-text", "--tok-comment", "--tok-number" })
            pairs.AddRange([(code, "--sunken"), (code, "--panel")]);

        foreach (var (ink, ground) in pairs)
        {
            var ratio = Contrast(tokens[ink], tokens[ground]);
            Assert.IsGreaterThanOrEqualTo(4.5, ratio, $"{theme}: {ink} on {ground} is {ratio:0.00}:1");
        }
    }

    /// <summary>The focus ring is a 2px outline in --accent; it must stand off every ground at
    /// the 3:1 WCAG asks of a control's boundary, in every theme.</summary>
    [TestMethod]
    [DataRow("light")]
    [DataRow("dark")]
    [DataRow("contrast")]
    [DataRow("warm")]
    public void The_focus_ring_on_the_chat_page_is_visible_in_every_theme(string theme)
    {
        var tokens = ChatTheme(theme);

        foreach (var ground in new[] { "--panel", "--surface", "--sunken" })
        {
            var ratio = Contrast(tokens["--accent"], tokens[ground]);
            Assert.IsGreaterThanOrEqualTo(3.0, ratio, $"{theme}: the ring on {ground} is {ratio:0.00}:1");
        }
    }

    /// <summary>A theme block that leaves a colour out paints that colour light: white panels
    /// under light text on the dark page.</summary>
    [TestMethod]
    [DataRow("dark")]
    [DataRow("contrast")]
    [DataRow("warm")]
    public void Every_chat_colour_has_a_value_in_every_theme(string theme)
    {
        var css = Stylesheet("chat.css");
        var light = Regex.Match(css, @"(?:^|\})\s*\.chat\s*\{([^}]*)\}").Groups[1].Value;
        var block = ChatThemeBlock(css, theme);

        foreach (var name in Regex.Matches(light, @"(--[a-z0-9-]+)\s*:\s*(?:#|rgba?\()").Select(m => m.Groups[1].Value))
            Assert.IsTrue(Regex.IsMatch(block, Regex.Escape(name) + @"\s*:"), $"{theme} sets no {name}");

        // The page ground and the relationship page's heading read workflow.css's names.
        foreach (var name in new[] { "--paper", "--accent-wash", "--pending", "color-scheme" })
            Assert.IsTrue(Regex.IsMatch(block, Regex.Escape(name) + @"\s*:"), $"{theme} sets no {name}");
    }

    /// <summary>Each theme block reaches the menu and the two pages outside <c>.chat</c> through
    /// body, and every theme the drop-down offers has one.</summary>
    [TestMethod]
    public void Every_theme_reaches_the_chat_validation_and_relationship_pages()
    {
        var css = Stylesheet("chat.css");

        foreach (var theme in CodeGenerator.Web.Workflow.WorkflowThemes.All
                     .Where(t => t.Key != CodeGenerator.Web.Workflow.WorkflowThemes.Default))
        {
            StringAssert.Contains(css, $$""".chat[data-theme="{{theme.Key}}"],""");
            StringAssert.Contains(css, $$"""body:has(:is(.chat, .val-page, .rel-page)[data-theme="{{theme.Key}}"])""");
        }
    }

    /// <summary>A chat theme's colours: the light <c>.chat</c> block, or the block keyed on
    /// <c>.chat[data-theme="..."]</c>.</summary>
    private static Dictionary<string, string> ChatTheme(string theme)
    {
        if (theme == "light")
            return Tokens(Stylesheet("chat.css"), ".chat");

        return Regex.Matches(ChatThemeBlock(Stylesheet("chat.css"), theme), @"(--[a-z-]+)\s*:\s*(#[0-9a-fA-F]{6})\s*;")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
    }

    private static string ChatThemeBlock(string css, string theme)
    {
        var block = Regex.Match(css,
            @"(?:^|\})\s*" + Regex.Escape($".chat[data-theme=\"{theme}\"]") + @"\s*,[^{]*\{([^}]*)\}");
        Assert.IsTrue(block.Success, $"no chat block for {theme}");

        return block.Groups[1].Value;
    }

    /// <summary>The first block with exactly this selector, as name to hex colour.</summary>
    private static Dictionary<string, string> Tokens(string css, string selector)
    {
        var block = Regex.Match(css, @"(?:^|\})\s*" + Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        Assert.IsTrue(block.Success, $"no {selector} block");

        return Regex.Matches(block.Groups[1].Value, @"(--[a-z-]+)\s*:\s*(#[0-9a-fA-F]{6})\s*;")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
    }

    /// <summary>The WCAG 2 contrast ratio of two #rrggbb colours.</summary>
    private static double Contrast(string a, string b)
    {
        static double Luminance(string hex)
        {
            double Channel(int at)
            {
                var v = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
        }

        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}
