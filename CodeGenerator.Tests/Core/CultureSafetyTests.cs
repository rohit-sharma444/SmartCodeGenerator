using System.Globalization;
using CodeGenerationEngine.Core;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// Names are C# identifiers, so case changes on them must not follow the user's culture. In
/// Turkish, "I".ToLower() is "ı" (dotless) and "i".ToUpper() is "İ" (dotted), which turned
/// "Int" into a name the keyword check missed and "item" into the method name "İtem".
/// </summary>
[TestClass]
[DoNotParallelize]
public class CultureSafetyTests
{
    private static T InTurkish<T>(Func<T> action)
    {
        var saved = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try { return action(); }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    [TestMethod]
    public void The_keyword_check_refuses_Int_in_a_Turkish_culture_too()
    {
        Assert.IsFalse(ClassNameValidator.Validate("Int").IsValid);
        Assert.IsFalse(InTurkish(() => ClassNameValidator.Validate("Int")).IsValid);
    }

    [TestMethod]
    public void A_method_name_keeps_an_ascii_capital_in_a_Turkish_culture() =>
        Assert.AreEqual("Item", InTurkish(() => MethodValidator.NormalizeMethodName("item")));

    // The [GeneratedRegex] patterns are compiled with the invariant culture, so upper-case input
    // ("WITHIN") matches a lower-case pattern in Turkish too. This pins that fact.
    [TestMethod]
    public void A_generated_case_insensitive_pattern_matches_capital_I_in_a_Turkish_culture()
    {
        const string text = "Modified MUST BE WITHIN THE LAST 30 DAYS";
        var rules = InTurkish(() => CodeGenerationEngine.Core.Validation.ValidationRuleCatalog.Default.ParseOne(
            text, CodeGenerationEngine.Core.Validation.ValidationCategory.Data,
            new CodeGenerationEngine.Core.Validation.ValidationParseContext { Fragment = text, ClassName = "Item" }));
        Assert.HasCount(1, rules);
    }

    /// <summary>
    /// A Regex built at run time with IgnoreCase follows the current culture unless it also has
    /// CultureInvariant: in Turkish, "MIN LENGTH" does not match "min length". The CA rules cannot
    /// see this, so this test reads the product source.
    /// </summary>
    [TestMethod]
    public void Every_run_time_case_insensitive_regex_in_product_code_is_culture_invariant()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props")))
            root = root.Parent;
        Assert.IsNotNull(root, "no Directory.Build.props above the test binary");

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root.FullName, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root.FullName, file);
            var top = relative.Split(Path.DirectorySeparatorChar)[0];
            if (top.EndsWith(".Tests", StringComparison.Ordinal) || top is "tools" or "Dump"
                || relative.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || relative.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;

            var text = File.ReadAllText(file);
            if (!text.Contains("RegexOptions.IgnoreCase", StringComparison.Ordinal))
                continue;

            // An attribute argument is a [GeneratedRegex]: compiled with the invariant culture.
            // Anything else is a Regex built at run time, and its options argument must also say
            // CultureInvariant.
            var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text);
            foreach (var access in tree.GetRoot().DescendantNodes()
                         .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax>()
                         .Where(m => m.ToString() == "RegexOptions.IgnoreCase"))
            {
                if (access.Ancestors().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.AttributeArgumentSyntax>().Any())
                    continue;

                var argument = access.Ancestors().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ArgumentSyntax>().FirstOrDefault();
                if (argument == null || !argument.ToString().Contains("RegexOptions.CultureInvariant", StringComparison.Ordinal))
                    offenders.Add($"{relative}:{access.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
            }
        }

        Assert.IsEmpty(offenders, string.Join("\n", offenders));
    }
}
