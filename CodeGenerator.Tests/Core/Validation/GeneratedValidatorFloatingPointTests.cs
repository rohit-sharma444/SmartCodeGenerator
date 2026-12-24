using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Core.Validation.Rules;
using CodeGenerationEngine.Models;
using System.Globalization;
using System.Text;

namespace CodeGenerator.Tests.Core.Validation;

/// <summary>
/// The number rules read a value as decimal, which cannot hold every double: 1E+30, NaN and Infinity
/// did not parse, so no rule fired on them, and 1E-30 became 0, so "must be positive" did.
/// </summary>
[TestClass]
public class GeneratedValidatorFloatingPointTests
{
    private static int Errors(string rule, string type, params double?[] values)
    {
        string[] names = ["Value", "Left", "Right"];
        var properties = names.Select(n => new PropertyDefinition { Name = n, Type = type }).ToArray();

        // The percentage rule comes from imported data, so it has no typed form.
        IValidationRule parsed = rule.Contains("(1 plus", StringComparison.Ordinal)
            ? new PercentageRule("Value", "Left", "Right")
            : new[] { ValidationCategory.Data, ValidationCategory.Business }
            .Select(c => ValidationRuleCatalog.Default.ParseOne(
                rule, c, new ValidationParseContext { Fragment = rule, ClassName = "Item" }))
            .First(r => r.Count == 1)[0];
        var body = new StringBuilder();
        parsed.Emit(new ValidationEmitContext(body, properties));

        var source = "namespace Shop { public class Item {"
            + string.Concat(names.Select(n => $" public {type} {n} {{ get; set; }}"))
            + " public System.Collections.Generic.List<string> Validate() {"
            + " var errors = new System.Collections.Generic.List<string>();\n" + body + " return errors; } } }";
        var result = Compiler.Compile(source);
        Assert.IsTrue(result.Success, source + "\n" + string.Join("\n", result.Diagnostics));

        var itemType = System.Reflection.Assembly.Load(result.AssemblyBytes!).GetType("Shop.Item")!;
        var item = Activator.CreateInstance(itemType)!;
        for (var i = 0; i < values.Length; i++)
        {
            var property = itemType.GetProperty(names[i])!;
            property.SetValue(item, values[i] is { } v
                ? Convert.ChangeType(v, Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType, CultureInfo.InvariantCulture)
                : null);
        }

        return ((List<string>)itemType.GetMethod("Validate")!.Invoke(item, null)!).Count;
    }

    [TestMethod]
    [DataRow("Value must be greater than 0", -1E+30, 1)]
    [DataRow("Value must be greater than 0", 1E+30, 0)]
    [DataRow("Value must be greater than 0", 1E-30, 0)]
    [DataRow("Value must be greater than 0", double.NaN, 1)]
    [DataRow("Value must be less than 100", 1E+30, 1)]
    [DataRow("Value must be less than 100", double.PositiveInfinity, 1)]
    [DataRow("Value must be less than 100", 99.5, 0)]
    [DataRow("Value must be at least 0", -1E+30, 1)]
    [DataRow("Value must be at most 100", 1E+30, 1)]
    [DataRow("Value must be at most 100", 100d, 0)]
    [DataRow("Value must be between 0 and 100", 1E+30, 1)]
    [DataRow("Value must be between 0 and 100", -1E+30, 1)]
    [DataRow("Value must be between 0 and 100", 50d, 0)]
    [DataRow("Value must be positive", 1E-30, 0)]
    [DataRow("Value must be positive", -1E+30, 1)]
    [DataRow("Value must be negative", 1E+30, 1)]
    [DataRow("Value must not be negative", -1E+30, 1)]
    [DataRow("Value must not be zero", 0d, 1)]
    [DataRow("Value must not be zero", 1E-30, 0)]
    [DataRow("Value must be a whole number", 1E+30, 0)]
    [DataRow("Value must be a whole number", 1.5, 1)]
    [DataRow("Value must be a whole number", double.PositiveInfinity, 1)]
    [DataRow("Value must be numeric", 1E+30, 0)]
    [DataRow("Value must be numeric", double.NaN, 1)]
    public void A_number_rule_reads_every_double_and_float(string rule, double value, int expected)
    {
        Assert.AreEqual(expected, Errors(rule, "double", value), "double");
        Assert.AreEqual(expected, Errors(rule, "double?", value), "double?");
        Assert.AreEqual(expected, Errors(rule, "float", value), "float");
    }

    // 0.1f is 0.10000000149 as a double, but the user typed 0.1.
    [TestMethod]
    public void A_float_is_compared_as_it_is_written() =>
        Assert.AreEqual(0, Errors("Value must be at most 0.1", "float", 0.1));

    [TestMethod]
    [DataRow("Value must be at least 1")]
    [DataRow("Value must be numeric")]
    public void An_empty_value_is_left_to_the_required_rule(string rule) =>
        Assert.AreEqual(0, Errors(rule, "double?", new double?[] { null }));

    [TestMethod]
    [DataRow("Value must equal Left times Right", 1E+40, 1E+20, 1E+20, 0)]
    [DataRow("Value must equal Left times Right", 5d, 1E+20, 1E+20, 1)]
    [DataRow("Value must equal Left times Right", 6d, 2d, 3d, 0)]
    [DataRow("Value must equal Left times Right", 7d, 2d, 3d, 1)]
    [DataRow("Value must equal Left times Right", 5d, double.PositiveInfinity, 2d, 1)]
    [DataRow("Value must equal Left plus Right", 1E+30, 1E+30, 1d, 0)]
    [DataRow("Value must equal Left plus Right", 1d, 1E+30, 1d, 1)]
    [DataRow("Value must equal Left minus Right", 0d, 1E+30, 1E+30, 0)]
    [DataRow("Value must equal Left divided by Right", 5d, 1E+30, 2d, 1)]
    [DataRow("Value must equal Left divided by Right", 5d, 1E+30, 0d, 0)]
    [DataRow("Value must equal Left times (1 plus Right)", 1.2E+30, 1E+30, 0.2, 0)]
    [DataRow("Value must equal Left times (1 plus Right)", 1E+30, 1E+30, 0.2, 1)]
    public void An_arithmetic_rule_reads_every_double(string rule, double value, double left, double right, int expected) =>
        Assert.AreEqual(expected, Errors(rule, "double", value, left, right));
}
