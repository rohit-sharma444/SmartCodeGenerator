using System.Text.RegularExpressions;

namespace CodeGenerationEngine.Core.Validation.Rules;

public sealed class ComparisonRule : IValidationRule
{
    private readonly string _left;
    private readonly string _right;
    private readonly string _violationOp;    // the CompareTo(...) comparison that means "violated"
    private readonly string _original;       // the verbatim parsed fragment, for Describe()

    public ComparisonRule(string left, string right, string violationOp, string original)
    {
        _left = left; _right = right; _violationOp = violationOp; _original = original;
    }

    public ValidationCategory Category => ValidationCategory.Business;
    public IReadOnlyList<string> Properties => [_left, _right];

    /// <summary>The comparison that means "violated", as passed in — what it takes to build this
    /// rule again, with <see cref="Properties"/> and <see cref="Describe"/>.</summary>
    public string ViolationOperator => _violationOp;
    // Echo the original fragment verbatim rather than reconstructing it: reconstructing
    // via "{left} must be {phrase} {right}" is ungrammatical for phrases like "not exceed"
    // (produces "must be not exceed"), and this text is user-visible via `show validation`
    // and the runtime error message.
    public string Describe() => _original;

    public void Emit(ValidationEmitContext ctx)
    {
        if (!ctx.HasProperty(_left) || !ctx.HasProperty(_right))
        {
            ctx.Line($"// business rule skipped: '{Describe()}' references an unknown property");
            return;
        }

        // CompareTo(object) throws for a value of another type (int against a boxed decimal), and
        // the catch around each rule hid it, so int Quantity against decimal Stock never fired.
        // Two numbers of different types are compared as numbers: as double when either is a
        // floating type (decimal cannot hold every double), else as decimal (exact for every
        // integer type).
        const string number = "decimal or double or float or int or long or short or byte or sbyte or uint or ulong or ushort";
        ctx.Line($"var __l = (object)this.{_left};");
        ctx.Line($"var __r = (object)this.{_right};");
        ctx.Line("if (__l is System.IComparable __lc && __r != null)");
        ctx.Line("{");
        ctx.Line("    var __cmp = __l.GetType() == __r.GetType() || __l is not (" + number + ") || __r is not (" + number + ")");
        ctx.Line("        ? __lc.CompareTo(__r)");
        ctx.Line("        : __l is double or float || __r is double or float");
        ctx.Line("            ? System.Convert.ToDouble(__l, System.Globalization.CultureInfo.InvariantCulture).CompareTo(System.Convert.ToDouble(__r, System.Globalization.CultureInfo.InvariantCulture))");
        ctx.Line("            : System.Convert.ToDecimal(__l, System.Globalization.CultureInfo.InvariantCulture).CompareTo(System.Convert.ToDecimal(__r, System.Globalization.CultureInfo.InvariantCulture));");
        ctx.Line($"    if (__cmp {_violationOp})");
        ctx.Line($"        errors.Add(\"{Describe()}.\");");
        ctx.Line("}");
    }
}

public sealed partial class ComparisonRuleParser : IValidationRuleParser
{
    // <right> refuses an all-digit operand: it names a property, and "at least 18" is a bound on a
    // number, which MinValueRuleParser owns on the data side.
    [GeneratedRegex(@"^(?<left>\w+)\s+must\s+(?:be\s+)?(?<op>after|before|greater\s+than\s+or\s+equal\s+to|less\s+than\s+or\s+equal\s+to|greater\s+than|less\s+than|at\s+least|at\s+most|not\s+exceed)\s+(?<right>(?!\d+$)\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern { get; }

    public int Priority => 20;
    public ValidationCategory Category => ValidationCategory.Business;

    public IReadOnlyList<string> Examples =>
        ["EndDate must be after StartDate", "Discount must not exceed Total"];

    public bool TryParse(ValidationParseContext ctx, out IValidationRule? rule)
    {
        var m = Pattern.Match(ctx.Fragment);
        rule = null;
        if (!m.Success) return false;

        var op = Regex.Replace(m.Groups["op"].Value.Trim(), @"\s+", " ").ToLowerInvariant();
        // Violation operator: the CompareTo(left,right) result that means the rule is broken.
        var violation = op switch
        {
            "after" or "greater than" => "<= 0",
            "before" or "less than" => ">= 0",
            "at least" or "greater than or equal to" => "< 0",
            "at most" or "less than or equal to" or "not exceed" => "> 0",
            _ => "<= 0"
        };

        rule = new ComparisonRule(
            m.Groups["left"].Value, m.Groups["right"].Value, violation, ctx.Fragment);
        return true;
    }
}
