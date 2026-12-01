using CodeGenerationEngine.Helper;

namespace CodeGenerationEngine.Results;

/// <summary>
/// Writes blocks to the console as the commands that produced them used to print them.
/// </summary>
/// <remarks>
/// Always writes to the console, even inside a <see cref="CommandOutput.Capture"/> scope — it is
/// the way captured output gets back to a terminal. Each <see cref="MessageBlock"/> is written in
/// its own role's colour, through the same path <see cref="Output"/> uses, so a rendered capture
/// prints what the command would have printed directly. One known byte difference, invisible on
/// screen: a coloured <see cref="Output.Block"/> of several lines under ANSI closes its colour
/// before the final line break instead of after it (and a block with no final break gains one).
/// <para>
/// The code, table and list layouts are the console layouts of <c>show class</c>,
/// <c>list properties</c> and <c>list classes</c>, which the web page's parser reads back today.
/// </para>
/// </remarks>
public static class ConsoleRenderer
{
    /// <summary>The rule <c>list classes</c> prints under its heading.</summary>
    internal const string ListRule = "--------------------------------";

    /// <summary>The shorter rule <c>list deleted classes</c> prints under its heading.</summary>
    internal const string DeletedClassesRule = "--------------------------";

    public static void Render(IEnumerable<OutputBlock> blocks) => Render(blocks, OutputRole.Plain);

    /// <summary>
    /// Writes <paramref name="blocks"/> with everything that has no role of its own in
    /// <paramref name="plainRole"/>.
    /// </summary>
    /// <remarks>
    /// How the CLI colours a command by its verdict (the owner's rule): a warning or error line keeps
    /// its own colour, and everything else - plain, success and detail lines, and the code, table,
    /// list and text blocks - takes the verdict's. A grey detail line was close to invisible on some
    /// themes, and a green line inside a failure read as if it had worked.
    /// With <see cref="OutputRole.Plain"/> this is <see cref="Render(IEnumerable{OutputBlock})"/>:
    /// every line in its own role.
    /// </remarks>
    public static void Render(IEnumerable<OutputBlock> blocks, OutputRole plainRole)
    {
        ArgumentNullException.ThrowIfNull(blocks);

        foreach (var block in blocks)
            Render(block, plainRole);
    }

    public static void Render(OutputBlock block) => Render(block, OutputRole.Plain);

    /// <summary>As <see cref="Render(IEnumerable{OutputBlock}, OutputRole)"/>, for one block.</summary>
    public static void Render(OutputBlock block, OutputRole plainRole)
    {
        void Plain(string text) => Output.WriteToConsole(text, plainRole, newLine: true);

        switch (block)
        {
            case MessageBlock message:
                var keepsOwn = plainRole == OutputRole.Plain
                    || message.Role is OutputRole.Warning or OutputRole.Error;
                Output.WriteToConsole(message.Text, keepsOwn ? message.Role : plainRole, newLine: true);
                return;

            case TextBlock text:
                Plain(text.Text);
                return;

            case CodeBlock code:
                Plain(string.Empty);
                Plain($"----- {code.Heading} -----");
                Plain(string.Empty);
                Plain(code.Code);
                Plain(string.Empty);
                return;

            case TableBlock table:
                Plain(table.Heading + ":");
                foreach (var row in table.Rows)
                    Plain("  " + string.Join(' ', row));
                return;

            case ListBlock list:
                RenderList(list, Plain);
                return;

            // A block only a richer host can draw (the web page's relationship diagram) has no
            // console text.
            default:
                return;
        }
    }

    /// <summary>
    /// Each list command's own layout, as it printed it before it built a block (decision 2: the
    /// layouts are unified later, separately).
    /// </summary>
    private static void RenderList(ListBlock list, Action<string> plain)
    {
        switch (list.Layout)
        {
            case ListLayout.Methods:
                plain(string.Empty);
                plain(list.Heading + ":");
                plain(string.Empty);
                foreach (var item in list.Items)
                    plain(item);
                return;

            case ListLayout.Projects:
                plain(list.Heading + ":");
                plain(string.Empty);
                foreach (var item in list.Items)
                    plain(item);
                return;

            // One write, not one per line: under colour, that is one escape sequence around the
            // whole listing, as the command wrote it.
            case ListLayout.DeletedClasses:
                plain(string.Join(Environment.NewLine,
                    [string.Empty, list.Heading, DeletedClassesRule, .. list.Items]));
                return;

            default:
                plain(string.Empty);
                plain(list.Heading);
                plain(ListRule);
                foreach (var item in list.Items)
                    plain(item);
                plain(string.Empty);
                return;
        }
    }
}
