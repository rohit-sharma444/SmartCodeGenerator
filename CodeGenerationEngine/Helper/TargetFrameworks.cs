using System.Globalization;

namespace CodeGenerationEngine.Helper;

/// <summary>What a target framework moniker (<c>net10.0</c>, <c>netstandard2.0</c>) brings with it.</summary>
public static class TargetFrameworks
{
    /// <summary>
    /// True when the framework itself carries <c>System.ComponentModel.DataAnnotations</c>, so a
    /// project on it needs no <c>System.ComponentModel.Annotations</c> package for
    /// <c>[Required]</c>: .NET Core 3.x and .NET 5 or later, with or without a platform part
    /// (<c>net10.0-windows</c>).
    /// </summary>
    /// <remarks>
    /// False for .NET Standard, .NET Core 1.x/2.x, .NET Framework (<c>net48</c>: no dot) and any
    /// text it cannot read, such as an MSBuild property. False means "add the package", which is
    /// what every caller did before it asked.
    /// </remarks>
    public static bool HasDataAnnotationsBuiltIn(string? tfm)
    {
        if (string.IsNullOrWhiteSpace(tfm))
            return false;

        var moniker = tfm.Trim().ToLowerInvariant();

        // The platform part (-windows, -android...) does not change what the base framework has.
        var dash = moniker.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
            moniker = moniker[..dash];

        if (moniker.StartsWith("netcoreapp", StringComparison.Ordinal))
            return Major(moniker["netcoreapp".Length..]) >= 3;

        if (moniker.StartsWith("netstandard", StringComparison.Ordinal) || !moniker.StartsWith("net", StringComparison.Ordinal))
            return false;

        var version = moniker["net".Length..];

        // net48, net472: .NET Framework writes its version with no dot.
        return version.Contains('.', StringComparison.Ordinal) && Major(version) >= 5;
    }

    /// <summary>The number before the first dot, or -1 when there is none to read.</summary>
    private static int Major(string version)
    {
        var dot = version.IndexOf('.', StringComparison.Ordinal);
        var digits = dot >= 0 ? version[..dot] : version;

        return digits.Length > 0
            && digits.All(char.IsAsciiDigit)
            && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
                ? major
                : -1;
    }
}
