namespace CodeGenerationEngine.Core.Validation.Rules;

/// <summary>
/// The C# expression a generated Validate() uses to read a property as text. The generated code
/// runs in the end user's culture, and the rules parse the text back with the invariant culture,
/// so a number or date must be written with the invariant culture too: in sv-SE (-1m).ToString()
/// is "−1" (U+2212), which does not parse, and in de-DE 1.5m is "1,5", which parses as 15.
/// A string (not IFormattable) and null keep their plain ToString().
/// </summary>
internal static class EmittedText
{
    public static string Of(string property) =>
        $"((((object)this.{property}) as System.IFormattable)?.ToString(null, System.Globalization.CultureInfo.InvariantCulture)"
        + $" ?? ((object)this.{property})?.ToString())";
}
