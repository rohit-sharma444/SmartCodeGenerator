using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;

namespace CodeGenerator.Tests.Core;

[TestClass]
[DoNotParallelize]
public sealed class LearningCoordinatorTests
{
    [TestInitialize]
    public void Setup()
    {
        LearnedIntentStore.UseInMemory();
        LearningCoordinator.ResetHistory();
    }

    [TestMethod]
    public void RecordOutcome_Success_ReinforcesIntent()
    {
        LearningCoordinator.RecordOutcome("show my widgets", IntentType.ListClasses, success: true, command: null);
        LearningCoordinator.RecordOutcome("show my widgets", IntentType.ListClasses, success: true, command: null);
        LearningCoordinator.RecordOutcome("show my widgets", IntentType.ListClasses, success: true, command: null);

        var entry = LearnedIntentStore.Current.Entries.Single();
        Assert.AreEqual(IntentType.ListClasses, entry.Intent);
        Assert.AreEqual(3, entry.SuccessCount);
    }

    [TestMethod]
    public void RecordOutcome_Failure_DoesNotReinforce()
    {
        LearningCoordinator.RecordOutcome("show my widgets", IntentType.ListClasses, success: false, command: null);

        var entry = LearnedIntentStore.Current.Entries.Single();
        Assert.AreEqual(0, entry.SuccessCount);
        Assert.AreEqual(1, entry.FailureCount);
    }

    [TestMethod]
    public void RecordOutcome_NothingFound_NeitherReinforcesNorWeakens()
    {
        LearningCoordinator.RecordOutcome("show my widgets", IntentType.ListClasses, success: true, command: null);

        LearningCoordinator.RecordOutcome(
            "show my widgets", IntentType.ListClasses, CommandOutcome.NothingFound, command: null);

        var entry = LearnedIntentStore.Current.Entries.Single();
        Assert.AreEqual(1, entry.SuccessCount);
        Assert.AreEqual(0, entry.FailureCount);
    }

    [TestMethod]
    public void QuickRephrase_WeakensThePriorIntent()
    {
        // Signatures differ but share 3 of 4 tokens -> Jaccard 3/5 = 0.6 (>= 0.6),
        // and the signatures are NOT identical, so IsRephrase returns true.
        const string first = "alpha beta gamma delta";
        const string rephrase = "alpha beta gamma epsilon";

        // Record the first command, then a near-identical rephrase immediately after.
        LearningCoordinator.RecordOutcome(first, IntentType.CreateClass, success: true, command: null);
        LearningCoordinator.RecordOutcome(rephrase, IntentType.ListClasses, success: true, command: null);

        // The prior interpretation (CreateClass for `first`) must have been weakened:
        // only the quick-rephrase branch can add a failure to that entry.
        var priorSignature = LearnedIntentMemory.Signature(first);
        var priorEntry = LearnedIntentStore.Current.Entries
            .Single(e => e.Signature == priorSignature && e.Intent == IntentType.CreateClass);

        Assert.IsGreaterThanOrEqualTo(1, priorEntry.FailureCount,
            $"quick-rephrase should have weakened the prior intent; failures={priorEntry.FailureCount}");
    }

    [TestMethod]
    public void CaptureThenConsult_WithSynonymousPhrasing_Matches()
    {
        // Captured from raw input with synonym verb "make"; consulted with "create".
        for (var i = 0; i < 3; i++)
            LearningCoordinator.RecordOutcome("make a doohickey", IntentType.ListClasses, success: true, command: null);

        var entry = LearnedIntentStore.Current.Entries.Single();

        Assert.AreEqual(LearnedIntentMemory.Signature("create a doohickey"), entry.Signature,
            "synonym-normalized capture should file both phrasings under one signature");
        Assert.AreEqual(IntentType.ListClasses, entry.Intent);
    }
}
