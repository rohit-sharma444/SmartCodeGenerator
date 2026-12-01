using CodeGenerationEngine.Helper;

namespace CodeGenerationEngine.Results;

/// <summary>One part of a command's output, and how a host should draw it.</summary>
/// <remarks>
/// Not sealed: the web project adds a block of its own (the relationships diagram), which only it
/// can draw.
/// </remarks>
public abstract record OutputBlock;

/// <summary>Preformatted text, exactly as the command printed it.</summary>
public sealed record TextBlock(string Text) : OutputBlock;

/// <summary>A source file under a heading — what <c>show class</c> prints.</summary>
public sealed record CodeBlock(string Heading, string Code) : OutputBlock;

/// <summary>Rows under column headers — what <c>list properties</c> prints.</summary>
public sealed record TableBlock(
    string Heading,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Rows) : OutputBlock;

/// <summary>Names under a heading — what <c>list classes</c> prints.</summary>
/// <param name="Layout">
/// How the console prints it. Only the console reads this: the list commands each print a slightly
/// different layout, and those layouts stay byte-for-byte as they are until a separate change
/// unifies them. A richer host draws every list the same way.
/// </param>
public sealed record ListBlock(
    string Heading,
    IReadOnlyList<string> Items,
    ListLayout Layout = ListLayout.Classes) : OutputBlock;

/// <summary>The console layout of a <see cref="ListBlock"/>, one per command that prints one.</summary>
public enum ListLayout
{
    /// <summary>
    /// <c>list classes</c> (and <c>show learning</c>): a blank line, the heading, a rule of 32
    /// dashes, the items, a blank line.
    /// </summary>
    Classes,

    /// <summary><c>list methods</c>: a blank line, the heading and a colon, a blank line, the items.</summary>
    Methods,

    /// <summary><c>list projects</c>: the heading and a colon, a blank line, the items.</summary>
    Projects,

    /// <summary>
    /// <c>list deleted classes</c>: a blank line, the heading, a rule of 26 dashes, the items -
    /// written as one piece of text, as that command always has.
    /// </summary>
    DeletedClasses
}

/// <summary>
/// One line (or several) written through <see cref="Output"/>, with the role it was written in.
/// </summary>
/// <remarks>
/// The role is what lets a host colour a warning inside an otherwise successful command's output,
/// which text captured from the console cannot carry.
/// </remarks>
public sealed record MessageBlock(OutputRole Role, string Text) : OutputBlock;
