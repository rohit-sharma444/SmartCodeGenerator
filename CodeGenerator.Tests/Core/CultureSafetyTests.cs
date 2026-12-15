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
}
