using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using CodeGenerator.Web.Chat;

namespace CodeGenerator.Tests.Web.Chat;

/// <summary>
/// Turning the blocks a command wrote into the blocks a turn draws.
/// </summary>
/// <remarks>
/// Commands write their own code, table and list blocks; plain lines are shown as the text they
/// are. Nothing reads a shape back out of text.
/// </remarks>
[TestClass]
public class OutputBlocksTests
{
    // --- From: what a command wrote through Output, as the turn draws it ---------------------

    private static MessageBlock Plain(string text) => new(OutputRole.Plain, text);

    [TestMethod]
    public void Plain_lines_are_text_even_when_they_look_like_a_class_header()
    {
        // show class writes a CodeBlock. Plain lines are never read back into one.
        var blocks = OutputBlocks.From(
            [Plain(""), Plain("----- Order -----"), Plain(""), Plain("public class Order"), Plain("")]);

        Assert.AreEqual(
            new TextBlock(string.Join(Environment.NewLine, "", "----- Order -----", "", "public class Order")),
            blocks.Single());
    }

    [TestMethod]
    public void A_warning_between_plain_lines_is_its_own_block_in_its_place()
    {
        var blocks = OutputBlocks.From([Plain("first"), new MessageBlock(OutputRole.Warning, "careful"), Plain("last")]);

        Assert.HasCount(3, blocks);
        Assert.AreEqual(new TextBlock("first"), blocks[0]);
        Assert.AreEqual(new MessageBlock(OutputRole.Warning, "careful"), blocks[1]);
        Assert.AreEqual(new TextBlock("last"), blocks[2]);
    }

    [TestMethod]
    public void Each_coloured_role_is_kept_with_its_role()
    {
        var roles = new[] { OutputRole.Success, OutputRole.Error, OutputRole.Warning, OutputRole.Detail };

        var blocks = OutputBlocks.From([.. roles.Select(r => new MessageBlock(r, r.ToString()))]);

        CollectionAssert.AreEqual(roles, blocks.Cast<MessageBlock>().Select(b => b.Role).ToArray());
    }

    [TestMethod]
    public void Next_lines_in_one_role_are_one_box()
    {
        // An error and its "Set CG_VERBOSE=1" hint were two separate red boxes.
        var blocks = OutputBlocks.From([
            new MessageBlock(OutputRole.Error, "It broke."),
            new MessageBlock(OutputRole.Error, "  Set CG_VERBOSE=1 for the details."),
            new MessageBlock(OutputRole.Detail, "a"),
            Plain("between"),
            new MessageBlock(OutputRole.Detail, "b"),
        ]);

        CollectionAssert.AreEqual(
            new OutputBlock[]
            {
                new MessageBlock(OutputRole.Error, "It broke." + Environment.NewLine + "  Set CG_VERBOSE=1 for the details."),
                new MessageBlock(OutputRole.Detail, "a"),
                new TextBlock("between"),
                new MessageBlock(OutputRole.Detail, "b"),
            },
            blocks.ToArray());
    }

    [TestMethod]
    public void Plain_text_keeps_the_line_breaks_the_console_wrote()
    {
        var blocks = OutputBlocks.From([Plain("one"), Plain("two")]);

        Assert.AreEqual(new TextBlock("one" + Environment.NewLine + "two"), blocks.Single());
    }

    [TestMethod]
    public void Blank_lines_and_empty_messages_draw_nothing()
    {
        Assert.IsEmpty(OutputBlocks.From([Plain(""), new MessageBlock(OutputRole.Warning, " "), Plain("")]));
        Assert.IsEmpty(OutputBlocks.From([]));
    }

    [TestMethod]
    public void Blocks_that_are_not_messages_pass_through()
    {
        var list = new ListBlock("Classes in Shop", ["Order"]);

        var blocks = OutputBlocks.From([Plain("before"), list]);

        Assert.AreEqual(new TextBlock("before"), blocks[0]);
        Assert.AreSame(list, blocks[1]);
    }
}
