namespace CodeGenerationEngine.Models;

public sealed class CommandInfo
{
    public string Category { get; init; } = string.Empty;
    public string Command { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Example { get; init; } = string.Empty;

    /// <summary>
    /// Where the entry sits in help (CommandRegistry.HelpEntries sorts by it). Each entry declares
    /// its own key, so moving entries between files cannot change the order help shows them in.
    /// Keys go up in tens to leave room for a new entry between two others.
    /// </summary>
    internal int HelpOrder { get; init; }
}