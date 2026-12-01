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
public sealed record ListBlock(string Heading, IReadOnlyList<string> Items) : OutputBlock;

/// <summary>
/// One line (or several) written through <see cref="Output"/>, with the role it was written in.
/// </summary>
/// <remarks>
/// The role is what lets a host colour a warning inside an otherwise successful command's output,
/// which text captured from the console cannot carry.
/// </remarks>
public sealed record MessageBlock(OutputRole Role, string Text) : OutputBlock;
