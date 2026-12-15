using CodeGenerationEngine.Core.Validation;

namespace CodeGenerator.Tests.Core.Validation.Rules;

/// <summary>
/// A rule pattern matches any run of digits, so the number in it can be too big for its type or
/// written in non-ASCII digits (\d matches "٣"). Such a rule is not understood; it must not throw
/// out of the parser.
/// </summary>
[TestClass]
public class RuleNumberParsingTests
{
    private static IReadOnlyList<IValidationRule> Parse(string text) =>
        ValidationRuleCatalog.Default.ParseOne(
            text, ValidationCategory.Data, new ValidationParseContext { Fragment = text, ClassName = "Employee" });

    [TestMethod]
    [DataRow("Name must be at least 99999999999 characters")]
    [DataRow("Name must be at most 99999999999 characters")]
    [DataRow("Name must be exactly 99999999999 characters")]
    [DataRow("Name length must be between 1 and 99999999999")]
    [DataRow("Born must be at least 99999999999 years ago")]
    [DataRow("Modified must be within the last 99999999999 days")]
    [DataRow("Price must be greater than 99999999999999999999999999999999")]
    [DataRow("Price must be less than 99999999999999999999999999999999")]
    [DataRow("Price must be between 1 and 99999999999999999999999999999999")]
    [DataRow("Age must be at least 99999999999999999999999999999999")]
    [DataRow("Born must be at least 1001 years ago")]
    [DataRow("Modified must be within the last 365001 days")]
    [DataRow("Name must be at least ٣ characters")]
    [DataRow("Name must be exactly ٣ characters")]
    public void An_out_of_range_or_non_ascii_number_is_not_a_rule_and_does_not_throw(string text)
    {
        var rules = Parse(text);

        Assert.IsFalse(rules.Any(r => r.GetType().Name is "LengthBoundRule" or "LengthRangeRule"
            or "RelativeDateRule" or "GreaterThanRule" or "LessThanRule" or "NumericRangeRule"
            or "InclusiveBoundRule"),
            $"Parsed as {string.Join(", ", rules.Select(r => r.GetType().Name))}");
    }

    [TestMethod]
    [DataRow("Name must be at least 3 characters")]
    [DataRow("Name must be at most 2147483647 characters")]
    [DataRow("Born must be at least 18 years ago")]
    [DataRow("Modified must be within the last 30 days")]
    [DataRow("Born must be at least 1000 years ago")]
    [DataRow("Modified must be within the last 365000 days")]
    [DataRow("Price must be greater than -12.5")]
    public void An_ascii_number_in_range_still_parses(string text) =>
        Assert.HasCount(1, Parse(text));
}
