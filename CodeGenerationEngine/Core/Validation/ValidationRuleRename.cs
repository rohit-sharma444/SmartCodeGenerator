using System.Text.RegularExpressions;

namespace CodeGenerationEngine.Core.Validation;

/// <summary>Rewrites the saved validation rules of a class when one of its properties is renamed.</summary>
internal static class ValidationRuleRename
{
    /// <summary>
    /// Renames <paramref name="oldProperty"/> to <paramref name="newProperty"/> in every rule of
    /// <paramref name="className"/> that names it, by rewriting the rule's saved text and parsing it
    /// again. Returns the texts of the rules that could not be renamed; those are left as they were.
    /// </summary>
    /// <remarks>
    /// Each whole-word match in the text is replaced on its own and kept only when the rule then
    /// names the new property where it named the old one. So a word equal to the property name
    /// that is not the property (an allowed value, a pattern) stays as it is.
    /// </remarks>
    public static IReadOnlyList<string> Rename(string className, string oldProperty, string newProperty)
    {
        var returned = new List<string>();

        foreach (var rule in ValidationRegistry.Get(className).ToList())
        {
            if (!Names(rule.Properties, oldProperty))
                continue;

            var text = ValidationRegistry.SourceOf(rule);
            if (text is null)
            {
                returned.Add(rule.Describe());
                continue;
            }

            var (rewritten, replacement) = Rewrite(className, rule, text, oldProperty, newProperty);
            if (replacement is null)
            {
                returned.Add(text);
                continue;
            }

            ValidationRegistry.Replace(className, rule, replacement, rewritten);
        }

        return returned;
    }

    private static bool Names(IReadOnlyList<string> properties, string name) =>
        properties.Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static (string Text, IValidationRule? Rule) Rewrite(
        string className, IValidationRule rule, string text, string oldProperty, string newProperty)
    {
        var current = text;
        var currentProperties = rule.Properties;
        IValidationRule? currentRule = null;

        var matches = Regex.Matches(text, $@"\b{Regex.Escape(oldProperty)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Last to first, so an accepted replacement does not move the matches still to try.
        for (var i = matches.Count - 1; i >= 0; i--)
        {
            var match = matches[i];
            var candidate = current[..match.Index] + newProperty + current[(match.Index + match.Length)..];
            var parsed = Parse(className, candidate, rule.Category);
            if (parsed is null || !Moved(currentProperties, parsed.Properties, oldProperty, newProperty))
                continue;

            current = candidate;
            currentProperties = parsed.Properties;
            currentRule = parsed;
        }

        if (currentRule is null)
            return (text, null);

        // Every mention in the rule must have followed, and nothing else may have changed.
        var expected = rule.Properties
            .Select(p => p.Equals(oldProperty, StringComparison.OrdinalIgnoreCase) ? newProperty : p)
            .ToList();
        var same = expected.Count == currentProperties.Count
            && expected.Zip(currentProperties).All(pair => pair.First.Equals(pair.Second, StringComparison.OrdinalIgnoreCase));

        return same ? (current, currentRule) : (text, null);
    }

    // One rule, and it names the new property at an index where the old list named the old one.
    private static bool Moved(
        IReadOnlyList<string> before, IReadOnlyList<string> after, string oldProperty, string newProperty)
    {
        if (before.Count != after.Count)
            return false;

        for (var i = 0; i < before.Count; i++)
        {
            if (before[i].Equals(oldProperty, StringComparison.OrdinalIgnoreCase)
                && after[i].Equals(newProperty, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static IValidationRule? Parse(string className, string text, ValidationCategory category)
    {
        var rules = ValidationRuleCatalog.Default.ParseOne(
            text, category, new ValidationParseContext { Fragment = text, ClassName = className });
        return rules.Count == 1 ? rules[0] : null;
    }
}
