using DomainDiscovery.SeedExtraction;
using NaturalLanguageEngine.Abstractions.Semantics;
using Xunit;

namespace DomainDiscovery.Tests.SeedExtraction;

public class FreeTextSeedExtractionTests
{
    [Fact]
    public void Extract_FromFreeText_PayrollApplication_YieldsSeedEntities()
    {
        // Real NLE analysis + seed extraction: the free-form description
        // must no longer degrade to a 0-entity model.
        ISemanticAnalyzer analyzer = EngineBuilder.BuildDefault().Analyzer;
        var analysis = analyzer.Analyze("payroll application");

        var model = new SeedEntityExtractor().Extract(analysis);

        Assert.NotEmpty(model.Entities);
        Assert.Contains(model.Entities, e => e.Name == "Payroll");
    }

    [Theory]
    [InlineData("track my shop\u2019s customers")]
    [InlineData("track my shop's customers")]
    public void Extract_TheSameSeeds_WhicheverApostropheWasTyped(string text)
    {
        var model = new SeedEntityExtractor().Extract(EngineBuilder.BuildDefault().Analyzer.Analyze(text));

        Assert.Equal(["Customer", "Shop"], model.Entities.Select(e => e.Name).Order());
    }

    [Theory]
    [InlineData("a hotel that tracks each bed and guest", "Bed")]
    [InlineData("a farm that tracks each seed and field", "Seed")]
    [InlineData("a farm that tracks each feed and animal", "Feed")]
    [InlineData("a venue that tracks each wedding and guest", "Wedding")]
    [InlineData("a landlord that tracks each building and tenant", "Building")]
    [InlineData("a resort that tracks each newlywed and guest", "Newlywed")]
    [InlineData("a shop that tracks each glorped and customer", "Glorped")]
    public void Extract_ANounThatEndsLikeAVerb_IsASeed(string text, string expected)
    {
        var analysis = EngineBuilder.BuildDefault().Analyzer.Analyze(text);

        Assert.Contains(new SeedEntityExtractor().Extract(analysis).Entities, e => e.Name == expected);
    }
}
