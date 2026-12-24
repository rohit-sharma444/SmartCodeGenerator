using Bunit;
using CodeGenerationEngine.Core;
using CodeGenerator.App;
using CodeGenerator.Web.Chat;
using CodeGenerator.Web.Components;
using CodeIntelligence;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CodeGenerator.Tests.Web.Chat;

/// <summary>
/// The page, as a page. What it decides is asserted in <see cref="ValidationAddTests"/> without a
/// renderer; what is here is only what needs one.
/// </summary>
/// <remarks>
/// The target arrives through the query string, and a <c>[SupplyParameterFromQuery]</c> parameter
/// cannot be handed to the renderer directly - bUnit refuses it outright, because in a real app
/// nothing but the URL can supply one. So every test here navigates first and renders second,
/// which is also the only shape that proves the two query names the tree will link with are the
/// names the page reads.
/// </remarks>
[TestClass]
[DoNotParallelize]
public class ValidationPageTests
{
    private string _root = string.Empty;
    private string _file = string.Empty;

    [TestInitialize]
    public void MakeClass()
    {
        ValidationRegistry.Clear();

        _root = Path.Combine(Path.GetTempPath(), "vp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);

        _file = Path.Combine(_root, "Employee.cs");
        File.WriteAllText(_file,
            "namespace Acme\r\n{\r\n    public class Employee\r\n    {\r\n" +
            "        public int Age { get; set; }\r\n    }\r\n}\r\n");
    }

    [TestCleanup]
    public void RemoveRoot()
    {
        ValidationRegistry.Clear();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private BunitContext NewContext()
    {
        var context = new BunitContext();

        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddSingleton(new ChatSession(
            new Workspace(_root, projectPathSet: false), AiLayer.Create(), []));

        return context;
    }

    /// <summary>Renders the page as the tree's link would reach it.</summary>
    private static IRenderedComponent<ValidationPage> Open(
        BunitContext context, string className, string file)
    {
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(
            $"/chat/validation?t=token&class={Uri.EscapeDataString(className)}"
            + $"&file={Uri.EscapeDataString(file)}");

        return context.Render<ValidationPage>();
    }

    [TestMethod]
    public void Lists_the_properties_of_the_class()
    {
        using var context = NewContext();

        var page = Open(context, "Employee", _file);

        StringAssert.Contains(page.Find(".val-props").TextContent, "Age");
    }

    /// <summary>The box had only a placeholder, which is not a name and goes away on the first
    /// key.</summary>
    [TestMethod]
    public void The_rule_box_has_a_name_a_screen_reader_can_read()
    {
        using var context = NewContext();

        var page = Open(context, "Employee", _file);

        Assert.AreEqual("Validation rules, one per line", page.Find("textarea.val-box").GetAttribute("aria-label"));
    }

    [TestMethod]
    public void Says_so_when_the_file_is_outside_the_workspace()
    {
        using var context = NewContext();

        var page = Open(context, "Elsewhere", Path.Combine(Path.GetTempPath(), "Elsewhere.cs"));

        StringAssert.Contains(page.Markup, "outside the loaded workspace");
    }

    /// <summary>
    /// How long an add may take. bUnit's default is one second, and the first add in a process
    /// loads the rule catalog cold - over a second and a half on its own - so whichever add test
    /// ran first failed when this class was run by itself.
    /// </summary>
    private static readonly TimeSpan AddTimeout = TimeSpan.FromSeconds(30);

    [TestMethod]
    public void Names_the_sentence_it_could_not_understand()
    {
        using var context = NewContext();

        var page = Open(context, "Employee", _file);

        // The box binds on oninput, so Change() fires an event it has no handler for.
        page.Find("textarea").Input("Age ought to be sensible");
        page.Find("button.val-add").Click();

        page.WaitForAssertion(() =>
        {
            StringAssert.Contains(page.Find(".val-refused").TextContent, "Age ought to be sensible");
            StringAssert.Contains(page.Markup, "Nothing was written");
        }, AddTimeout);
    }

    [TestMethod]
    public void A_mixed_add_keeps_the_refused_lines_in_the_box()
    {
        // The box was cleared after any success, so a refused line had to be typed again from
        // the list below it.
        using var context = NewContext();

        var page = Open(context, "Employee", _file);

        page.Find("textarea").Input("Age must be at least 18" + Environment.NewLine + "Age ought to be sensible");
        page.Find("button.val-add").Click();

        page.WaitForAssertion(() =>
        {
            StringAssert.Contains(page.Find(".val-existing").TextContent, "Age must be at least 18");
            Assert.AreEqual("Age ought to be sensible", page.Find("textarea").GetAttribute("value"));
        }, AddTimeout);
    }

    [TestMethod]
    public void Lists_the_rule_after_it_is_added()
    {
        using var context = NewContext();

        var page = Open(context, "Employee", _file);

        // The box binds on oninput, so Change() fires an event it has no handler for.
        page.Find("textarea").Input("Age must be at least 18");
        page.Find("button.val-add").Click();

        // The list of what is on the class, not the "added" confirmation: this is the assertion
        // that the page re-read the file rather than just echoing what it was told.
        page.WaitForAssertion(() =>
            StringAssert.Contains(page.Find(".val-existing").TextContent, "Age must be at least 18"), AddTimeout);
        StringAssert.Contains(File.ReadAllText(_file), "// Age must be at least 18");
        Assert.AreEqual(string.Empty, page.Find("textarea").GetAttribute("value") ?? string.Empty);
    }

    /// <summary>
    /// The link back to the chat keeps the session token.
    /// </summary>
    /// <remarks>
    /// The host mints a token per run and 404s any request to /chat without it, so a bare "/chat"
    /// href is a link to a 404 - and the way back is the one part of this page a person is certain
    /// to use.
    /// </remarks>
    [TestMethod]
    public void The_way_back_to_the_chat_carries_the_token()
    {
        using var context = NewContext();

        var page = Open(context, "Employee", _file);

        var href = page.Find("a.val-back").GetAttribute("href");

        Assert.AreEqual("/chat?t=token", href);

        // Only the token. The whole query would put this page's class and file on the chat's own
        // address, which has no parameters for either.
        StringAssert.DoesNotMatch(href!, new System.Text.RegularExpressions.Regex("class=|file="));
    }

    /// <summary>A rule can only be added to the class the page is about.</summary>
    [TestMethod]
    public void Lists_no_property_of_another_type_in_the_file()
    {
        File.WriteAllText(_file,
            "namespace Acme { public class Employee { public int Age { get; set; } } "
            + "public class Payslip { public decimal Gross { get; set; } } }");

        using var context = NewContext();

        var listed = Open(context, "Employee", _file).Find(".val-props").TextContent;

        StringAssert.Contains(listed, "Age");
        Assert.DoesNotContain("Gross", listed);
    }
}
