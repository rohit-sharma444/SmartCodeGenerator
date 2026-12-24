using CodeGenerator.App;

namespace CodeGenerator.Tests.App;

/// <summary>What TAB completes, once something has been typed since the last one.</summary>
[TestClass]
public class CommandLineEditorTabTests
{
    private readonly CommandLineEditor _editor = new([], null);
    private List<char> _buffer = [];
    private int _cursor;

    private string Text => new([.. _buffer]);

    private void Type(string text)
    {
        foreach (var c in text)
            _editor.HandleCharacter(c, _buffer, ref _cursor);
    }

    private void Tab() => _editor.HandleTab(ref _buffer, ref _cursor);

    [TestMethod]
    public void Tab_again_offers_the_next_command()
    {
        Type("create");
        Tab();
        var first = Text;
        Tab();

        Assert.AreNotEqual(first, Text);
        StringAssert.StartsWith(Text, "create");
    }

    /// <summary>It went on through the list for the text before, and threw away what was typed.</summary>
    [TestMethod]
    public void Tab_after_more_typing_does_not_replace_what_was_typed()
    {
        Type("create");
        Tab();
        Type(" zzz");
        var typed = Text;

        Tab();

        Assert.AreEqual(typed, Text);
        Assert.AreEqual(typed.Length, _cursor);
    }
}
