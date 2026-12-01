using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Models;

namespace NaturalLanguageBridge;

/// <summary>
/// Exact-match commands that are not natural language and should never enter the
/// NLP path: learning and view meta-commands, plus the demo short-circuit.
/// Mirrors the regex guards in IntentAnalyzer that return score 999. Matching is
/// whitespace-trimmed and case-insensitive over the whole input.
/// </summary>
public static class LiteralCommandTable
{
    // Built from CommandRegistry: each definition lists its own LiteralPhrases.
    private static readonly Dictionary<string, IntentType> Exact =
        CommandRegistry.LiteralPhrases.ToDictionary(row => row.Phrase, row => row.Intent, StringComparer.OrdinalIgnoreCase);

    /// <summary>The intents this table can produce. Consumed by the reachable-intent
    /// gate test, which asserts every recognizable intent has a handler.</summary>
    public static IReadOnlyCollection<IntentType> Intents => [.. Exact.Values.Distinct()];

    /// <summary>The exact phrases that resolve to <paramref name="intent"/>. Consumed by
    /// the AI corpus harvester, which embeds real user phrasings rather than enum names.</summary>
    public static IReadOnlyList<string> PhrasesFor(IntentType intent) =>
        [.. Exact.Where(pair => pair.Value == intent).Select(pair => pair.Key)];

    public static bool TryResolve(string input, out IntentType intent)
    {
        var key = (input ?? string.Empty).Trim();
        return Exact.TryGetValue(key, out intent);
    }
}
