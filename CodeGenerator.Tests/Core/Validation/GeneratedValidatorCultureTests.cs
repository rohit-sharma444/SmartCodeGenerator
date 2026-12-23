using System.Globalization;
using System.Text;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Models;

namespace CodeGenerator.Tests.Core.Validation;

/// <summary>
/// A generated Validate() runs on the end user's PC, in the end user's culture. The numeric rules
/// turned the value into text with that culture and parsed it back with the invariant one: in
/// sv-SE -1 is written "−1" (U+2212), which does not parse, so "must be positive" never fired;
/// in de-DE 1.5 is written "1,5", which parses as 15.
/// </summary>
[TestClass]
[DoNotParallelize]
public class GeneratedValidatorCultureTests
{
    private static readonly PropertyDefinition[] Properties =
    [
        new() { Name = "Price", Type = "decimal" },
        new() { Name = "Net", Type = "decimal" },
        new() { Name = "Gross", Type = "decimal" },
        new() { Name = "Tax", Type = "decimal" },
        new() { Name = "Shipped", Type = "System.DateTime" },
        new() { Name = "Note", Type = "string" },
    ];

    private static Type Build(params string[] rules)
    {
        var body = new StringBuilder();
        foreach (var text in rules)
        {
            var parsed = ValidationRuleCatalog.Default.ParseOne(
                text, ValidationCategory.Data, new ValidationParseContext { Fragment = text, ClassName = "Item" });
            if (parsed.Count == 0)
                parsed = ValidationRuleCatalog.Default.ParseOne(
                    text, ValidationCategory.Business, new ValidationParseContext { Fragment = text, ClassName = "Item" });
            Assert.HasCount(1, parsed, text);

            var sb = new StringBuilder();
            parsed[0].Emit(new ValidationEmitContext(sb, Properties));
            body.Append("{ ").Append(sb).Append(" }\n");
        }

        var source =
            "namespace Shop { public class Item {" +
            " public decimal Price { get; set; } public decimal Net { get; set; }" +
            " public decimal Gross { get; set; } public decimal Tax { get; set; }" +
            " public System.DateTime Shipped { get; set; } = new System.DateTime(2020, 1, 1);" +
            " public string? Note { get; set; }" +
            " public System.Collections.Generic.List<string> Validate() {" +
            " var errors = new System.Collections.Generic.List<string>();\n" + body +
            " return errors; } } }";

        var result = Compiler.Compile(source);
        Assert.IsTrue(result.Success, source + "\n" + string.Join("\n", result.Diagnostics.Select(d => d.ToString())));
        return System.Reflection.Assembly.Load(result.AssemblyBytes!).GetType("Shop.Item")!;
    }

    private static int Errors(Type type, string culture, Action<object> set)
    {
        var item = Activator.CreateInstance(type)!;
        set(item);
        var saved = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try { return ((List<string>)type.GetMethod("Validate")!.Invoke(item, null)!).Count; }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    private static Action<object> Price(decimal value) =>
        item => item.GetType().GetProperty("Price")!.SetValue(item, value);

    [TestMethod]
    [DataRow("en-GB")]
    [DataRow("sv-SE")]
    [DataRow("fi-FI")]
    [DataRow("de-DE")]
    public void Numeric_rules_give_the_same_answer_in_every_culture(string culture)
    {
        Assert.AreEqual(1, Errors(Build("Price must be greater than 0"), culture, Price(-1m)), "greater than");
        Assert.AreEqual(1, Errors(Build("Price must be at least 0"), culture, Price(-1m)), "at least");
        Assert.AreEqual(1, Errors(Build("Price must be between 0 and 10"), culture, Price(-1m)), "between");
        Assert.AreEqual(0, Errors(Build("Price must be less than 10"), culture, Price(1.5m)), "less than");
        Assert.AreEqual(0, Errors(Build("Price must be at most 10"), culture, Price(1.5m)), "at most");
        Assert.AreEqual(0, Errors(Build("Price must be between 0 and 10"), culture, Price(1.5m)), "between 1.5");
    }

    /// <summary>The condition value was compared through the user's culture: in de-DE 0.5m read
    /// "0,5", in sv-SE -1m read "−1", and neither matched the typed value, so the rule never fired.</summary>
    [TestMethod]
    [DataRow("en-GB")]
    [DataRow("sv-SE")]
    [DataRow("de-DE")]
    public void A_required_when_condition_matches_in_every_culture(string culture)
    {
        Assert.AreEqual(1, Errors(Build("Note is required when Price is 0.5"), culture, Price(0.5m)), "0.5");
        Assert.AreEqual(1, Errors(Build("Note is required when Price is -1"), culture, Price(-1m)), "-1");
        Assert.AreEqual(0, Errors(Build("Note is required when Price is 0.5"), culture, Price(2m)), "2");
    }

    [TestMethod]
    [DataRow("en-GB")]
    [DataRow("de-DE")]
    [DataRow("fa-IR")]
    public void A_date_property_is_a_valid_date_in_every_culture(string culture) =>
        Assert.AreEqual(0, Errors(Build("Shipped must be a valid date"), culture, _ => { }));
}
