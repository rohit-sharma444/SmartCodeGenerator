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
