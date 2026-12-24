using Microsoft.CodeAnalysis.CSharp;

namespace CodeGenerationEngine.Core.Validation.Rules;

/// <summary>Business rule: one amount always equals another plus a percentage of it —
/// `Total == Net * (1 + Rate)`. Only ever built by the Calculation scan; nobody types this
/// rule by hand, so there is no parser.</summary>
public sealed class PercentageRule : IValidationRule
{
    private readonly string _total;
    private readonly string _net;
    private readonly string _rate;

    public PercentageRule(string total, string net, string rate)
    {
        _total = total;
        _net = net;
        _rate = rate;
    }

    public ValidationCategory Category => ValidationCategory.Business;
    public IReadOnlyList<string> Properties => [_total, _net, _rate];
    public string Describe() => $"{_total} must equal {_net} times (1 plus {_rate})";

    public void Emit(ValidationEmitContext ctx)
    {
        if (!ctx.HasProperty(_total) || !ctx.HasProperty(_net) || !ctx.HasProperty(_rate))
        {
            ctx.Line($"// business rule skipped: '{Describe()}' references an unknown property");
            return;
        }

        var message = SymbolDisplay.FormatLiteral(Describe() + ".", quote: true);
        EmittedNumber.EmitEquals(ctx, _total, _net, _rate,
            expected: "__l * (1 + __r)", scale: "System.Math.Abs(__e)", message);
    }
}
