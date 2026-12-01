namespace CodeGenerationEngine.Results;

/// <summary>How a command turned out.</summary>
/// <remarks>
/// <see cref="NothingFound"/> is neither success nor failure: <c>No properties found</c>, an empty
/// project list and the like. The command ran correctly and had nothing to show.
/// </remarks>
public enum CommandOutcome
{
    Succeeded,

    NothingFound,

    Failed
}
