using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;

namespace CodeGenerator.Tests.Core;

[TestClass]
public sealed class LearnedIntentMemoryTests
{
    [TestMethod]
    public void Signature_IsWordOrderIndependent()
    {
        Assert.AreEqual(
            LearnedIntentMemory.Signature("class list"),
            LearnedIntentMemory.Signature("list class"));
    }

    [TestMethod]
    public void Weaken_LowersConfidence()
    {
        var mem = new LearnedIntentMemory();
        mem.Reinforce("show my widgets", IntentType.ListClasses);
        var afterReinforce = mem.Entries.Single().Confidence;

        for (var i = 0; i < 5; i++)
            mem.Weaken("show my widgets", IntentType.ListClasses);
        var afterWeaken = mem.Entries.Single().Confidence;

        Assert.IsLessThan(afterReinforce, afterWeaken,
            $"weaken should reduce confidence: {afterReinforce} -> {afterWeaken}");
    }

    [TestMethod]
    public void Reset_ClearsEntries()
    {
        var mem = new LearnedIntentMemory();
        mem.Reinforce("x y z", IntentType.ListClasses);
        mem.Reset();
        Assert.IsEmpty(mem.Entries);
    }

    [TestMethod]
    public void Signature_FoldsSynonymsAndVerbsLikeIntentDetection()
    {
        Assert.AreEqual(
            LearnedIntentMemory.Signature("create widget"),
            LearnedIntentMemory.Signature("make widget"));
    }
}
