using Bunit;
using CodeGenerator.App;
using CodeGenerator.Web.Chat;
using CodeGenerator.Web.Components;
using CodeGenerator.Web.Relationships;
using CodeGenerator.Web.Workflow;
using CodeIntelligence;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CodeGenerator.Tests.Web.Chat;

/// <summary>
/// The chat, validation and relationship pages open in the theme the build page's drop-down
/// saved, and the chat page's own drop-down saves to the same place.
/// </summary>
/// <remarks>
/// chat.css keys each theme's colours on the data-theme each page root carries, so the attribute
/// is what these assert: a page that drew without it would open light whatever was chosen.
/// </remarks>
[TestClass]
[DoNotParallelize]
public class ChatThemeTests
{
    private string _root = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "ct-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [TestMethod]
    public void The_chat_page_opens_light_when_nothing_has_been_chosen()
    {
        using var context = ChatContext();

        var page = context.Render<ChatPage>();

        Assert.AreEqual("light", page.Find("div.chat").GetAttribute("data-theme"));
        Assert.AreEqual("light", page.Find("select.strip-theme-choice").GetAttribute("value"));
    }

    [TestMethod]
    [DataRow("dark")]
    [DataRow("contrast")]
    [DataRow("warm")]
    public void The_chat_page_opens_in_the_saved_theme(string theme)
    {
        WorkflowThemeStore.Save(_root, theme);
        using var context = ChatContext();

        var page = context.Render<ChatPage>();

        Assert.AreEqual(theme, page.Find("div.chat").GetAttribute("data-theme"));
        Assert.AreEqual(theme, page.Find("select.strip-theme-choice").GetAttribute("value"));
    }

    [TestMethod]
    public void The_drop_down_offers_the_build_pages_themes_under_a_label()
    {
        using var context = ChatContext();

        var page = context.Render<ChatPage>();

        CollectionAssert.AreEqual(
            WorkflowThemes.All.Select(t => t.Key).ToArray(),
            page.FindAll("select.strip-theme-choice option").Select(o => o.GetAttribute("value")).ToArray());
        CollectionAssert.AreEqual(
            WorkflowThemes.All.Select(t => t.Label).ToArray(),
            page.FindAll("select.strip-theme-choice option").Select(o => o.TextContent.Trim()).ToArray());

        // Wrapped in its label, so the select is named without an id to point a for= at.
        var label = page.Find("label.strip-theme");
        StringAssert.Contains(label.TextContent, "Theme");
        Assert.IsNotNull(label.QuerySelector("select.strip-theme-choice"));
    }

    [TestMethod]
    public void Loading_another_folder_repaints_in_that_folders_theme()
    {
        // The theme lives in the workspace. The page read it once, so after `load B` it stayed in
        // A's theme while "Add validation…" opened B's, and the drop-down saved into B.
        WorkflowThemeStore.Save(_root, "dark");
        var other = Path.Combine(_root, "other");
        Directory.CreateDirectory(other);
        WorkflowThemeStore.Save(other, "warm");
        using var context = ChatContext();
        var session = context.Services.GetRequiredService<ChatSession>();
        var page = context.Render<ChatPage>();
        Assert.AreEqual("dark", page.Find("div.chat").GetAttribute("data-theme"));

        var load = session.Load(other);

        Assert.IsTrue(load.Ok, load.Problem);
        page.WaitForAssertion(() =>
            Assert.AreEqual("warm", page.Find("div.chat").GetAttribute("data-theme")));
    }

    [TestMethod]
    public void Choosing_a_theme_repaints_the_page_and_saves_it_for_the_build_page()
    {
        using var context = ChatContext();
        var page = context.Render<ChatPage>();

        page.Find("select.strip-theme-choice").Change("warm");

        Assert.AreEqual("warm", page.Find("div.chat").GetAttribute("data-theme"));
        Assert.AreEqual("warm", WorkflowThemeStore.Load(_root));
    }

    [TestMethod]
    public void An_unknown_choice_from_the_drop_down_paints_light()
    {
        using var context = ChatContext();
        var page = context.Render<ChatPage>();

        page.Find("select.strip-theme-choice").Change("neon");

        Assert.AreEqual("light", page.Find("div.chat").GetAttribute("data-theme"));
        Assert.AreEqual("light", WorkflowThemeStore.Load(_root));
    }

    [TestMethod]
    public void An_unknown_stored_theme_opens_every_page_light()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".codegen"));
        File.WriteAllText(WorkflowThemeStore.PathFor(_root), """{ "Theme": "neon" }""");

        using (var context = ChatContext())
            Assert.AreEqual("light", context.Render<ChatPage>().Find("div.chat").GetAttribute("data-theme"));

        using (var context = ValidationContext())
            Assert.AreEqual("light", OpenValidation(context).Find("div.val-page").GetAttribute("data-theme"));

        using (var context = RelationshipContext())
            Assert.AreEqual("light", context.Render<RelationshipsPage>().Find("div.rel-page").GetAttribute("data-theme"));
    }

    [TestMethod]
    public void The_validation_page_opens_in_the_saved_theme()
    {
        WorkflowThemeStore.Save(_root, "dark");
        using var context = ValidationContext();

        Assert.AreEqual("dark", OpenValidation(context).Find("div.val-page").GetAttribute("data-theme"));
    }

    [TestMethod]
    public void The_relationship_page_opens_in_the_saved_theme()
    {
        WorkflowThemeStore.Save(_root, "contrast");
        using var context = RelationshipContext();

        var page = context.Render<RelationshipsPage>();

        Assert.AreEqual("contrast", page.Find("div.rel-page").GetAttribute("data-theme"));
    }

    private BunitContext ChatContext()
    {
        var context = new BunitContext();

        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddSingleton(new ChatSession(
            new Workspace(_root, projectPathSet: false), AiLayer.Create(), []));
        context.SetRendererInfo(new RendererInfo("Server", isInteractive: true));

        return context;
    }

    private BunitContext ValidationContext()
    {
        var context = new BunitContext();

        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddSingleton(new ChatSession(
            new Workspace(_root, projectPathSet: false), AiLayer.Create(), []));

        return context;
    }

    /// <summary>The page with a class that does not exist: the theme does not depend on one.</summary>
    private IRenderedComponent<ValidationPage> OpenValidation(BunitContext context)
    {
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(
            "/chat/validation?t=token&class=Missing&file="
            + Uri.EscapeDataString(Path.Combine(_root, "Missing.cs")));

        return context.Render<ValidationPage>();
    }

    private BunitContext RelationshipContext()
    {
        var context = new BunitContext();

        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddSingleton(new RelationshipView(_root, []));

        return context;
    }
}
