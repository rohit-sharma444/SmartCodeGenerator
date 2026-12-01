using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using CodeGenerator.Web.Chat;

namespace CodeGenerator.Tests.Web.Chat;

/// <summary>
/// Turning a command's captured output into blocks the page can render properly.
/// </summary>
/// <remarks>
/// Three shapes are recognised, each read out of the handler that prints it rather than assumed.
/// The other half of every case below is the one that matters more: output one line off its
/// expected shape comes back as plain text. Nothing here is allowed to guess.
/// </remarks>
[TestClass]
public class OutputBlocksTests
{
    [TestMethod]
    public void Show_class_becomes_a_code_block()
    {
        var text = "\r\n----- Order -----\r\n\r\npublic class Order\r\n{\r\n}\r\n\r\n";

        var blocks = OutputBlocks.Parse("show class Order", text);

        Assert.HasCount(1, blocks);
        var code = (CodeBlock)blocks[0];
        Assert.AreEqual("Order", code.Heading);
        StringAssert.StartsWith(code.Code, "public class Order");
        Assert.DoesNotContain("-----", code.Code);
    }

    [TestMethod]
    public void Show_class_that_did_not_find_the_class_stays_text()
    {
        // The failure path prints a warning and no header. There is no code to show.
        var blocks = OutputBlocks.Parse("show class Nope", "Class 'Nope' not found.\r\n");

        Assert.IsInstanceOfType<TextBlock>(blocks[0]);
    }

    [TestMethod]
    public void List_properties_becomes_a_table()
    {
        var text = "Properties in Order:\r\n  int Id\r\n  string Reference\r\n";

        var blocks = OutputBlocks.Parse("list properties of Order", text);

        var table = (TableBlock)blocks[0];
        Assert.AreEqual("Properties in Order", table.Heading);
        Assert.HasCount(2, table.Headers);
        Assert.AreEqual("Type", table.Headers[0]);
        Assert.AreEqual("Name", table.Headers[1]);
        Assert.HasCount(2, table.Rows);
        Assert.AreEqual("int", table.Rows[0][0]);
        Assert.AreEqual("Id", table.Rows[0][1]);
    }

    [TestMethod]
    public void List_properties_with_no_properties_stays_text()
    {
        var blocks = OutputBlocks.Parse(
            "list properties of Order", "No properties found in 'Order'.\r\n");

        Assert.IsInstanceOfType<TextBlock>(blocks[0]);
    }

    [TestMethod]
    public void A_property_line_of_the_wrong_shape_makes_the_whole_thing_text()
    {
        // One line without the two-space indent, or with three words, and the table would be
        // wrong in a way the user cannot see. Fall back rather than guess.
        var text = "Properties in Order:\r\n  int Id\r\nsomething else entirely\r\n";

        Assert.IsInstanceOfType<TextBlock>(
            OutputBlocks.Parse("list properties of Order", text)[0]);
    }

    [TestMethod]
    public void List_classes_becomes_a_list()
    {
        var text = "\r\nClasses in Shop\r\n--------------------------------\r\nCustomer\r\nOrder\r\n\r\n";

        var blocks = OutputBlocks.Parse("list classes", text);

        var list = (ListBlock)blocks[0];
        Assert.AreEqual("Classes in Shop", list.Heading);
        Assert.HasCount(2, list.Items);
        Assert.Contains("Order", list.Items);
    }

    [TestMethod]
    public void List_classes_with_none_found_stays_text()
    {
        Assert.IsInstanceOfType<TextBlock>(
            OutputBlocks.Parse("list classes", "No classes found.\r\n")[0]);
    }

    [TestMethod]
    public void List_classes_without_the_rule_of_dashes_stays_text()
    {
        var text = "\r\nClasses in Shop\r\nCustomer\r\nOrder\r\n";

        Assert.IsInstanceOfType<TextBlock>(OutputBlocks.Parse("list classes", text)[0]);
    }

    [TestMethod]
    public void Anything_unrecognised_is_one_text_block()
    {
        foreach (var input in new[] { "status", "help", "validate project", "show validation Order" })
        {
            var blocks = OutputBlocks.Parse(input, "whatever it printed\r\n");

            Assert.HasCount(1, blocks);
            Assert.IsInstanceOfType<TextBlock>(blocks[0]);
        }
    }

    [TestMethod]
    public void Empty_output_is_no_blocks()
    {
        Assert.IsEmpty(OutputBlocks.Parse("list classes", ""));
        Assert.IsEmpty(OutputBlocks.Parse("list classes", "   \r\n"));
    }

    // --- From: what a command wrote through Output, as the turn draws it ---------------------

    private static MessageBlock Plain(string text) => new(OutputRole.Plain, text);

    [TestMethod]
    public void Plain_lines_are_parsed_as_the_console_text_was()
    {
        var blocks = OutputBlocks.From("show class Order",
            [Plain(""), Plain("----- Order -----"), Plain(""), Plain("public class Order\r\n{\r\n}"), Plain("")]);

        Assert.HasCount(1, blocks);
        var code = (CodeBlock)blocks[0];
        Assert.AreEqual("Order", code.Heading);
        StringAssert.StartsWith(code.Code, "public class Order");
    }

    [TestMethod]
    public void A_warning_between_plain_lines_is_its_own_block_in_its_place()
    {
        var blocks = OutputBlocks.From("add something",
            [Plain("first"), new MessageBlock(OutputRole.Warning, "careful"), Plain("last")]);

        Assert.HasCount(3, blocks);
        Assert.AreEqual(new TextBlock("first"), blocks[0]);
        Assert.AreEqual(new MessageBlock(OutputRole.Warning, "careful"), blocks[1]);
        Assert.AreEqual(new TextBlock("last"), blocks[2]);
    }

    [TestMethod]
    public void Each_coloured_role_is_kept_with_its_role()
    {
        var roles = new[] { OutputRole.Success, OutputRole.Error, OutputRole.Warning, OutputRole.Detail };

        var blocks = OutputBlocks.From("x", [.. roles.Select(r => new MessageBlock(r, r.ToString()))]);

        CollectionAssert.AreEqual(roles, blocks.Cast<MessageBlock>().Select(b => b.Role).ToArray());
    }

    [TestMethod]
    public void Next_lines_in_one_role_are_one_box()
    {
        // An error and its "Set CG_VERBOSE=1" hint were two separate red boxes.
        var blocks = OutputBlocks.From("x",
        [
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
        var blocks = OutputBlocks.From("help", [Plain("one"), Plain("two")]);

        Assert.AreEqual(new TextBlock("one" + Environment.NewLine + "two"), blocks.Single());
    }

    [TestMethod]
    public void Blank_lines_and_empty_messages_draw_nothing()
    {
        Assert.IsEmpty(OutputBlocks.From("x", [Plain(""), new MessageBlock(OutputRole.Warning, " "), Plain("")]));
        Assert.IsEmpty(OutputBlocks.From("x", []));
    }

    [TestMethod]
    public void Blocks_that_are_not_messages_pass_through()
    {
        var list = new ListBlock("Classes in Shop", ["Order"]);

        var blocks = OutputBlocks.From("x", [Plain("before"), list]);

        Assert.AreEqual(new TextBlock("before"), blocks[0]);
        Assert.AreSame(list, blocks[1]);
    }
}
