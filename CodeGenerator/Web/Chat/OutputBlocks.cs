using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;

namespace CodeGenerator.Web.Chat;

/// <summary>
/// The workspace's relationships, drawn as the diagram <c>show relationships</c> opens on the
/// console. Built from the classes on disk, never from text.
/// </summary>
public sealed record RelationshipsBlock(IReadOnlyList<CodeGenerator.Web.Workflow.RelationshipSource> Sources)
    : OutputBlock;

/// <summary>
/// Says how a turn draws the blocks a command wrote through <see cref="Output"/>.
/// </summary>
public static class OutputBlocks
{
    /// <summary>
    /// The blocks a turn draws, from the blocks a command wrote through <see cref="Output"/>.
    /// </summary>
    /// <remarks>
    /// <c>show class</c>, <c>list properties</c>, <c>show validation</c>, the list commands and
    /// <c>show learning</c> write their own code, table and list blocks, which pass through (a
    /// code block with its line breaks made LF). Each run of plain lines is joined back into the
    /// text the console would have shown, as one <see cref="TextBlock"/>: nothing reads a shape
    /// back out of text. A coloured line (a warning, an error, a success, a detail) stays a
    /// <see cref="MessageBlock"/> in its place, so the page can draw it in its role's colour -
    /// which console text could never carry. Anything else the command added passes through.
    /// </remarks>
    public static IReadOnlyList<OutputBlock> From(IReadOnlyList<OutputBlock> written)
    {
        var blocks = new List<OutputBlock>();
        var plain = new List<string>();

        foreach (var block in written)
        {
            switch (block)
            {
                case MessageBlock { Role: OutputRole.Plain } line:
                    plain.Add(line.Text);
                    break;

                case MessageBlock message when string.IsNullOrWhiteSpace(message.Text):
                    break;

                // The file as show class read it, which the console prints as it is. The page
                // draws it with LF line breaks and no blank line at either end.
                case CodeBlock code:
                    Flush();
                    blocks.Add(code with { Code = code.Code.Replace("\r\n", "\n").Trim('\n') });
                    break;

                // Next lines in the same role are one box: an error and its "Set CG_VERBOSE=1"
                // hint, or a run of detail lines, were a stack of separate bordered boxes.
                case MessageBlock message when plain.Count == 0
                                               && blocks.Count > 0
                                               && blocks[^1] is MessageBlock last
                                               && last.Role == message.Role:
                    blocks[^1] = last with { Text = last.Text + Environment.NewLine + message.Text };
                    break;

                default:
                    Flush();
                    blocks.Add(block);
                    break;
            }
        }

        Flush();
        return blocks;

        // Environment.NewLine, as Console.WriteLine wrote it: the text is shown exactly as the
        // console showed it, less the blank lines at its end. Only blank lines draw nothing.
        void Flush()
        {
            if (plain.Count == 0)
                return;

            var text = string.Join(Environment.NewLine, plain);
            plain.Clear();

            if (!string.IsNullOrWhiteSpace(text))
                blocks.Add(new TextBlock(text.TrimEnd('\r', '\n')));
        }
    }
}
