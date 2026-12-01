using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation.Rules;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Results;
using CodeGenerationEngine.Service;
using CodeGenerator.Web.Chat;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// The commands that print a source file, a table or a list build a code, table or list block
/// (step 5 of the command-results design) - and the console still gets the exact text it got when
/// they printed plain lines (decision 2), and the chat draws the same blocks it parsed back before.
/// </summary>
/// <remarks>
/// Each expected console string is the text the plain-line handler printed, written out from its
/// code before the change. <see cref="DoNotParallelizeAttribute"/>: these swap
/// <see cref="Console.Out"/> and use the process-wide project list.
/// </remarks>
[TestClass]
[DoNotParallelize]
public sealed class CommandBlockOutputTests
{
    private const string Rule32 = "--------------------------------";
    private const string Rule26 = "--------------------------";

    private static readonly string NL = Environment.NewLine;

    private string _workspace = string.Empty;
    private ProjectMetaData? _current;

    [TestInitialize]
    public void Setup()
    {
        LearnedIntentStore.UseInMemory();
        LearningCoordinator.ResetHistory();
        SessionContext.Clear();
        ValidationRegistry.Clear();
        _current = ProjectManager.CurrentProject;
        ProjectManager.CurrentProject = null;
        _workspace = Path.Combine(Path.GetTempPath(), "cgblk" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_workspace);
    }

    [TestCleanup]
    public void Cleanup()
    {
        ProjectManager.CurrentProject = _current;
        LearnedIntentStore.UseInMemory();
        ValidationRegistry.Clear();
        SessionContext.Clear();
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    private const string BookSource =
        "namespace S\r\n{\r\n    public class Book\r\n    {\r\n        public int Pages { get; set; }\r\n"
        + "        public string Title { get; set; }\r\n        public int Read() => 1;\r\n    }\r\n}";

    private void WriteBook() => File.WriteAllText(Path.Combine(_workspace, "Book.cs"), BookSource);

    private CommandOutcome Run(IntentType intent, string sentence, string? className = null, string? projectName = null)
    {
        var command = new ParsedCommand
        {
            Intent = intent,
            ClassName = className ?? string.Empty,
            ProjectName = projectName ?? string.Empty,
            OriginalSentence = sentence
        };
        ProjectMetaData? project = null;
        return CommandHandlingService.Run(command, ref project, [], _workspace, _ => { }).Outcome;
    }

    /// <summary>What the command adds to the active collector.</summary>
    private IReadOnlyList<OutputBlock> Captured(Func<CommandOutcome> run)
    {
        CommandOutput output;
        using (CommandOutput.Capture(out output))
            run();
        return output.Blocks;
    }

    /// <summary>What the command prints with no collector open.</summary>
    private static string Console_(Func<CommandOutcome> run, ColourTransport transport = ColourTransport.None)
    {
        var previous = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);

        try
        {
            using (Output.UseTransport(transport))
                run();
        }
        finally
        {
            Console.SetOut(previous);
        }

        return writer.ToString();
    }

    private static T Single<T>(IReadOnlyList<OutputBlock> blocks) where T : OutputBlock
    {
        Assert.HasCount(1, blocks, string.Join(" | ", blocks));
        return (T)blocks[0];
    }

    private static string[] Rows(TableBlock table) => [.. table.Rows.Select(r => string.Join(' ', r))];

    // ---- show class ----

    [TestMethod]
    public void Show_class_builds_a_code_block_and_prints_what_it_printed()
    {
        WriteBook();
        Func<CommandOutcome> run = () => Run(IntentType.ShowClass, "show class Book", "Book");

        var code = Single<CodeBlock>(Captured(run));
        Assert.AreEqual("Book", code.Heading);
        Assert.AreEqual(BookSource, code.Code);

        Assert.AreEqual(NL + "----- Book -----" + NL + NL + BookSource + NL + NL, Console_(run));
    }

    [TestMethod]
    public void Show_class_draws_in_the_chat_as_parse_read_it()
    {
        WriteBook();
        Func<CommandOutcome> run = () => Run(IntentType.ShowClass, "show class Book", "Book");

        var before = Single<CodeBlock>(OutputBlocks.Parse("show class Book", Console_(run)));
        var now = Single<CodeBlock>(OutputBlocks.From("show class Book", Captured(run)));

        Assert.AreEqual(before.Heading, now.Heading);
        Assert.AreEqual(before.Code, now.Code);
    }

    // ---- list properties ----

    [TestMethod]
    public void List_properties_builds_a_table_and_prints_what_it_printed()
    {
        WriteBook();
        Func<CommandOutcome> run = () => Run(IntentType.ListProperties, "list properties of Book", "Book");

        var table = Single<TableBlock>(Captured(run));
        Assert.AreEqual("Properties in Book", table.Heading);
        CollectionAssert.AreEqual(new[] { "Type", "Name" }, table.Headers.ToArray());
        CollectionAssert.AreEqual(new[] { "int Pages", "string Title" }, Rows(table));

        Assert.AreEqual("Properties in Book:" + NL + "  int Pages" + NL + "  string Title" + NL, Console_(run));
    }

    [TestMethod]
    public void List_properties_draws_in_the_chat_as_parse_read_it()
    {
        WriteBook();
        Func<CommandOutcome> run = () => Run(IntentType.ListProperties, "list properties of Book", "Book");

        var before = Single<TableBlock>(OutputBlocks.Parse("x", Console_(run)));
        var now = Single<TableBlock>(OutputBlocks.From("x", Captured(run)));

        Assert.AreEqual(before.Heading, now.Heading);
        CollectionAssert.AreEqual(before.Headers.ToArray(), now.Headers.ToArray());
        CollectionAssert.AreEqual(Rows(before), Rows(now));
    }

    // ---- list classes, list classes in project ----

    [TestMethod]
    public void List_classes_builds_a_list_and_prints_what_it_printed()
    {
        WriteBook();
        Func<CommandOutcome> run = () => Run(IntentType.ListClasses, "list classes");

        var list = Single<ListBlock>(Captured(run));
        Assert.AreEqual("Classes in workspace", list.Heading);
        CollectionAssert.AreEqual(new[] { "Book" }, list.Items.ToArray());
        Assert.AreEqual(ListLayout.Classes, list.Layout);

        Assert.AreEqual(NL + "Classes in workspace" + NL + Rule32 + NL + "Book" + NL + NL, Console_(run));

        var before = Single<ListBlock>(OutputBlocks.Parse("x", Console_(run)));
        var now = Single<ListBlock>(OutputBlocks.From("x", Captured(run)));
        Assert.AreEqual(before.Heading, now.Heading);
        CollectionAssert.AreEqual(before.Items.ToArray(), now.Items.ToArray());
    }

    [TestMethod]
    public void List_classes_in_a_project_builds_a_list_and_prints_what_it_printed()
    {
        WriteBook();
        var name = Path.GetFileName(_workspace);
        ProjectManager.Register(new ProjectMetaData
        {
            Success = true, ProjectName = name, ProjectPath = _workspace, Message = "Loaded"
        });
        ProjectManager.CurrentProject = null;
        Func<CommandOutcome> run = () => Run(IntentType.ListClassesInProject, "list classes in " + name, projectName: name);

        var list = Single<ListBlock>(Captured(run));
        Assert.AreEqual("Classes in " + name, list.Heading);
        CollectionAssert.AreEqual(new[] { "Book" }, list.Items.ToArray());

        Assert.AreEqual(NL + "Classes in " + name + NL + Rule32 + NL + "Book" + NL + NL, Console_(run));

        var before = Single<ListBlock>(OutputBlocks.Parse("x", Console_(run)));
        var now = Single<ListBlock>(OutputBlocks.From("x", Captured(run)));
        Assert.AreEqual(before.Heading, now.Heading);
        CollectionAssert.AreEqual(before.Items.ToArray(), now.Items.ToArray());
    }

    // ---- list projects ----

    [TestMethod]
    public void List_projects_builds_a_list_and_prints_what_it_printed()
    {
        var name = Path.GetFileName(_workspace);
        ProjectManager.Register(new ProjectMetaData
        {
            Success = true, ProjectName = name, ProjectPath = _workspace, Message = "Loaded"
        });
        ProjectManager.CurrentProject = null;
        Func<CommandOutcome> run = () => Run(IntentType.ListProjects, "list projects");

        // The project list is process-wide: other tests' projects are in it too.
        var names = ProjectManager.Projects
            .Where(p => !string.IsNullOrWhiteSpace(p.ProjectName)).Select(p => p.ProjectName).ToArray();

        var list = Single<ListBlock>(Captured(run));
        Assert.AreEqual("Available Projects", list.Heading);
        Assert.AreEqual(ListLayout.Projects, list.Layout);
        CollectionAssert.AreEqual(names, list.Items.ToArray());
        CollectionAssert.Contains(list.Items.ToArray(), name);

        Assert.AreEqual("Available Projects:" + NL + NL + string.Concat(names.Select(n => n + NL)), Console_(run));
    }

    // ---- list methods ----

    [TestMethod]
    public void List_methods_builds_a_list_and_prints_what_it_printed()
    {
        WriteBook();
        Func<CommandOutcome> run = () => Run(IntentType.ListMethods, "list methods of Book", "Book");

        var list = Single<ListBlock>(Captured(run));
        Assert.AreEqual("Methods in Book", list.Heading);
        Assert.AreEqual(ListLayout.Methods, list.Layout);
        CollectionAssert.AreEqual(new[] { "int Read()" }, list.Items.ToArray());

        Assert.AreEqual(NL + "Methods in Book:" + NL + NL + "int Read()" + NL, Console_(run));
    }

    // ---- list deleted classes ----

    [TestMethod]
    public void List_deleted_classes_builds_a_list_and_prints_what_it_printed()
    {
        DeletedClassRegistry.Register(_workspace, "Old", Path.Combine(_workspace, "Old.cs"));
        DeletedClassRegistry.Register(_workspace, "Older", Path.Combine(_workspace, "Older.cs"));
        Func<CommandOutcome> run = () => Run(IntentType.ListDeletedClasses, "list deleted classes");
        var entries = DeletedClassRegistry.GetAll(_workspace)
            .Select(i => $"{i.ClassName}  |  {i.DeletedAt.ToLocalTime():g}").ToArray();

        var list = Single<ListBlock>(Captured(run));
        Assert.AreEqual("Deleted Classes", list.Heading);
        Assert.AreEqual(ListLayout.DeletedClasses, list.Layout);
        CollectionAssert.AreEqual(entries, list.Items.ToArray());

        var printed = NL + "Deleted Classes" + NL + Rule26 + NL + string.Join(NL, entries) + NL;
        Assert.AreEqual(printed, Console_(run));
        Assert.AreEqual(DeletedClassListingService.GetDeletedClasses(_workspace) + NL, printed);
    }

    [TestMethod]
    public void List_deleted_classes_is_one_coloured_write_as_it_was()
    {
        DeletedClassRegistry.Register(_workspace, "Old", Path.Combine(_workspace, "Old.cs"));
        var listing = DeletedClassListingService.GetDeletedClasses(_workspace);

        // What Output.Line(listing) printed under ANSI before the change: one write of the whole
        // listing. Plain has no colour, so the comparison is with the text it wrapped.
        string old;
        var previous = Console.Out;
        using (var writer = new StringWriter())
        {
            Console.SetOut(writer);
            try
            {
                using (Output.UseTransport(ColourTransport.Ansi))
                    Output.Line(listing);
            }
            finally
            {
                Console.SetOut(previous);
            }

            old = writer.ToString();
        }

        Assert.AreEqual(old,
            Console_(() => Run(IntentType.ListDeletedClasses, "list deleted classes"), ColourTransport.Ansi));
    }

    [TestMethod]
    public void No_deleted_classes_is_still_a_plain_line()
    {
        Func<CommandOutcome> run = () => Run(IntentType.ListDeletedClasses, "list deleted classes");

        Assert.AreEqual(new MessageBlock(OutputRole.Plain, "No deleted classes found."), Single<MessageBlock>(Captured(run)));
        Assert.AreEqual("No deleted classes found." + NL, Console_(run));
    }

    // ---- show validation ----

    [TestMethod]
    public void Show_validation_builds_a_numbered_table_and_prints_what_it_printed()
    {
        WriteBook();
        ValidationRegistry.Add("Book", new RequiredRule("Title"));
        ValidationRegistry.Add("Book", new RequiredRule("Pages"));
        Func<CommandOutcome> run = () => Run(IntentType.ShowValidation, "show validation for Book", "Book");

        var table = Single<TableBlock>(Captured(run));
        Assert.AreEqual("Validation rules for Book", table.Heading);
        CollectionAssert.AreEqual(new[] { "1. Title is required", "2. Pages is required" }, Rows(table));

        Assert.AreEqual(
            "Validation rules for Book:" + NL + "  1. Title is required" + NL + "  2. Pages is required" + NL,
            Console_(run));
    }

    // ---- show learning ----

    [TestMethod]
    public void Show_learning_builds_a_list_and_prints_what_it_printed()
    {
        LearnedIntentStore.Current.Reinforce("show my widgets", IntentType.ListClasses);
        var entry = LearnedIntentStore.Current.Entries.Single();
        var line = $"{entry.Intent,-22} conf={entry.Confidence:0.00} " +
                   $"(+{entry.SuccessCount}/-{entry.FailureCount})  [{entry.Signature}]";
        Func<CommandOutcome> run = () => Run(IntentType.ShowLearning, "show learning");

        var list = Single<ListBlock>(Captured(run));
        Assert.AreEqual("Learned commands", list.Heading);
        CollectionAssert.AreEqual(new[] { line }, list.Items.ToArray());

        Assert.AreEqual(NL + "Learned commands" + NL + Rule32 + NL + line + NL + NL, Console_(run));
    }

    // ---- Output helpers ----

    [TestMethod]
    public void Each_helper_adds_its_block_inside_a_scope_and_nothing_reaches_the_console()
    {
        CommandOutput output;
        var text = Console_(() =>
        {
            using (CommandOutput.Capture(out output))
            {
                Output.Code("A", "class A { }");
                Output.Table("T", ["Type", "Name"], [["int", "Id"]]);
                Output.List("L", ["x"], ListLayout.Projects);
            }

            Assert.HasCount(3, output.Blocks);
            Assert.IsInstanceOfType<CodeBlock>(output.Blocks[0]);
            Assert.IsInstanceOfType<TableBlock>(output.Blocks[1]);
            Assert.AreEqual(ListLayout.Projects, ((ListBlock)output.Blocks[2]).Layout);
            return CommandOutcome.Succeeded;
        });

        Assert.AreEqual(string.Empty, text);
    }
}
