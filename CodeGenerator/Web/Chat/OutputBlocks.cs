using System.Text.RegularExpressions;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;

namespace CodeGenerator.Web.Chat;

/// <summary>
/// The workspace's relationships, drawn as the diagram <c>show relationships</c> opens on the
/// console. Never parsed out of text: the chat builds it from the classes on disk.
/// </summary>
public sealed record RelationshipsBlock(IReadOnlyList<CodeGenerator.Web.Workflow.RelationshipSource> Sources)
    : OutputBlock;

/// <summary>
/// Reads a command's captured output and says how to draw it.
/// </summary>
/// <remarks>
/// Three shapes are recognised, each taken from the code that prints it: <c>show class</c>
/// (<c>ClassValidator.ShowClass</c>), <c>list properties</c>
/// (<c>CommandHandlingService.HandleListProperties</c>) and <c>list classes</c>
/// (<c>ProjectManager.ListClasses</c>).
/// <para>
/// Everything else is one <see cref="TextBlock"/>, and so is anything that does not match its
/// shape <b>exactly</b>. That is the rule this class is built around rather than an oversight:
/// these shapes are one refactor of an unrelated handler away from changing, and output that is
/// half-recognised and half-mangled is worse than a monospace block. A changed shape degrades to
/// preformatted text, which is what the console shows anyway.
/// </para>
/// </remarks>
public static class OutputBlocks
{
    /// <summary>`----- Order -----`, the header ShowClass prints before the file.</summary>
    private static readonly Regex ClassHeader = new(
        @"^-{5}\s(?<name>.+?)\s-{5}$", RegexOptions.Compiled);

    /// <summary>`  int Id` — two spaces, a type, one space, a name.</summary>
    private static readonly Regex PropertyLine = new(
        @"^\s{2}(?<type>\S+)\s(?<name>\S+)$", RegexOptions.Compiled);

    /// <summary>
    /// The blocks a turn draws, from the blocks a command wrote through <see cref="Output"/>.
    /// </summary>
    /// <remarks>
    /// <c>show class</c>, <c>list properties</c>, <c>show validation</c>, the list commands and
    /// <c>show learning</c> write their own code, table and list blocks, which pass through (a
    /// code block with its line breaks made LF). Each run of plain lines is still joined back
    /// into the text the console would have shown and read by <see cref="Parse"/>, until step 6
    /// removes it; none of its three shapes reaches it from those commands any more. A coloured line
    /// (a warning, an error, a success, a detail) is never parsed: it stays a
    /// <see cref="MessageBlock"/> in its place, so the page can draw it in its role's colour -
    /// which console text could never carry. Anything else the command added passes through.
    /// </remarks>
    public static IReadOnlyList<OutputBlock> From(string input, IReadOnlyList<OutputBlock> written)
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
                // draws it as Parse read it back: LF line breaks, and no blank line at either end.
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

        // Environment.NewLine, as Console.WriteLine wrote it: text nobody recognises is shown
        // exactly as it was before.
        void Flush()
        {
            if (plain.Count == 0)
                return;

            blocks.AddRange(Parse(input, string.Join(Environment.NewLine, plain) + Environment.NewLine));
            plain.Clear();
        }
    }

    public static IReadOnlyList<OutputBlock> Parse(string input, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');

        return AsCode(lines)
            ?? AsPropertyTable(lines)
            ?? AsClassList(lines)
            ?? [new TextBlock(text.TrimEnd('\r', '\n'))];
    }

    /// <summary>
    /// The whole file, minus the header ShowClass printed above it. Null when the header is not
    /// there — which is every failure path, all of which print a warning and no source.
    /// </summary>
    private static IReadOnlyList<OutputBlock>? AsCode(string[] lines)
    {
        var header = -1;

        for (var i = 0; i < lines.Length && i < 3; i++)
        {
            if (ClassHeader.IsMatch(lines[i].Trim()))
            {
                header = i;
                break;
            }
        }

        if (header < 0)
            return null;

        var name = ClassHeader.Match(lines[header].Trim()).Groups["name"].Value;
        var code = string.Join("\n", lines.Skip(header + 1)).Trim('\n');

        return code.Length == 0 ? null : [new CodeBlock(name, code)];
    }

    private static IReadOnlyList<OutputBlock>? AsPropertyTable(string[] lines)
    {
        if (lines.Length < 2 || !lines[0].StartsWith("Properties in ", StringComparison.Ordinal))
            return null;

        var rows = new List<IReadOnlyList<string>>();

        foreach (var line in lines.Skip(1).Where(l => l.Length > 0))
        {
            var match = PropertyLine.Match(line);

            // One line off the shape and the whole thing is text. A table with a row missing is a
            // table that lies about the class.
            if (!match.Success)
                return null;

            rows.Add([match.Groups["type"].Value, match.Groups["name"].Value]);
        }

        return rows.Count == 0
            ? null
            : [new TableBlock(lines[0].TrimEnd(':'), ["Type", "Name"], rows)];
    }

    private static IReadOnlyList<OutputBlock>? AsClassList(string[] lines)
    {
        var kept = lines.Where(l => l.Trim().Length > 0).ToList();

        if (kept.Count < 3 || !kept[0].StartsWith("Classes in ", StringComparison.Ordinal))
            return null;

        // The rule of dashes is part of the shape. Without it this is some other output that
        // happens to start with the same words.
        if (kept[1].Trim('-').Length != 0 || kept[1].Length < 3)
            return null;

        return [new ListBlock(kept[0].Trim(), [.. kept.Skip(2).Select(l => l.Trim())])];
    }
}
