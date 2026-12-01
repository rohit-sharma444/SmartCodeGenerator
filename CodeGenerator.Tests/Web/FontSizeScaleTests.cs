using System.Text.RegularExpressions;

namespace CodeGenerator.Tests.Web;

/// <summary>
/// Each stylesheet sizes its text from one small scale of named steps. Before the scale, the two
/// files held 49 different sizes, many 0.01 apart for no reason, and some text came out at 9px.
/// </summary>
[TestClass]
public class FontSizeScaleTests
{
    /// <summary>The sizes that are deliberately not a step, by file, selector and value.</summary>
    private static readonly (string File, string Selector, string Value, string Why)[] OneOffs =
    [
        ("workflow.css", ".stage-node.active .stage-mark", "0",
            "hides the glyph the markup writes, so the step's number can show instead"),
        ("workflow.css", ".stage-node.pending .stage-mark::before, .stage-node.active .stage-mark::before", "0.7rem",
            "its parent is font-size 0 on the open step, so no em step can reach it"),
    ];

    private static string Stylesheet(string name)
    {
        var css = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "CodeGenerator", "wwwroot", name));

        // Comments first: one holding a brace would otherwise split a rule.
        return Regex.Replace(css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
    }

    /// <summary>
    /// Every font-size declaration, with the selector of the rule it is in. The last declaration
    /// in a rule may have no semicolon. Sizes inside a <c>font:</c> shorthand are not read: the
    /// page bases (15px, the 13px code face) live there on purpose.
    /// </summary>
    private static List<(string Selector, string Value)> FontSizes(string css)
        => Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")
            .SelectMany(rule => Regex.Matches(rule.Groups[2].Value, @"(?<![-\w])font-size\s*:\s*([^;]+?)\s*(?:;|$)")
                .Select(d => (
                    Selector: Regex.Replace(rule.Groups[1].Value.Trim(), @"\s+", " "),
                    Value: d.Groups[1].Value.Trim())))
            .ToList();

    [TestMethod]
    [DataRow("workflow.css")]
    [DataRow("chat.css")]
    public void Every_font_size_is_a_step_of_the_scale(string file)
    {
        var sizes = FontSizes(Stylesheet(file));
        Assert.IsGreaterThan(40, sizes.Count, $"{file}: the parser found too few font-size declarations");

        var strays = sizes
            .Where(s => !Regex.IsMatch(s.Value, @"^var\(--fs-[a-z0-9]+\)$") && s.Value != "inherit")
            .Where(s => !OneOffs.Any(o => o.File == file && o.Selector == s.Selector && o.Value == s.Value))
            .Select(s => $"{s.Selector} {{ font-size: {s.Value} }}")
            .ToList();

        Assert.IsEmpty(strays, $"{file}: sizes off the scale:\n" + string.Join("\n", strays));
    }

    [TestMethod]
    [DataRow("workflow.css", ":root")]
    [DataRow("chat.css", ".chat, .val-page, .rel-page, .rel-diagram")]
    public void Every_step_used_is_declared(string file, string scope)
    {
        var css = Stylesheet(file);
        var block = Regex.Match(css, @"(?:^|\})\s*" + Regex.Escape(scope) + @"\s*\{([^}]*)\}");
        Assert.IsTrue(block.Success, $"{file}: no {scope} block");

        var declared = Regex.Matches(block.Groups[1].Value, @"(--fs-[a-z0-9]+)\s*:")
            .Select(m => m.Groups[1].Value)
            .ToHashSet();
        var used = FontSizes(css)
            .Select(s => Regex.Match(s.Value, @"^var\((--fs-[a-z0-9]+)\)$"))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .ToHashSet();

        CollectionAssert.IsSubsetOf(used.ToList(), declared.ToList(),
            $"{file}: a step is used that {scope} does not declare");
    }

    [TestMethod]
    public void Each_one_off_is_still_there()
    {
        foreach (var (file, selector, value, _) in OneOffs)
            Assert.Contains(
                (selector, value),
                FontSizes(Stylesheet(file)),
                $"{file}: the one-off {selector} {{ font-size: {value} }} has gone; remove it from the list");
    }
}
