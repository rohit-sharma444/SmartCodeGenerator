namespace CodeGenerationEngine.Results;

/// <summary>What a command did, and what it has to show for it.</summary>
public sealed record CommandResult(CommandOutcome Outcome, IReadOnlyList<OutputBlock> Blocks)
{
    /// <summary>
    /// Whether the command did not fail. Nothing found is not a failure: a batch carries on and
    /// nothing is rolled back.
    /// </summary>
    public bool Ok => Outcome != CommandOutcome.Failed;
}
