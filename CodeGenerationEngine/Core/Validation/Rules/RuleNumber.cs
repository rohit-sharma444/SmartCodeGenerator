using System.Globalization;

namespace CodeGenerationEngine.Core.Validation.Rules;

/// <summary>
/// Reads the number a rule pattern matched. The patterns match any run of digits, so the text can
/// be too big for the type, and <c>\d</c> also matches non-ASCII digits such as "٣" that the
/// number parsers refuse. Either way the rule is not understood: the parser returns false instead
/// of throwing out of the catalog.
/// </summary>
internal static class RuleNumber
{
    public static bool TryInt(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    public static bool TryDecimal(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out value);
}
