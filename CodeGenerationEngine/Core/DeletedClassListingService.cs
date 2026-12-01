namespace CodeGenerationEngine.Core;

/// <summary>
/// Service responsible for listing deleted classes in the workspace.
/// </summary>
public static class DeletedClassListingService
{
    public static string GetDeletedClasses(string workspaceRoot)
        => GetDeletedClasses(workspaceRoot, out _);

    /// <summary>What <c>list deleted classes</c> prints when there are none.</summary>
    public const string NoneFound = "No deleted classes found.";

    /// <summary>The heading over the listing.</summary>
    public const string Heading = "Deleted Classes";

    /// <summary>
    /// The listing as text, and how many classes it lists, from one read of the registry. The
    /// command itself now writes a list block from <see cref="Entries"/>; this text form is kept
    /// for the tests that pin the console layout.
    /// </summary>
    public static string GetDeletedClasses(string workspaceRoot, out int count)
    {
        var entries = Entries(workspaceRoot);
        count = entries.Count;

        if (entries.Count == 0)
            return NoneFound;

        var lines = new List<string>
        {
            "",
            Heading,
            "--------------------------"
        };

        lines.AddRange(entries);

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>One line per deleted class: its name and when it was deleted, in local time.</summary>
    public static IReadOnlyList<string> Entries(string workspaceRoot)
        => [.. DeletedClassRegistry.GetAll(workspaceRoot)
            .Select(item => $"{item.ClassName}  |  {item.DeletedAt.ToLocalTime():g}")];
}
