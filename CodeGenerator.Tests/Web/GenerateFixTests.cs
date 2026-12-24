using System.Reflection;
using AppScaffolding;
using AppScaffolding.Targets;
using Bunit;
using CodeGenerationEngine.Helper;
using CodeGenerator.App;
using CodeGenerator.BuildFix;
using CodeGenerator.Web.Components.Stages;
using CodeGenerator.Web.Workflow;
using DomainDiscovery.Model;
using Microsoft.Extensions.DependencyInjection;

namespace CodeGenerator.Tests.Web;

/// <summary>
/// The Generate stage offers to fix a failed build, runs the fixer, and shows what came of it.
/// </summary>
/// <remarks>
/// The build is a fake (the <see cref="BuildRunner"/> seam) so a red build costs no minute and is
/// the same every run; the project is still really written, under C:\cg-t\ for the MAX_PATH reason
/// <c>GenerateAddOnlyTests</c> gives. A real red build on the page is a live check, not a unit test.
/// </remarks>
[TestClass]
public class GenerateFixTests
{
    private const string OneError = @"Models\Customer.cs(3,5): error CS1002: ; expected";
    private const string TwoErrors = OneError + "\n" + @"Models\Customer.cs(4,5): error CS1002: ; expected";

    /// <summary>How long a page may take to show something. Only a failure waits this long.</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(90);

    /// <summary>
    /// How long a fake fixer stays blocked if its test never opens the gate. Longer than the waits
    /// made while it is blocked: on a busy machine 30 seconds passed first, the fixer finished by
    /// itself, and the test found a page that had moved on.
    /// </summary>
    private static readonly TimeSpan GateLimit = TimeSpan.FromMinutes(5);

    private string _root = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(@"C:\cg-t", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A lock on a generated folder, briefly.
        }
    }

    /// <summary>Returns the next result each call, and the last one for ever after.</summary>
    private sealed class FakeBuild(params ProcessResult[] results)
    {
        private int _next;
        public int Calls;

        /// <summary>How long each call took; every call takes 2 seconds when this is empty.</summary>
        public double[] Seconds = [];

        public BuildAttempt Run(string path, Action<string> onLine)
        {
            Calls++;
            var result = results[Math.Min(_next++, results.Length - 1)];
            onLine("build line " + Calls);

            return new BuildAttempt(
                result, TimeSpan.FromSeconds(Seconds.Length == 0 ? 2 : Seconds[Math.Min(Calls - 1, Seconds.Length - 1)]));
        }
    }

    private sealed class FakeFixer : IBuildFixer
    {
        public int Calls;
        public string? Path;
        public ProcessResult? Failed;
        public string EditedBy = "removed the duplicate";
        public Action? Block;
        public Exception? Throw;
        public volatile bool Returned;
        public bool Unchecked;
        public bool ReturnOriginal;

        public FixOutcome Fix(string p, ProcessResult failed, Func<ProcessResult> rebuild, Action<string> progress, CancellationToken ct = default)
        {
            try
            {
                return FixCore(p, failed, rebuild, progress);
            }
            finally
            {
                Returned = true;
            }
        }

        private FixOutcome FixCore(string p, ProcessResult failed, Func<ProcessResult> rebuild, Action<string> progress)
        {
            Interlocked.Increment(ref Calls);
            Path = p;
            Failed = failed;
            progress($"Fixed CS1002 (rule) in {p}\\Models\\Customer.cs");
            Block?.Invoke();

            if (Throw is not null)
                throw Throw;

            if (Unchecked)
            {
                return new FixOutcome(
                    false, 1, [new FixEdit(@"Models\Customer.cs", EditedBy, 1)], [], [], failed, BuildChecked: false);
            }

            var last = rebuild();

            // Every round undone: the build the user is left with is the one the fix started from.
            if (ReturnOriginal)
            {
                return new FixOutcome(
                    false, 1, [new FixEdit(@"Models\Customer.cs", EditedBy, 1) { Reverted = true }],
                    BuildDiagnostics.Parse(failed, p), [], failed);
            }

            var green = BuildReport.Succeeded(last);

            return new FixOutcome(
                green, 1, [new FixEdit(@"Models\Customer.cs", EditedBy, 1)],
                green ? [] : BuildDiagnostics.Parse(last, p), [], last);
        }
    }

    [TestMethod]
    public void A_fix_that_stopped_with_no_build_to_trust_keeps_the_session_build_and_says_so()
    {
        var build = new FakeBuild(Red(OneError));
        var page = Written(new FakeFixer { Unchecked = true }, build);
        using var _ = page.Context;
        var before = page.Session.Generated;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(
            () => StringAssert.Contains(FixReport(page.Cut), BuildFixReport.NotRechecked), WaitLimit);

        Assert.AreSame(before, page.Session.Generated, "the old errors are not stored as the current build");
        Assert.DoesNotContain("The build still fails", FixReport(page.Cut));
        Assert.HasCount(1, page.Cut.FindAll(".fix-stale"));
        Assert.HasCount(1, page.Cut.FindAll("button.fix-yes"), "the user can try again");
        Assert.AreEqual(1, build.Calls);
    }

    [TestMethod]
    public void The_time_shown_belongs_to_the_build_that_is_shown_after_every_round_was_undone()
    {
        var build = new FakeBuild(Red(OneError), Red(TwoErrors)) { Seconds = [3, 9] };
        var page = Written(new FakeFixer { ReturnOriginal = true }, build);
        using var _ = page.Context;

        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.StartsWith("Build FAILED (3.0s)")));

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "Nothing was kept"), WaitLimit);

        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.StartsWith("Build FAILED (3.0s)")), string.Join(" | ", ReportLines(page.Cut)));
        Assert.IsFalse(ReportLines(page.Cut).Any(l => l.Contains("9.0s")));
    }

    [TestMethod]
    public void The_disposed_flag_is_volatile_because_the_fixer_thread_reads_it()
    {
        var field = typeof(GenerateStage).GetField("_disposed", BindingFlags.NonPublic | BindingFlags.Instance);

        Assert.IsNotNull(field);
        Assert.Contains(typeof(System.Runtime.CompilerServices.IsVolatile), field.GetRequiredCustomModifiers());
    }

    private static ProcessResult Red(string text) => new(1, text, string.Empty, false);

    private static readonly ProcessResult Green = new(0, "Build succeeded.", string.Empty, false);

    private sealed record Page(
        IRenderedComponent<GenerateStage> Cut, BuildSession Session, StageNavigation Nav, BunitContext Context);

    /// <summary>A page whose write button has been pressed and whose first build has finished.</summary>
    private Page Written(FakeFixer? fixer, FakeBuild build, BuildSession? given = null, bool addNew = false,
        Func<IServiceProvider, BuildRunner>? runnerFactory = null)
    {
        var context = new BunitContext();

        // Transient, so a factory is asked again on every use (a singleton would be cached).
        if (runnerFactory is not null)
            context.Services.AddTransient(runnerFactory);
        else
            context.Services.AddSingleton<BuildRunner>(build.Run);

        if (fixer is not null)
            context.Services.AddSingleton<IBuildFixer>(fixer);

        var session = given ?? NewSession();
        var nav = new StageNavigation();
        var cut = context.Render<GenerateStage>(p => p
            .Add(c => c.Session, session)
            .Add(c => c.Navigation, nav)
            .Add(c => c.OnAdvance, () => { }));

        cut.Find("button.write").Click();

        // The collision is decided before the first await, so the question is already on screen.
        if (addNew)
            cut.Find("button.overwrite-add").Click();
        else if (cut.FindAll("button.overwrite-yes").Count > 0)
            cut.Find("button.overwrite-yes").Click();

        // A real scaffold on a loaded machine: a long cap, never a tight one.
        cut.WaitForAssertion(
            () => Assert.IsNotNull(session.Generated), TimeSpan.FromMinutes(5));

        return new Page(cut, session, nav, context);
    }

    private BuildSession NewSession(AppCustomization? customization = null)
    {
        customization ??= AppCustomization.Default;
        var session = new BuildSession("a shop", _root, AppCustomization.Default);
        session.SetTarget(new WpfTarget());
        session.Advance();
        session.SetNoData();
        session.Advance();
        session.SetCustomization(customization);
        session.Advance();

        var model = new CandidateDomainModel();
        var entity = new CandidateEntity { Name = "Customer", Provenance = Provenance.Wiki };
        entity.Fields.Add(new CandidateField { Name = "Title", Type = "string", Provenance = Provenance.Wiki });
        model.Entities.Add(entity);
        session.SetModel(model);

        while (session.Current != BuildStage.Generate)
            session.Advance();

        return session;
    }

    private static string FixReport(IRenderedComponent<GenerateStage> cut) => cut.Find("pre.fix-report").TextContent;

    private static IEnumerable<string> ReportLines(IRenderedComponent<GenerateStage> cut)
        => cut.FindAll("p.report-line").Select(p => p.TextContent);

    [TestMethod]
    public void A_failed_parsable_build_offers_the_fix_in_the_shared_words()
    {
        var page = Written(new FakeFixer(), new FakeBuild(Red(OneError)));
        using var _ = page.Context;

        Assert.AreEqual("The build failed with 1 error. Fix them?", page.Cut.Find(".fix-question").TextContent.Trim());
        Assert.AreEqual("Yes, fix them", page.Cut.Find("button.fix-yes").TextContent.Trim());
        Assert.AreEqual("No, leave them", page.Cut.Find("button.fix-no").TextContent.Trim());
        Assert.HasCount(1, page.Cut.FindAll(".fix-offer"));
    }

    [TestMethod]
    public void The_title_counts_the_errors()
    {
        var page = Written(new FakeFixer(), new FakeBuild(Red(TwoErrors)));
        using var _ = page.Context;

        Assert.AreEqual("The build failed with 2 errors. Fix them?", page.Cut.Find(".fix-question").TextContent.Trim());
    }

    [TestMethod]
    public void No_fixer_registered_means_no_offer()
    {
        var page = Written(null, new FakeBuild(Red(OneError)));
        using var _ = page.Context;

        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"));
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.Contains("CS1002")), "the errors are still shown");
    }

    [TestMethod]
    public void A_green_build_offers_nothing()
    {
        var page = Written(new FakeFixer(), new FakeBuild(Green));
        using var _ = page.Context;

        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"));
    }

    [TestMethod]
    public void A_timed_out_build_offers_nothing()
    {
        var page = Written(new FakeFixer(), new FakeBuild(new ProcessResult(1, OneError, string.Empty, true)));
        using var _ = page.Context;

        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"));
    }

    [TestMethod]
    public void A_red_build_with_no_readable_error_offers_nothing()
    {
        var page = Written(new FakeFixer(), new FakeBuild(Red("MSBuild could not start")));
        using var _ = page.Context;

        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"));
    }

    [TestMethod]
    public void A_red_build_and_a_still_red_fix_are_failed_steps_not_ticked_ones()
    {
        var page = Written(new FakeFixer(), new FakeBuild(Red(OneError), Red(OneError)));
        using var _ = page.Context;

        Assert.IsTrue(
            page.Cut.FindAll("li.step-failed").Any(li => li.TextContent.StartsWith("The compiler reported problems")),
            page.Cut.Find(".progress").OuterHtml);
        Assert.IsFalse(page.Cut.FindAll("li.step-done").Any(li => li.TextContent.StartsWith("The compiler")));
        Assert.IsTrue(page.Cut.FindAll("li.step-done").Any(li => li.TextContent.StartsWith("Wrote")));

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(
            () => Assert.IsTrue(page.Cut.FindAll("li.step-failed")
                .Any(li => li.TextContent.Trim() == "The compiler still reports problems after the fix")),
            WaitLimit);
        Assert.IsFalse(page.Cut.FindAll("li.step-done").Any(li => li.TextContent.StartsWith("The compiler")));
    }

    [TestMethod]
    public void Writing_is_refused_while_a_fix_runs_on_the_same_folder()
    {
        using var context = new BunitContext();
        var build = new FakeBuild(Green);
        context.Services.AddSingleton<BuildRunner>(build.Run);
        context.Services.AddSingleton<IBuildFixer>(new FakeFixer());
        var session = NewSession();
        var folder = GenerateStep.FolderFor(session, GenerateStep.NameFor(session), new WpfTarget());
        var cut = context.Render<GenerateStage>(p => p
            .Add(c => c.Session, session)
            .Add(c => c.Navigation, new StageNavigation())
            .Add(c => c.OnAdvance, () => { }));

        Assert.IsTrue(FixLocks.TryEnter(folder, LockPurpose.Fix, out _), "the test plays the other page's running fix");

        try
        {
            cut.Find("button.write").Click();

            Assert.AreEqual("A fix is already running for this app. Wait for it to finish.", cut.Find(".fix-running").TextContent.Trim());
            Assert.IsNull(session.Generated);
            Assert.AreEqual(0, build.Calls);
            Assert.IsFalse(Directory.Exists(folder), "nothing was written");
            Assert.HasCount(1, cut.FindAll("button.write"), "the user can try again later");
        }
        finally
        {
            FixLocks.Leave(folder);
        }

        // Once the fix is done, writing works and the lock is not left held.
        cut.Find("button.write").Click();
        cut.WaitForAssertion(() => Assert.IsNotNull(session.Generated), TimeSpan.FromMinutes(5));
        Assert.HasCount(0, cut.FindAll(".fix-running"));
        Assert.IsTrue(FixLocks.TryEnter(folder, LockPurpose.Fix, out _), "the write released its hold on the folder");
        FixLocks.Leave(folder);
    }

    [TestMethod]
    public void A_locked_exe_offers_no_fix_and_says_to_stop_the_app()
    {
        const string locked =
            @"C:\Program Files\dotnet\sdk\10.0.100\Microsoft.Common.CurrentVersion.targets(4975,5): error MSB3027: Could not copy ""obj\Debug\App.exe"" to ""bin\Debug\App.exe"". The file is locked by: ""App (1234)""";
        var page = Written(new FakeFixer(), new FakeBuild(Red(locked)));
        using var _ = page.Context;

        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"));
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l == BuildFixReport.LockedOutput), string.Join(" | ", ReportLines(page.Cut)));
    }

    [TestMethod]
    public void No_hides_the_offer_and_keeps_the_errors_and_never_calls_the_fixer()
    {
        var fixer = new FakeFixer();
        var page = Written(fixer, new FakeBuild(Red(OneError)));
        using var _ = page.Context;

        page.Cut.Find("button.fix-no").Click();

        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"));
        Assert.AreEqual(0, fixer.Calls);
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.Contains("Build FAILED") && l.Contains("1 error")));
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.Contains("CS1002")));
        Assert.IsFalse(page.Session.Generated!.BuildSucceeded);
    }

    [TestMethod]
    public void Yes_runs_the_fixer_once_and_a_green_rebuild_unlocks_the_next_step()
    {
        var fixer = new FakeFixer();
        var build = new FakeBuild(Red(OneError), Green);
        var page = Written(fixer, build);
        using var _ = page.Context;
        var project = page.Session.Generated!.Scaffold.ProjectPath;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => Assert.IsTrue(page.Session.Generated!.BuildSucceeded), WaitLimit);
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "The build now succeeds"));

        Assert.AreEqual(1, fixer.Calls);
        Assert.AreEqual(project, fixer.Path);
        Assert.AreEqual(OneError, fixer.Failed!.StandardOutput);
        Assert.AreEqual(2, build.Calls, "the first build and one rebuild");

        var lines = FixReport(page.Cut).Split('\n');
        Assert.AreEqual("The build now succeeds with 1 edit kept.", lines[0]);
        Assert.AreEqual(@"  Edited Models\Customer.cs: removed the duplicate", lines[1]);

        var outcome = new FixOutcome(
            true, 1, [new FixEdit(@"Models\Customer.cs", "removed the duplicate", 1)], [], [], Green);
        CollectionAssert.AreEqual(BuildFixReport.Lines(outcome, project).ToList(), lines, "same words as the console");

        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"));
        Assert.IsFalse(ReportLines(page.Cut).Any(l => l.Contains("CS1002")), "the old red result is gone");
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.StartsWith("Build succeeded (2.0s)")));
        Assert.IsTrue(page.Nav.HasStep, "the box offers the way on again");
        Assert.IsTrue(GenerateStep.CanRun(page.Session.Generated, page.Session.Target!));
        Assert.AreEqual("build line 2", page.Session.Generated!.BuildLog, "the run stage parses ONLY the rebuild");
        Assert.AreEqual("build line 2", page.Cut.Find("pre.build-log").TextContent, "only the green rebuild is shown");
    }

    private const string StubWarning = "declares ValidateCustom in the shape emitted before";

    /// <summary>A session whose project already holds an old-form stub, so the write warns about it.</summary>
    private BuildSession SessionWithStaleStub()
    {
        var session = NewSession();
        var folder = GenerateStep.FolderFor(session, GenerateStep.NameFor(session), new WpfTarget());
        var stub = Path.Combine(folder, "Validation", "CustomerValidator.Custom.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(stub)!);
        File.WriteAllText(
            stub,
            "using System.Collections.Generic;\nnamespace X.Validation;\npublic sealed partial class CustomerValidator\n{\n"
            + "    partial void ValidateCustom(Customer item, List<string> errors)\n    {\n    }\n}\n");

        return session;
    }

    [TestMethod]
    public void A_green_fix_clears_the_warning_the_red_log_and_the_problem_step_from_before()
    {
        var page = Written(new FakeFixer(), new FakeBuild(Red(OneError), Green), SessionWithStaleStub());
        using var _ = page.Context;

        // Present BEFORE the fix, so the absences below are not vacuous.
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.Contains(StubWarning)), "the warning is shown first");
        StringAssert.Contains(page.Cut.Markup, "The compiler reported problems");
        StringAssert.Contains(page.Cut.Find("pre.build-log").TextContent, "build line 1");
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.Contains("CS1002")));

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "The build now succeeds"), WaitLimit);

        Assert.IsFalse(ReportLines(page.Cut).Any(l => l.Contains(StubWarning)), "the warning is about a file that is now fixed");
        Assert.DoesNotContain("The compiler reported problems", page.Cut.Markup);
        Assert.DoesNotContain("build line 1", page.Cut.Markup);
        Assert.DoesNotContain("--- fixing the build errors ---", page.Cut.Markup);
        StringAssert.Contains(page.Cut.Markup, "Compiled after the fix");
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.StartsWith("Build succeeded")));
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.StartsWith("Generated project at")), "what is still true stays");
    }

    [TestMethod]
    public void A_still_red_fix_keeps_the_warning_and_the_log_from_before()
    {
        var page = Written(new FakeFixer(), new FakeBuild(Red(OneError), Red(TwoErrors)), SessionWithStaleStub());
        using var _ = page.Context;

        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.Contains(StubWarning)), "the warning is shown first");

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "Partly fixed"), WaitLimit);

        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.Contains(StubWarning)));
        StringAssert.Contains(page.Cut.Markup, "The compiler reported problems");
        StringAssert.Contains(page.Cut.Find("pre.build-log").TextContent, "build line 1");
        StringAssert.Contains(page.Cut.Find("pre.build-log").TextContent, "build line 2");
    }

    [TestMethod]
    public void A_still_red_rebuild_shows_what_remains_and_offers_another_try()
    {
        var fixer = new FakeFixer();
        var page = Written(fixer, new FakeBuild(Red(OneError), Red(TwoErrors)));
        using var _ = page.Context;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "Partly fixed"), WaitLimit);

        var lines = FixReport(page.Cut).Split('\n');
        Assert.AreEqual("Partly fixed: 1 edit kept.", lines[0]);
        Assert.AreEqual("The build still fails: 2 errors remain.", lines[1]);
        Assert.IsTrue(ReportLines(page.Cut).Any(l => l.Contains("2 errors") && l.StartsWith("Build FAILED")));
        Assert.IsFalse(page.Session.Generated!.BuildSucceeded);
        Assert.IsFalse(GenerateStep.CanRun(page.Session.Generated, page.Session.Target!));
        Assert.AreEqual("The build failed with 2 errors. Fix them?", page.Cut.Find(".fix-question").TextContent.Trim());
    }

    [TestMethod]
    public void A_fixer_that_throws_gives_one_plain_line_and_still_offers_the_fix_again()
    {
        var fixer = new FakeFixer { Throw = new InvalidOperationException("secret C:\\x\\y.cs") };
        var page = Written(fixer, new FakeBuild(Red(OneError), Green));
        using var _ = page.Context;
        var before = page.Session.Generated;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "The fix could not finish"), WaitLimit);

        Assert.AreEqual(
            "The fix could not finish (InvalidOperationException). The errors above are from before the fix; check the project files.",
            FixReport(page.Cut));
        Assert.DoesNotContain("secret", page.Cut.Markup);
        Assert.AreEqual("The build failed with 1 error. Fix them?", page.Cut.Find(".fix-question").TextContent.Trim());
        Assert.AreSame(before, page.Session.Generated, "the old failed build is still the session's");
        Assert.AreEqual(1, fixer.Calls);

        fixer.Throw = null;
        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => Assert.IsTrue(page.Session.Generated!.BuildSucceeded), WaitLimit);
        Assert.AreEqual(2, fixer.Calls);
    }

    [TestMethod]
    public async Task A_second_click_while_the_fix_runs_does_not_start_a_second_fixer()
    {
        using var gate = new ManualResetEventSlim();
        var fixer = new FakeFixer { Block = () => gate.Wait(GateLimit) };
        var page = Written(fixer, new FakeBuild(Red(OneError), Green));
        using var _ = page.Context;
        var handler = typeof(GenerateStage).GetMethod("FixErrors", BindingFlags.NonPublic | BindingFlags.Instance)!;

        var first = page.Cut.InvokeAsync(() => (Task)handler.Invoke(page.Cut.Instance, null)!);
        page.Cut.WaitForState(() => fixer.Calls == 1, WaitLimit);
        await page.Cut.InvokeAsync(() => (Task)handler.Invoke(page.Cut.Instance, null)!);

        Assert.AreEqual(1, fixer.Calls);
        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"), "no buttons while it runs");
        Assert.IsFalse(page.Nav.HasStep, "the box offers no way on while it runs");

        gate.Set();
        await first;
        Assert.AreEqual(1, fixer.Calls);
    }

    [TestMethod]
    public async Task Progress_is_shown_while_the_fixer_runs_and_the_path_is_cleaned()
    {
        using var gate = new ManualResetEventSlim();
        var fixer = new FakeFixer { Block = () => gate.Wait(GateLimit) };
        var page = Written(fixer, new FakeBuild(Red(OneError), Green));
        using var _ = page.Context;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(
            () => Assert.AreEqual("Fixed CS1002 (rule) in Models\\Customer.cs", FixReport(page.Cut)),
            WaitLimit);

        gate.Set();
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "The build now succeeds"), WaitLimit);
        await Task.CompletedTask;
    }

    [TestMethod]
    public void Report_text_is_shown_as_text_not_markup()
    {
        var fixer = new FakeFixer { EditedBy = "<b>bold</b> & <img src=x>" };
        var page = Written(fixer, new FakeBuild(Red(OneError), Green));
        using var _ = page.Context;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "The build now succeeds"), WaitLimit);

        Assert.HasCount(0, page.Cut.FindAll("pre.fix-report b"));
        Assert.HasCount(0, page.Cut.FindAll("pre.fix-report img"));
        StringAssert.Contains(FixReport(page.Cut), "<b>bold</b> & <img src=x>");
    }

    [TestMethod]
    public async Task Leaving_the_page_mid_fix_still_records_the_result_and_throws_nothing()
    {
        using var gate = new ManualResetEventSlim();
        var fixer = new FakeFixer { Block = () => gate.Wait(GateLimit) };
        var page = Written(fixer, new FakeBuild(Red(OneError), Green));
        var unobserved = new List<Exception>();
        EventHandler<UnobservedTaskExceptionEventArgs> watch = (_, e) => unobserved.Add(e.Exception);
        TaskScheduler.UnobservedTaskException += watch;

        // The session says when the result is recorded: no polling, no sleeping.
        var recorded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Session.Changed += () =>
        {
            if (page.Session.Generated is { BuildSucceeded: true })
                recorded.TrySetResult();
        };

        try
        {
            page.Cut.Find("button.fix-yes").Click();
            page.Cut.WaitForState(() => fixer.Calls == 1, WaitLimit);

            page.Context.Dispose();
            gate.Set();

            await recorded.Task.WaitAsync(WaitLimit);

            GC.Collect();
            GC.WaitForPendingFinalizers();

            Assert.IsTrue(page.Session.Generated!.BuildSucceeded, "the fix changed files; the session must know");
            Assert.IsEmpty(unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= watch;
        }
    }

    [TestMethod]
    public void A_reloaded_page_with_a_red_build_shows_no_offer_and_says_why()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IBuildFixer>(new FakeFixer());

        var session = NewSession();
        var scaffold = GenerateStep.Scaffold(session, GenerateStep.NameFor(session), session.Target!, PersistenceKind.Json);
        session.SetGenerated(new GeneratedApp(scaffold, "log", BuildSucceeded: false));

        var cut = context.Render<GenerateStage>(p => p
            .Add(c => c.Session, session)
            .Add(c => c.Navigation, new StageNavigation()));

        Assert.HasCount(0, cut.FindAll(".fix-offer"));
        Assert.IsTrue(ReportLines(cut).Contains(
            "It did not compile. "
            + "A fix is offered only straight after a build, so it is not offered again on a reloaded page."));
    }

    /// <summary>
    /// Coming back to a Generate stage that already ran shows the import notes again.
    /// </summary>
    /// <remarks>
    /// They were said only while writing, so going back to the stage dropped the renumbering note
    /// and the dropped-column note while the stale-file and stub notes beside them came back.
    /// </remarks>
    [TestMethod]
    public void A_revisited_page_repeats_the_import_notes()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IBuildFixer>(new FakeFixer());

        var session = NewSession();

        var order = new CandidateEntity { Name = "Order", Provenance = Provenance.Wiki };
        order.Fields.Add(new CandidateField { Name = "Customer", Type = "string", Provenance = Provenance.Wiki });
        order.Fields.Add(new CandidateField { Name = "CustomerId", Type = "int", Provenance = Provenance.Wiki });
        order.Relationships.Add(new CandidateRelationship { Target = "Customer", Role = "ManyToOne" });
        session.Model!.Entities.Add(order);

        const string renumbered = "Customer.Id was renumbered from 1 because the file's ids repeat.";
        session.SetImportedData(new ImportedData(
            new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>
            {
                ["Customer"] = [new Dictionary<string, string?> { ["Title"] = "Acme" }],
            },
            [renumbered]));

        var scaffold = GenerateStep.Scaffold(session, GenerateStep.NameFor(session), session.Target!, PersistenceKind.Json);
        session.SetGenerated(new GeneratedApp(scaffold, "log", BuildSucceeded: true));

        var cut = context.Render<GenerateStage>(p => p
            .Add(c => c.Session, session)
            .Add(c => c.Navigation, new StageNavigation()));

        var lines = ReportLines(cut).ToList();

        CollectionAssert.Contains(lines, renumbered);
        CollectionAssert.Contains(
            lines, "Order.Customer (text) was replaced by the link to Customer; its values were not kept.");
    }

    [TestMethod]
    public void A_change_during_the_fix_keeps_the_stale_app_from_coming_back()
    {
        using var gate = new ManualResetEventSlim();
        var fixer = new FakeFixer { Block = () => gate.Wait(GateLimit) };
        var page = Written(fixer, new FakeBuild(Red(OneError), Green));
        using var _ = page.Context;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForState(() => fixer.Calls == 1, WaitLimit);

        page.Session.ModelEdited();
        var stage = page.Session.StateOf(BuildStage.Generate);
        Assert.IsNull(page.Session.Generated);

        gate.Set();
        page.Cut.WaitForAssertion(
            () => Assert.AreEqual(
                "The app was changed while the fix ran, so its result was not kept.", FixReport(page.Cut)),
            WaitLimit);

        Assert.IsNull(page.Session.Generated, "the stale app must not be written back");
        Assert.AreEqual(stage, page.Session.StateOf(BuildStage.Generate));
        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"));
    }

    [TestMethod]
    public async Task A_change_then_a_closed_page_still_writes_nothing()
    {
        using var gate = new ManualResetEventSlim();
        var fixer = new FakeFixer { Block = () => gate.Wait(GateLimit) };
        var page = Written(fixer, new FakeBuild(Red(OneError), Green));
        var handler = typeof(GenerateStage).GetMethod("FixErrors", BindingFlags.NonPublic | BindingFlags.Instance)!;

        // The stage's own work, as a task: awaiting it is the completion signal, no waiting for silence.
        var work = page.Cut.InvokeAsync(() => (Task)handler.Invoke(page.Cut.Instance, null)!);
        page.Cut.WaitForState(() => fixer.Calls == 1, WaitLimit);

        page.Session.ModelEdited();
        page.Context.Dispose();
        gate.Set();

        await work.WaitAsync(WaitLimit);

        Assert.IsTrue(fixer.Returned);
        Assert.IsNull(page.Session.Generated, "the stale app came back");
    }

    [TestMethod]
    public async Task A_throw_before_the_fixer_starts_still_releases_the_lock_and_the_flag()
    {
        var build = new FakeBuild(Red(OneError), Green);
        var armed = false;
        var page = Written(
            new FakeFixer(), build,
            runnerFactory: _ => armed ? throw new InvalidOperationException("no runner") : build.Run);
        using var _ = page.Context;
        var project = page.Session.Generated!.Scaffold.ProjectPath;
        var handler = typeof(GenerateStage).GetMethod("FixErrors", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var flag = typeof(GenerateStage).GetField("_fixing", BindingFlags.NonPublic | BindingFlags.Instance)!;

        armed = true;
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => page.Cut.InvokeAsync(() => (Task)handler.Invoke(page.Cut.Instance, null)!));

        Assert.IsFalse((bool)flag.GetValue(page.Cut.Instance)!, "the page must not stay busy");
        Assert.IsTrue(FixLocks.TryEnter(project, LockPurpose.Fix, out var _), "the project lock must be free");
        FixLocks.Leave(project);
    }

    [TestMethod]
    public void After_a_throw_the_offer_says_the_errors_may_be_old_and_the_next_Yes_reads_them_again()
    {
        var fixer = new FakeFixer { Throw = new InvalidOperationException("boom") };
        var build = new FakeBuild(Red(OneError), Red(TwoErrors), Green);
        var page = Written(fixer, build);
        using var _ = page.Context;

        Assert.HasCount(0, page.Cut.FindAll(".fix-stale"), "no warning before any throw");

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(page.Cut), "The fix could not finish"), WaitLimit);

        Assert.AreEqual(1, build.Calls, "a throw runs no build");
        Assert.AreEqual(
            "The errors listed may be out of date, because files may have changed.",
            page.Cut.Find(".fix-stale").TextContent.Trim());

        fixer.Throw = null;
        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => Assert.IsTrue(page.Session.Generated!.BuildSucceeded), WaitLimit);

        Assert.AreEqual(2, fixer.Calls);
        Assert.AreEqual(3, build.Calls, "first build, one fresh read of the errors, one rebuild");
        Assert.AreEqual(TwoErrors, fixer.Failed!.StandardOutput, "the fixer got the fresh errors");
        Assert.HasCount(0, page.Cut.FindAll(".fix-stale"));
    }

    [TestMethod]
    public void A_timed_out_rebuild_keeps_the_build_log_of_the_build_the_session_holds()
    {
        var timedOut = new ProcessResult(1, OneError, string.Empty, true);
        var page = Written(new FakeFixer(), new FakeBuild(Red(OneError), timedOut));
        using var _ = page.Context;
        var before = page.Session.Generated!.BuildLog;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(
            () => Assert.IsTrue(ReportLines(page.Cut).Any(l => l.StartsWith("Build timed out"))),
            WaitLimit);

        Assert.AreEqual(before, page.Session.Generated!.BuildLog, "not the partial log of the timed-out rebuild");
        Assert.AreEqual("build line 1", before);
    }

    [TestMethod]
    public void Two_pages_fixing_one_project_run_one_fixer()
    {
        using var gate = new ManualResetEventSlim();
        var first = new FakeFixer { Block = () => gate.Wait(GateLimit) };
        var second = new FakeFixer();
        var a = Written(first, new FakeBuild(Red(OneError), Green));
        using var contextA = a.Context;
        var b = Written(second, new FakeBuild(Red(OneError), Green));
        using var contextB = b.Context;

        Assert.AreEqual(a.Session.Generated!.Scaffold.ProjectPath, b.Session.Generated!.Scaffold.ProjectPath);

        a.Cut.Find("button.fix-yes").Click();
        a.Cut.WaitForState(() => first.Calls == 1, WaitLimit);

        b.Cut.Find("button.fix-yes").Click();

        Assert.AreEqual("A fix is already running for this app. Wait for it to finish.", FixReport(b.Cut));
        Assert.AreEqual(0, second.Calls);
        Assert.HasCount(1, b.Cut.FindAll(".fix-offer"), "its own offer stays");

        gate.Set();
        a.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(a.Cut), "The build now succeeds"), WaitLimit);

        b.Cut.Find("button.fix-yes").Click();
        b.Cut.WaitForAssertion(() => StringAssert.StartsWith(FixReport(b.Cut), "The build now succeeds"), WaitLimit);
        Assert.AreEqual(1, second.Calls, "the lock was released");
    }

    /// <summary>Page A writing the project, held inside its build until the gate opens.</summary>
    private (IRenderedComponent<GenerateStage> Cut, BuildSession Session, BunitContext Context) WritingPage(
        ManualResetEventSlim entered, ManualResetEventSlim gate)
    {
        var context = new BunitContext();
        context.Services.AddSingleton<BuildRunner>((path, onLine) =>
        {
            entered.Set();
            gate.Wait(TimeSpan.FromSeconds(60));
            return new BuildAttempt(Green, TimeSpan.FromSeconds(2));
        });
        context.Services.AddSingleton<IBuildFixer>(new FakeFixer());

        var session = NewSession();
        var cut = context.Render<GenerateStage>(p => p
            .Add(c => c.Session, session)
            .Add(c => c.Navigation, new StageNavigation())
            .Add(c => c.OnAdvance, () => { }));

        cut.Find("button.write").Click();

        if (cut.FindAll("button.overwrite-yes").Count > 0)
            cut.Find("button.overwrite-yes").Click();

        Assert.IsTrue(entered.Wait(TimeSpan.FromMinutes(5)), "page A never reached its build");

        return (cut, session, context);
    }

    [TestMethod]
    public void A_fix_refused_by_another_page_writing_says_the_app_is_being_written()
    {
        var second = new FakeFixer();
        var b = Written(second, new FakeBuild(Red(OneError), Green));
        using var contextB = b.Context;

        using var entered = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        var a = WritingPage(entered, gate);
        using var contextA = a.Context;

        try
        {
            b.Cut.Find("button.fix-yes").Click();

            var report = FixReport(b.Cut);
            StringAssert.Contains(report, "being written or built");
            Assert.IsFalse(report.Contains("A fix is already running", StringComparison.Ordinal), report);
            Assert.AreEqual(0, second.Calls);
        }
        finally
        {
            gate.Set();
        }

        a.Cut.WaitForAssertion(() => Assert.IsTrue(a.Session.Generated?.BuildSucceeded), WaitLimit);
    }

    [TestMethod]
    public void A_write_refused_by_another_page_writing_does_not_say_a_fix_is_running()
    {
        using var entered = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        var a = WritingPage(entered, gate);
        using var contextA = a.Context;

        using var contextB = new BunitContext();
        var build = new FakeBuild(Green);
        contextB.Services.AddSingleton<BuildRunner>(build.Run);
        var session = NewSession();
        var cut = contextB.Render<GenerateStage>(p => p
            .Add(c => c.Session, session)
            .Add(c => c.Navigation, new StageNavigation())
            .Add(c => c.OnAdvance, () => { }));

        try
        {
            cut.Find("button.write").Click();

            if (cut.FindAll("button.overwrite-yes").Count > 0)
                cut.Find("button.overwrite-yes").Click();

            Assert.AreEqual(
                "This app is being written or built on another page. Wait for it to finish.",
                cut.Find(".fix-running").TextContent.Trim());
            Assert.AreEqual(0, build.Calls);
        }
        finally
        {
            gate.Set();
        }

        a.Cut.WaitForAssertion(() => Assert.IsTrue(a.Session.Generated?.BuildSucceeded), WaitLimit);
    }

    [TestMethod]
    public void A_rebuild_that_times_out_after_the_fix_is_reported_honestly()
    {
        var fixer = new FakeFixer();
        var timedOut = new ProcessResult(1, OneError, string.Empty, true);
        var page = Written(fixer, new FakeBuild(Red(OneError), timedOut));
        using var _ = page.Context;

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => Assert.IsTrue(ReportLines(page.Cut).Any(l => l.StartsWith("Build timed out"))), WaitLimit);

        Assert.IsFalse(page.Session.Generated!.BuildSucceeded);
        Assert.IsFalse(GenerateStep.CanRun(page.Session.Generated, page.Session.Target!));
        Assert.IsFalse(FixReport(page.Cut).StartsWith("The build now succeeds", StringComparison.Ordinal));
        Assert.IsFalse(ReportLines(page.Cut).Any(l => l.StartsWith("Build succeeded")));
        Assert.HasCount(0, page.Cut.FindAll(".fix-offer"), "a timeout is not an error list to fix");
    }

    [TestMethod]
    public void The_nologin_variant_offers_and_runs_the_fix_the_same_way()
    {
        var fixer = new FakeFixer();
        var session = NewSession(AppCustomization.Default with { Login = false });
        var page = Written(fixer, new FakeBuild(Red(OneError), Green), session);
        using var _ = page.Context;

        Assert.AreEqual("The build failed with 1 error. Fix them?", page.Cut.Find(".fix-question").TextContent.Trim());

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => Assert.IsTrue(page.Session.Generated!.BuildSucceeded), WaitLimit);
        Assert.AreEqual(1, fixer.Calls);
    }

    [TestMethod]
    public void The_add_only_flow_offers_and_runs_the_fix_the_same_way()
    {
        var session = NewSession();
        var first = GenerateStep.Scaffold(session, GenerateStep.NameFor(session), session.Target!, PersistenceKind.Json);
        Assert.IsTrue(first.Success, first.Message);

        var supplier = new CandidateEntity { Name = "Supplier", Provenance = Provenance.Wiki };
        supplier.Fields.Add(new CandidateField { Name = "Title", Type = "string", Provenance = Provenance.Wiki });
        session.Model!.Entities.Add(supplier);

        var fixer = new FakeFixer();
        var page = Written(fixer, new FakeBuild(Red(OneError), Green), session, addNew: true);
        using var _ = page.Context;

        Assert.AreEqual("The build failed with 1 error. Fix them?", page.Cut.Find(".fix-question").TextContent.Trim());

        page.Cut.Find("button.fix-yes").Click();
        page.Cut.WaitForAssertion(() => Assert.IsTrue(page.Session.Generated!.BuildSucceeded), WaitLimit);
        Assert.AreEqual(first.ProjectPath, fixer.Path);
    }

    /// <remarks>
    /// The report lines carry whole paths with no spaces in them ("Generated test project at
    /// C:\...\HospitalPatientAppointmentScheduling.Tests"), and an unbreakable line that long ran
    /// about 180 px past the panel at 1024 px. Only <c>.fix-report</c> was told it may wrap.
    /// </remarks>
    [TestMethod]
    public void A_report_line_wraps_a_long_path_inside_the_panel()
    {
        var css = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "CodeGenerator", "wwwroot", "workflow.css"));

        css = System.Text.RegularExpressions.Regex.Replace(
            css, @"/\*.*?\*/", string.Empty, System.Text.RegularExpressions.RegexOptions.Singleline);

        var bodies = System.Text.RegularExpressions.Regex.Matches(css, @"([^{}]+)\{([^}]*)\}")
            .Where(m => m.Groups[1].Value.Split(',').Select(x => x.Trim()).Contains(".report-line"))
            .Select(m => m.Groups[2].Value)
            .ToList();

        Assert.IsTrue(
            bodies.Any(b => System.Text.RegularExpressions.Regex.IsMatch(b, @"overflow-wrap\s*:\s*anywhere")),
            "no .report-line rule lets a long path wrap");
    }
}
