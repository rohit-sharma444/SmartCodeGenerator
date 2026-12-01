namespace CodeGenerationEngine.Core;

/// <summary>
/// Service responsible for listing deleted classes in the workspace.
/// </summary>
public static class DeletedClassListingService
{
    public static string GetDeletedClasses(string workspaceRoot)
        => GetDeletedClasses(workspaceRoot, out _);

    /// <summary>The listing, and how many classes it lists - from one read of the registry, so the
    /// two cannot disagree when another process writes it in between.</summary>
    public static string GetDeletedClasses(string workspaceRoot, out int count)
    {
        var items = DeletedClassRegistry.GetAll(workspaceRoot);
        count = items.Count;

        if (items.Count == 0)
            return "No deleted classes found.";

        var lines = new List<string>
        {
            "",
            "Deleted Classes",
            "--------------------------"
        };

        foreach (var item in items)
        {
            lines.Add($"{item.ClassName}  |  {item.DeletedAt.ToLocalTime():g}");
        }

        return string.Join(Environment.NewLine, lines);
    }
}