using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Models;
using NaturalLanguageEngine.Models.Semantics;

namespace NaturalLanguageBridge;

/// <summary>
/// Translates NLE's domain-neutral analysis into a CodeGenerationEngine
/// <see cref="IntentType"/>. This is where knowledge of code-generation
/// vocabulary lives — NLE itself never learns what a "class" is.
/// Stateless: safe for the method-parallel test run.
/// </summary>
public static class NlpCommandMapper
{
    private static readonly HashSet<string> Determiners = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "this", "that", "these", "those",
        "my", "your", "our", "their", "some", "any", "new"
    };

    // (verb, target) -> intent. Keys are lowercase. Built from the same verb lists as
    // IntentRepository's built-in rules (CommandRegistry.VerbTargetTable).
    //
    // NLE does not reliably tag the first word of an "action target" phrase as
    // an Action entity: verbs it doesn't recognize (display, view, select,
    // switch, activate, current, active, new, recover, ...) come back as an
    // Object entity instead, and multi-word targets are sometimes split across
    // several entities (or, for "deleted classes", the modifier "deleted" is
    // itself tagged Action). When a leading Action entity IS present, though,
    // it reliably marks the verb, and the target noun phrase is the run of
    // Action/Object entities that follows it: trailing arguments come back as
    // Person entities, and a second clause's verb (e.g. "called" in "create a
    // class called Customer") comes back as a trailing Action entity ahead of
    // that Person. So the Action path takes everything after the verb entity,
    // truncates at the first Person entity, and trims a trailing Action
    // entity — leaving just the target noun phrase for the table lookup. The
    // fallback path below (no Action entity tagged) has no such structure to
    // lean on, so it stays purely positional.
    private static readonly Dictionary<(string Verb, string Target), IntentType> Table = Build();

    // Every word a target is made of, so a capitalised "Class" or "Deleted" is still read as one.
    private static readonly HashSet<string> TargetWords =
        [.. Table.Keys.SelectMany(k => k.Target.Split(' ')).Concat(Determiners)];

    /// <summary>The intents this table can produce. See LiteralCommandTable.Intents.</summary>
    public static IReadOnlyCollection<IntentType> MappedIntents => [.. Table.Values.Distinct()];

    public static IntentType ResolveIntent(SemanticResult? analysis)
    {
        if (analysis is null)
            return IntentType.Unknown;

        var words = analysis.Entities
            .SelectMany(e => e.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select(w => w.Trim().ToLowerInvariant())
            .Where(w => w.Length > 0)
            .ToArray();

        if (words.Length < 2)
            return IntentType.Unknown;

        // Prefer NLE's semantic signal: the first Action entity's last word,
        // mirroring NlpActionProvider.GetPrimaryAction. This is the reliable
        // path — trust it and stop there, no positional fallback layered on
        // top of it.
        var actionEntity = analysis.Entities.FirstOrDefault(e => e.Type == EntityType.Action);
        var actionVerb = actionEntity?
            .Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault()?
            .ToLowerInvariant();

        if (!string.IsNullOrWhiteSpace(actionVerb))
        {
            var afterVerb = analysis.Entities
                .SkipWhile(e => e != actionEntity)
                .Skip(1)
                .ToList();

            // A Person entity immediately after the verb is usually trailing
            // arguments ("create a repository for Customer") - but when a
            // capitalized class/entity name is embedded ahead of the target
            // noun ("create a Customer class"), NLE tags that embedded name as
            // a Person entity too, landing it *before* the Object entity we
            // actually need. Skip a leading Person run only when a real target
            // entity (Object/Action) follows it; otherwise it's genuine
            // trailing args on an empty target and is left alone (span below
            // stays empty => Unknown, as before).
            // A capitalised word after the verb that no target is made of is a name: a class
            // named like a verb (Book, Lend - NLE tags those Action wherever they sit), or a
            // property NLE merged with its type ("Total decimal" comes back one Object).
            static bool IsName(Entity e) =>
                e.Type is EntityType.Person or EntityType.Organization or EntityType.Location
                || (e.Type is EntityType.Action or EntityType.Object
                    && e.Text.Length > 0
                    && char.IsUpper(e.Text[0])
                    && !TargetWords.Contains(e.Text.Split(' ')[0].ToLowerInvariant()));

            int leadingPersons = 0;
            while (leadingPersons < afterVerb.Count && IsName(afterVerb[leadingPersons]))
                leadingPersons++;

            var remaining = leadingPersons > 0 && leadingPersons < afterVerb.Count
                ? afterVerb.Skip(leadingPersons)
                : afterVerb;

            // Target = the Action/Object span after the verb entity (and any
            // skipped embedded name), stopping at the first Person entity
            // (trailing arguments) and trimming a trailing Action entity (a
            // second clause's verb, e.g. "called").
            var span = remaining
                .TakeWhile(e => !IsName(e))
                .ToList();

            while (span.Count > 0 && span[^1].Type == EntityType.Action)
                span.RemoveAt(span.Count - 1);

            var actionTarget = span.Count == 0
                ? null
                : StripDeterminers(string.Join(' ', span.Select(e => e.Text)).ToLowerInvariant());

            return actionTarget is not null && Table.TryGetValue((actionVerb, actionTarget), out var actionIntent)
                ? actionIntent
                : IntentType.Unknown;
        }

        // Fallback (no Action entity tagged): some corpus verbs — "current",
        // "active", "selected", "new" — never come back as Action, so this is
        // still load-bearing. Try the literal first word as verb first; this
        // is exactly the old, corpus-proven behavior and covers phrases where
        // a word like "new" is both a determiner and a legitimate verb (e.g.
        // "new project"). Only if that fails to resolve AND the leading word
        // is a determiner/filler, strip it and retry — this stops a leading
        // determiner from silently becoming the verb lookup key for phrasing
        // NLE didn't tag with an Action entity.
        var remainder = words;
        while (true)
        {
            var verb = remainder[0];
            var target = StripDeterminers(string.Join(' ', remainder.Skip(1)));

            if (target is not null && Table.TryGetValue((verb, target), out var intent))
                return intent;

            if (remainder.Length > 2 && Determiners.Contains(remainder[0]))
            {
                remainder = remainder.Skip(1).ToArray();
                continue;
            }

            return IntentType.Unknown;
        }
    }

    private static string? StripDeterminers(string? text)
    {
        if (text is null)
            return null;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .SkipWhile(w => Determiners.Contains(w))
                        .ToArray();
        return words.Length == 0 ? null : string.Join(' ', words);
    }

    // Every verb x target pair of every definition's VerbTargets, except AI-only pairs.
    private static Dictionary<(string, string), IntentType> Build()
    {
        var t = new Dictionary<(string, string), IntentType>();
        foreach (var (verb, target, intent) in CommandRegistry.VerbTargetTable)
            t[(verb, target)] = intent;
        return t;
    }
}
