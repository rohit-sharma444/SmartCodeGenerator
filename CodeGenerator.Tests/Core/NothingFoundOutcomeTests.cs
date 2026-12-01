using CodeGenerationEngine.Core;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;
using CodeGenerationEngine.Service;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// An empty answer to a question is nothing found - neither success nor failure - and a question
/// about something that is not there is still a failure.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class NothingFoundOutcomeTests
{
    private string _workspace = string.Empty;
    private TextWriter _console = Console.Out;

    [TestInitialize]
    public void Setup()
    {
        LearnedIntentStore.UseInMemory();
        LearningCoordinator.ResetHistory();
        SessionContext.Clear();
        ValidationRegistry.Clear();
        ProjectManager.CurrentProject = null;
        _workspace = Path.Combine(Path.GetTempPath(), "cg_found_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_workspace);
        _console = Console.Out;
        Console.SetOut(TextWriter.Null);
    }

    [TestCleanup]
    public void Cleanup()
    {
        Console.SetOut(_console);
        LearnedIntentStore.UseInMemory();
        ValidationRegistry.Clear();
        SessionContext.Clear();
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private void WriteClass(string name, string body = "") =>
        File.WriteAllText(Path.Combine(_workspace, name + ".cs"),
            $"namespace Shop;\npublic class {name}\n{{\n{body}}}\n");

    private CommandResult Run(IntentType intent, string sentence, string? className = null, string? projectName = null)
    {
        var command = new ParsedCommand
        {
            Intent = intent,
            ClassName = className ?? string.Empty,
            ProjectName = projectName ?? string.Empty,
            OriginalSentence = sentence
        };
        ProjectMetaData? project = null;
        return CommandHandlingService.Run(command, ref project, [], _workspace, _ => { });
    }

    [TestMethod]
    public void A_class_with_no_properties_is_nothing_found()
    {
        WriteClass("Empty");

        Assert.AreEqual(CommandOutcome.NothingFound,
            Run(IntentType.ListProperties, "list properties of Empty", "Empty").Outcome);
    }

    [TestMethod]
    public void A_class_with_a_property_lists_it_as_succeeded()
    {
        WriteClass("Item", "    public string Name { get; set; } = string.Empty;\n");

        Assert.AreEqual(CommandOutcome.Succeeded,
            Run(IntentType.ListProperties, "list properties of Item", "Item").Outcome);
    }

    [TestMethod]
    public void Properties_of_a_class_that_is_not_there_failed()
    {
        Assert.AreEqual(CommandOutcome.Failed,
            Run(IntentType.ListProperties, "list properties of Ghost", "Ghost").Outcome);
    }

    [TestMethod]
    public void A_class_with_no_methods_is_nothing_found_not_a_failure()
    {
        WriteClass("Empty");

        var result = Run(IntentType.ListMethods, "list methods of Empty", "Empty");

        Assert.AreEqual(CommandOutcome.NothingFound, result.Outcome);
        Assert.IsTrue(result.Ok);
    }

    [TestMethod]
    public void A_class_with_a_method_lists_it_as_succeeded()
    {
        WriteClass("Item", "    public int Count() => 1;\n");

        Assert.AreEqual(CommandOutcome.Succeeded,
            Run(IntentType.ListMethods, "list methods of Item", "Item").Outcome);
    }

    [TestMethod]
    public void Methods_of_a_class_that_is_not_there_failed()
    {
        Assert.AreEqual(CommandOutcome.Failed,
            Run(IntentType.ListMethods, "list methods of Ghost", "Ghost").Outcome);
    }

    [TestMethod]
    public void A_workspace_with_no_classes_is_nothing_found()
    {
        Assert.AreEqual(CommandOutcome.NothingFound, Run(IntentType.ListClasses, "list classes").Outcome);
    }

    [TestMethod]
    public void A_workspace_with_a_class_lists_it_as_succeeded()
    {
        WriteClass("Item");

        Assert.AreEqual(CommandOutcome.Succeeded, Run(IntentType.ListClasses, "list classes").Outcome);
    }

    [TestMethod]
    public void No_registered_projects_is_nothing_found()
    {
        ProjectManager.RetainOnlyWithin(_workspace);

        Assert.AreEqual(CommandOutcome.NothingFound, Run(IntentType.ListProjects, "list projects").Outcome);
    }

    [TestMethod]
    public void Classes_of_a_project_that_is_not_there_failed()
    {
        Assert.AreEqual(CommandOutcome.Failed,
            Run(IntentType.ListClassesInProject, "list classes in Ghost", projectName: "Ghost").Outcome);
    }

    [TestMethod]
    public void No_deleted_classes_is_nothing_found()
    {
        Assert.AreEqual(CommandOutcome.NothingFound,
            Run(IntentType.ListDeletedClasses, "list deleted classes").Outcome);
    }

    [TestMethod]
    [DataRow(IntentType.ShowValidation)]
    [DataRow(IntentType.ShowBusinessValidation)]
    public void A_class_with_no_rules_is_nothing_found(IntentType intent)
    {
        WriteClass("Item");

        Assert.AreEqual(CommandOutcome.NothingFound, Run(intent, "show rules for Item", "Item").Outcome);
    }

    [TestMethod]
    [DataRow(IntentType.ShowValidation)]
    [DataRow(IntentType.ShowBusinessValidation)]
    public void Rules_of_a_class_that_is_not_there_failed(IntentType intent)
    {
        Assert.AreEqual(CommandOutcome.Failed, Run(intent, "show rules for Ghost", "Ghost").Outcome);
    }

    [TestMethod]
    public void Nothing_learned_is_nothing_found()
    {
        Assert.AreEqual(CommandOutcome.NothingFound, Run(IntentType.ShowLearning, "show learning").Outcome);
    }

    [TestMethod]
    public void Something_learned_shows_as_succeeded()
    {
        LearnedIntentStore.Current.Reinforce("show my widgets", IntentType.ListClasses);

        Assert.AreEqual(CommandOutcome.Succeeded, Run(IntentType.ShowLearning, "show learning").Outcome);
    }

    [TestMethod]
    public void Execute_counts_nothing_found_as_handled()
    {
        WriteClass("Empty");
        var command = new ParsedCommand
        {
            Intent = IntentType.ListMethods, ClassName = "Empty", OriginalSentence = "list methods of Empty"
        };
        ProjectMetaData? project = null;

        Assert.IsTrue(CommandHandlingService.Execute(command, ref project, [], _workspace, _ => { }));
    }

    [TestMethod]
    public void Nothing_found_neither_reinforces_nor_weakens_the_reading()
    {
        WriteClass("Empty");
        WriteClass("Item", "    public int Count() => 1;\n");

        Run(IntentType.ListMethods, "list methods of Empty", "Empty");

        Assert.IsEmpty(LearnedIntentStore.Current.Entries, "nothing found must leave learning alone");

        // The control: the same command with an answer is learned, so the empty store above is the
        // outcome's doing and not a store that learns nothing. History is cleared first, or the
        // second line reads as a quick rephrase of the first.
        LearningCoordinator.ResetHistory();
        Run(IntentType.ListMethods, "list methods of Item", "Item");

        Assert.AreEqual(1, LearnedIntentStore.Current.Entries.Single().SuccessCount);
    }

    [TestMethod]
    public void A_report_turns_into_a_result_with_its_outcome_and_text()
    {
        var found = CommandReport.NothingFound("Nothing to analyze.").ToResult();
        var failed = CommandReport.Failed("No project selected.").ToResult();

        Assert.AreEqual(CommandOutcome.NothingFound, found.Outcome);
        Assert.AreEqual(new MessageBlock(OutputRole.Plain, "Nothing to analyze."), found.Blocks.Single());
        Assert.AreEqual(CommandOutcome.Failed, failed.Outcome);
        Assert.AreEqual(new MessageBlock(OutputRole.Warning, "No project selected."), failed.Blocks.Single());
    }
}
