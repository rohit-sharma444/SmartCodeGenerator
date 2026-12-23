using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Core.Validation;

/// <summary>Sink a rule writes its generated C# into. <see cref="Line"/> appends
/// one statement inside the generated <c>Validate()</c> method body.</summary>
public sealed partial class ValidationEmitContext
{
    private readonly StringBuilder _sb;

    public ValidationEmitContext(StringBuilder sb, IReadOnlyList<PropertyDefinition> properties)
    {
        _sb = sb;
        Properties = properties;
    }

    public IReadOnlyList<PropertyDefinition> Properties { get; }
    public string Source => _sb.ToString();

    public void Line(string code) => _sb.AppendLine("            " + Declared(code));

    /// <summary>
    /// <paramref name="code"/> with each <c>this.name</c> spelled as the class declares it. A rule
    /// keeps the case the user typed ("age must be at least 18"), the commands and
    /// <see cref="HasProperty"/> accept it ignoring case, and every rule emits <c>this.{name}</c> —
    /// so this.age reached the file for a property Age and the validator did not compile (CS1061).
    /// </summary>
    private string Declared(string code) =>
        code.Contains("this.", System.StringComparison.Ordinal)
            ? ThisMember().Replace(code, m =>
                Properties.FirstOrDefault(p => string.Equals(p.Name, m.Groups[1].Value, System.StringComparison.OrdinalIgnoreCase))
                    is { } declared && declared.Name != m.Groups[1].Value
                    ? "this." + declared.Name
                    : m.Value)
            : code;

    [GeneratedRegex(@"(?<![\w.])this\.(\w+)\b")]
    private static partial Regex ThisMember();
    public void Line() => _sb.AppendLine();

    public bool HasProperty(string name) =>
        Properties.Any(p => string.Equals(p.Name, name, System.StringComparison.OrdinalIgnoreCase));
}
