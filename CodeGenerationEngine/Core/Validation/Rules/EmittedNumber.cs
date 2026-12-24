using System.Globalization;

namespace CodeGenerationEngine.Core.Validation.Rules;

/// <summary>
/// The C# a generated Validate() uses to test a property as a number. As decimal, which is exact
/// for every other type, but a double or float as double: decimal cannot hold 1E+30, NaN or
/// Infinity, so they did not parse and no rule fired on them, and it rounds 1E-30 to 0.
/// </summary>
internal static class EmittedNumber
{
    private const string Styles =
        "System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture";

    // From here up a double is no longer good to the 0.0001 the arithmetic rules allow, and a
    // product of two decimals below it cannot overflow.
    private const string Wide = "1E+14";

    /// <summary>Declares what the conditions below read. Once in a rule's block.</summary>
    public static void Declare(ValidationEmitContext ctx, string property)
    {
        ctx.Line($"var __v = (object)this.{property};");
        ctx.Line($"var __s = {EmittedText.Of(property)};");
        // Through the text, not a cast: 0.1f cast to double is 0.10000000149, more than "at most 0.1".
        ctx.Line($"double.TryParse(__s, {Styles}, out var __d);");
        ctx.Line($"var __isNumber = decimal.TryParse(__s, {Styles}, out var __n);");
    }

    /// <summary>True when the value is a number that is not <paramref name="valid"/>
    /// <paramref name="bound"/> (<c>&gt;=</c> 18). NaN is within no bound.</summary>
    public static string Violates(string valid, decimal bound)
    {
        var v = bound.ToString(CultureInfo.InvariantCulture);
        return Either($"!(__d {valid} {v}d)", $"!(__n {valid} {v}m)");
    }

    /// <summary>One condition for a double or float, in <c>__d</c>, and one for the rest, in <c>__n</c>,
    /// which holds only for a value that is a number.</summary>
    public static string Either(string floating, string exact) =>
        $"__v is double or float ? {floating} : __isNumber && {exact}";

    /// <summary>
    /// Emits the check that <paramref name="target"/> equals <paramref name="expected"/>, an
    /// expression in <c>__l</c> and <c>__r</c>: as decimal, or as double when one of the three is a
    /// double or float and a value is too large for decimal.
    /// </summary>
    /// <param name="ctx">Where to write it.</param>
    /// <param name="target">The property that must equal the result.</param>
    /// <param name="left">The property read as <c>__l</c>.</param>
    /// <param name="right">The property read as <c>__r</c>.</param>
    /// <param name="expected">The result.</param>
    /// <param name="scale">What the double tolerance is relative to, in the same names and <c>__e</c>.</param>
    /// <param name="message">The error, as a C# literal.</param>
    /// <param name="skipZeroRight">Whether to check nothing when <c>__r</c> is 0.</param>
    public static void EmitEquals(
        ValidationEmitContext ctx, string target, string left, string right,
        string expected, string scale, string message, bool skipZeroRight = false)
    {
        string Text(string property) => EmittedText.Of(property);
        var guard = skipZeroRight ? "__r != 0{0} && " : string.Empty;

        ctx.Line("var __wide = false;");
        ctx.Line($"if (((object)this.{target} is double or float || (object)this.{left} is double or float || (object)this.{right} is double or float)");
        ctx.Line($"    && double.TryParse({Text(target)}, {Styles}, out var __td)");
        ctx.Line($"    && double.TryParse({Text(left)}, {Styles}, out var __ld)");
        ctx.Line($"    && double.TryParse({Text(right)}, {Styles}, out var __rd))");
        ctx.Line("{");
        ctx.Line("    double __t = __td, __l = __ld, __r = __rd;");
        ctx.Line($"    var __e = {expected};");
        ctx.Line($"    __wide = !(System.Math.Abs(__t) < {Wide} && System.Math.Abs(__l) < {Wide} && System.Math.Abs(__r) < {Wide} && System.Math.Abs(__e) < {Wide});");
        ctx.Line($"    if ({string.Format(CultureInfo.InvariantCulture, guard, "d")}__wide && !(double.IsFinite(__t) && double.IsFinite(__e)");
        ctx.Line($"        && System.Math.Abs(__t - __e) <= 0.0001 + 1E-9 * ({scale})))");
        ctx.Line($"        errors.Add({message});");
        ctx.Line("}");
        ctx.Line($"if (!__wide && decimal.TryParse({Text(target)}, {Styles}, out var __tm)");
        ctx.Line($"    && decimal.TryParse({Text(left)}, {Styles}, out var __lm)");
        ctx.Line($"    && decimal.TryParse({Text(right)}, {Styles}, out var __rm))");
        ctx.Line("{");
        ctx.Line("    decimal __t = __tm, __l = __lm, __r = __rm;");
        ctx.Line($"    if ({string.Format(CultureInfo.InvariantCulture, guard, "m")}System.Math.Abs(__t - ({expected})) > 0.0001m) errors.Add({message});");
        ctx.Line("}");
    }
}
