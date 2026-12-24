using System.Text.RegularExpressions;

namespace CodeGenerationEngine.Core.Validation.Rules;

/// <summary>Data rule: a property must not be null/blank. First rule type, and the
/// minimum needed to prove the catalog + registry + emitter pipeline end-to-end.</summary>
public sealed class RequiredRule : IValidationRule
{
    private readonly string _property;
    public RequiredRule(string property) => _property = property;

    public ValidationCategory Category => ValidationCategory.Data;
    public IReadOnlyList<string> Properties => [_property];
    public string Describe() => $"{_property} is required";

    public void Emit(ValidationEmitContext ctx)
    {
        ctx.Line($"var __v = (object)this.{_property};");
        // An empty list's ToString() is its type name, which is not blank: "Items must not be empty"
        // passed a list with nothing in it.
        ctx.Line("if (__v == null || string.IsNullOrWhiteSpace(__v.ToString())");
        ctx.Line("    || (__v is not string && __v is System.Collections.IEnumerable __list && !__list.GetEnumerator().MoveNext()))");
        ctx.Line($"    errors.Add(\"{_property} is required.\");");
    }
}

public sealed partial class RequiredRuleParser : IValidationRuleParser
{
    // "<prop> is required" plus the blank/empty/null phrasings the command catalog
    // documented before the rule registry replaced the original if-chain.
    [GeneratedRegex(@"^(?<prop>\w+)\s+(?:is\s+required$"
          + @"|(?:is|should|shall|must|can)\s*(?:not|n't)\s+be\s+(?:blank|empty|null)$)", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern { get; }

    public int Priority => 10;
    public ValidationCategory Category => ValidationCategory.Data;

    public IReadOnlyList<string> Examples =>
        ["Name is required", "Name must not be blank"];

    public bool TryParse(ValidationParseContext ctx, out IValidationRule? rule)
    {
        var m = Pattern.Match(ctx.Fragment);
        if (m.Success)
        {
            rule = new RequiredRule(m.Groups["prop"].Value);
            return true;
        }
        rule = null;
        return false;
    }
}
