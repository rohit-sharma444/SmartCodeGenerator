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
}
