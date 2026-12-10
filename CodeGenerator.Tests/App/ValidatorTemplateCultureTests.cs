using System.Globalization;
using AppScaffolding;
using CodeGenerationEngine.Models;

namespace CodeGenerator.Tests.App;

/// <summary>
/// A generated app is the same whatever language the machine that generated it speaks.
/// </summary>
/// <remarks>
/// The range messages took the generating machine's number format: generated on a German
/// machine, an English message read "Price must be 0,01 or more." The comparison beside it was
/// already invariant.
/// </remarks>
[TestClass]
[DoNotParallelize]
public class ValidatorTemplateCultureTests
{
    private static string Generate()
    {
        var price = new PropertyDefinition { Name = "Price", Type = "decimal" };
        price.Rules.Add(new PropertyRule { Name = "minvalue", MinValue = 0.01m });
        price.Rules.Add(new PropertyRule { Name = "maxvalue", MaxValue = 1234.5m });

        var definition = new ClassDefinition { Name = "Item" };
        definition.Properties.Add(price);

        return ValidatorTemplate.Generated("Acme", definition, [], referencesRequired: false);
    }

    [TestMethod]
    [DataRow("de-DE")]
    [DataRow("sv-SE")]
    [DataRow("fr-FR")]
    public void Range_messages_do_not_depend_on_the_generating_machines_culture(string culture)
    {
        var invariant = Generate();

        var saved = CultureInfo.CurrentCulture;
        string localized;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            localized = Generate();
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }

        StringAssert.Contains(localized, "Price must be 0.01 or more.");
        StringAssert.Contains(localized, "Price must be 1234.5 or less.");
        Assert.AreEqual(invariant, localized);
    }
}
