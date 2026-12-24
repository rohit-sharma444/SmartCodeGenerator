using NaturalLanguageEngine.Abstractions.Syntax;
using NaturalLanguageEngine.Knowledge.Repositories;
using NaturalLanguageEngine.Models.Analysis;
using NaturalLanguageEngine.Models.Enums;
using NaturalLanguageEngine.Models.Lexical;
using NaturalLanguageEngine.Models.Syntax;

namespace NaturalLanguageEngine.Syntax;

public sealed class PosTagger : IPosTagger
{
    private readonly ILanguageRepository _language;

    public PosTagger(ILanguageRepository language)
    {
        _language = language;
    }

    public void Tag(IList<TokenAnalysis> tokens)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            var current = tokens[i];
            var word = current.Token.Text;

            // 1. Direct knowledge lookup (highest priority)
            if (_language.TryGetWord(word, out var entry))
            {
                current.PartOfSpeech = Map(entry.PartOfSpeech);
                continue;
            }

            // 2. Heuristics
            current.PartOfSpeech = InferFromPattern(tokens, i);
        }
    }

    public IReadOnlyDictionary<Token, PartOfSpeech> Tag(IReadOnlyList<Token> tokens)
    {
        var analyses = tokens
            .Select(t => new TokenAnalysis { Token = t })
            .ToList();

        Tag(analyses);

        var result = new Dictionary<Token, PartOfSpeech>();
        foreach (var analysis in analyses)
            result[analysis.Token] = analysis.PartOfSpeech;

        return result;
    }

    private PartOfSpeech InferFromPattern(
    IList<TokenAnalysis> tokens,
    int index)
    {
        var token = tokens[index].Token.Text;

        // Numbers
        if (double.TryParse(token, out _))
            return PartOfSpeech.Numeral;

        // Capitalized words → likely noun (or proper noun)
        if (char.IsUpper(token.FirstOrDefault()))
            return PartOfSpeech.Noun;

        if (IsOneOfSomething(tokens, index))
            return PartOfSpeech.Noun;

        // Common verb endings
        if (HasVerbEnding(token, "ed") || HasVerbEnding(token, "ing"))
            return PartOfSpeech.Verb;

        // Unknown word-type tokens default to Noun (the standard
        // "unknown word ≈ noun" baseline) so free-form common nouns reach
        // the semantic layer. Non-word tokens (punctuation, symbols) stay
        // Unknown so they never become entities.
        return tokens[index].Token.Type == TokenType.Word
            ? PartOfSpeech.Noun
            : PartOfSpeech.Unknown;
    }

    /// <summary>
    /// Whether an -ing or -ed word is the thing counted: "each greeting and card", "a hearing for a
    /// tenant", "every newlywed".
    /// </summary>
    /// <remarks>
    /// Not before a word it can describe ("a growing business"), and not after "the", which opens
    /// "the following" far more often than it names a thing. An -ed word after "a" is not one before
    /// a conjunction either: "a rented or owned house" describes the house twice.
    /// </remarks>
    private bool IsOneOfSomething(IList<TokenAnalysis> tokens, int index)
    {
        var word = tokens[index].Token.Text;
        var past = word.EndsWith("ed", StringComparison.Ordinal);

        if (index == 0 || !(past || word.EndsWith("ing", StringComparison.Ordinal)))
            return false;

        var before = tokens[index - 1].Token.Text.ToLowerInvariant();
        if (before is not ("a" or "an" or "each" or "every"))
            return false;

        if (index + 1 == tokens.Count || tokens[index + 1].Token.Type != TokenType.Word)
            return true;

        if (!_language.TryGetWord(tokens[index + 1].Token.Text, out var next))
            return false;

        return Map(next.PartOfSpeech) switch
        {
            PartOfSpeech.Preposition or PartOfSpeech.Verb => true,
            PartOfSpeech.Conjunction => !past || before is "each" or "every",
            _ => false,
        };
    }

    /// <summary>Whether <paramref name="ending"/> follows something that can be a verb, which has a
    /// vowel: "book-ed" does, "b-ed", "sh-ed" and "r-ing" do not.</summary>
    private static bool HasVerbEnding(string word, string ending)
        => word.EndsWith(ending, StringComparison.Ordinal)
            && word.AsSpan(0, word.Length - ending.Length).IndexOfAny("aeiouy") >= 0;

    private PartOfSpeech Map(string? pos)
    {
        return pos?.ToLowerInvariant() switch
        {
            "noun" => PartOfSpeech.Noun,
            "verb" => PartOfSpeech.Verb,
            "adjective" => PartOfSpeech.Adjective,
            "adverb" => PartOfSpeech.Adverb,
            "pronoun" => PartOfSpeech.Pronoun,
            "preposition" => PartOfSpeech.Preposition,
            "conjunction" => PartOfSpeech.Conjunction,
            "determiner" => PartOfSpeech.Determiner,
            _ => PartOfSpeech.Unknown
        };
    }
}