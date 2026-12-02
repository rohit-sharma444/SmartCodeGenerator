using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;

namespace CodeGenerator.Tests.Core;

[TestClass]
[DoNotParallelize] // ValidationRegistry is a process-wide static.
public sealed class ValidationRuleRenameTests
{
    [TestInitialize]
    public void Setup() => ValidationRegistry.Clear();

    [TestCleanup]
    public void Cleanup() => ValidationRegistry.Clear();

    // Adds a rule the way the CLI does: parsed from its text, registered with that text.
    private static IValidationRule AddRule(string className, string text)
    {
        var rules = ValidationRuleCatalog.Default.ParseOne(
            text, ValidationCategory.Data, new ValidationParseContext { Fragment = text, ClassName = className });
        Assert.HasCount(1, rules, text);
        ValidationRegistry.Add(className, rules[0], text);
        return rules[0];
    }

    [TestMethod]
    public void A_rule_follows_the_property()
    {
        AddRule("Order", "Number must not be empty");

        var kept = ValidationRuleRename.Rename("Order", "Number", "Code");

        Assert.IsEmpty(kept);
        CollectionAssert.AreEqual(new[] { "Code" }, ValidationRegistry.Get("Order").Single().Properties.ToArray());
    }

    [TestMethod]
    public void A_lower_case_rule_text_follows()
    {
        AddRule("Order", "number should not be blank");

        var kept = ValidationRuleRename.Rename("Order", "Number", "Code");

        Assert.IsEmpty(kept);
        CollectionAssert.AreEqual(new[] { "Code" }, ValidationRegistry.Get("Order").Single().Properties.ToArray());
    }

    [TestMethod]
    public void An_allowed_value_equal_to_the_name_is_not_changed()
    {
        var rule = AddRule("Order", "Status must be one of Draft, Number, Paid");
        var before = ValidationRegistry.SourceOf(rule);

        var kept = ValidationRuleRename.Rename("Order", "Number", "Code");

        Assert.IsEmpty(kept);
        Assert.AreSame(rule, ValidationRegistry.Get("Order").Single());
        Assert.AreEqual(before, ValidationRegistry.SourceOf(ValidationRegistry.Get("Order").Single()));
    }

    [TestMethod]
    public void A_value_equal_to_the_renamed_property_stays_in_the_value_list()
    {
        AddRule("Order", "Status must be one of Draft, Status, Paid");

        var kept = ValidationRuleRename.Rename("Order", "Status", "State");

        Assert.IsEmpty(kept);
        var rule = ValidationRegistry.Get("Order").Single();
        CollectionAssert.AreEqual(new[] { "State" }, rule.Properties.ToArray());
        Assert.AreEqual("State must be one of Draft, Status, Paid", ValidationRegistry.SourceOf(rule));
    }

    [TestMethod]
    public void A_rule_that_does_not_parse_again_is_kept_and_returned()
    {
        var parsed = ValidationRuleCatalog.Default.ParseOne(
            "Number must not be empty", ValidationCategory.Data,
            new ValidationParseContext { Fragment = "x", ClassName = "Order" })[0];
        // Properties names Number, but the saved text does not: no rewrite can give Code.
        ValidationRegistry.Add("Order", parsed, "Total must not be empty");

        var kept = ValidationRuleRename.Rename("Order", "Number", "Code");

        CollectionAssert.AreEqual(new[] { "Total must not be empty" }, kept.ToArray());
        Assert.AreSame(parsed, ValidationRegistry.Get("Order").Single());
        Assert.AreEqual("Total must not be empty", ValidationRegistry.SourceOf(parsed));
    }
}
