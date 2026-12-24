using System.Text.RegularExpressions;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Helper;
using CodeIntelligence.Abstractions;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Service;
using CodeGenerationEngine.Results;
using NaturalLanguageEngine.Models.Semantics;

namespace NaturalLanguageBridge;

/// <summary>
/// The single place user text becomes a <see cref="ParsedCommand"/>. Order:
/// literal meta-commands (exact table) → residual pattern guards that the
/// literal table can't express → the NLE-driven intent mapper → prose field
/// extraction. CodeGenerationEngine receives the result and never re-parses text.
/// Stateless.
/// </summary>
public static partial class CommandFront
{
    // Plan 1 found these two guards un-absorbable by LiteralCommandTable:
    // "classes in <project>" (NLE drops the trailing "in"), and the bare
    // \bvalidator\b substring. Both read the raw sentence here, ahead of the mapper.
    [GeneratedRegex(@"^(?:list|show|display)\s+classes\s+in\s+(?<project>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ClassesInProject { get; }

    [GeneratedRegex(@"\bvalidator\b", RegexOptions.IgnoreCase)]
    private static partial Regex Validator { get; }

    // "add validation <args>" and "show/list/view validation <args>" — the
    // argument-bearing forms LiteralCommandTable's exact match can't cover, and
    // the mapper has no AddValidation/ShowValidation entries for. Without these,
    // e.g. "add validation Email should not be blank on Email in Customer" fell
    // through to Unknown.
    [GeneratedRegex(@"\badd\s+validation\b", RegexOptions.IgnoreCase)]
    private static partial Regex AddValidationRe { get; }

    [GeneratedRegex(@"\b(?:show|list|view)\s+validation\b", RegexOptions.IgnoreCase)]
    private static partial Regex ShowValidationRe { get; }

    [GeneratedRegex(@"\badd\s+business\s+validation\b", RegexOptions.IgnoreCase)]
    private static partial Regex AddBusinessValidationRe { get; }

    [GeneratedRegex(@"\b(?:show|list|view)\s+business\s+validation\b", RegexOptions.IgnoreCase)]
    private static partial Regex ShowBusinessValidationRe { get; }

    // "use project <name>" and its synonyms. The old ProjectManager.UseProject
    // sliced the sentence itself; the bridge now captures the name so the handler
    // reads a field. Kept ahead of the mapper because the mapper's UseProject rule
    // only covers the bare "use project" form (no name).
    [GeneratedRegex(@"^(?:use|select|switch|open|activate)\s+project\s+(?<project>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex UseProjectRe { get; }

    // `Order inherits AuditableBase` on an EXISTING class. Anchored whole-sentence and
    // it cannot begin with create/generate, so `create a Customer class that inherits X`
    // still routes to CreateClass, which sets a base type at generation time.
    // Fields come from these groups, not from CommandEntityExtractor: Normalize maps
    // entity/model/object -> class, which would rewrite a base type named `Entity`.
    // The type's kind may lead or follow its name: `struct Point implements IShape`,
    // `record struct P implements IA`, `interface IA extends IB`, `Order class inherits Base`.
    [GeneratedRegex(@"^(?:(?:class|struct|interface|record(?:\s+(?:class|struct))?)\s+)?(?<class>\w+)(?:\s+(?:class|struct|interface|record))?"
            + @"\s+(?<verb>implements?|inherits?|extends|derives\s+from)\s+(?<types>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ClassInheritRe { get; }

    // A name, qualified or not, with type arguments or not: IAuditable, System.IDisposable,
    // System.IComparable<Order>.
    [GeneratedRegex(@"^[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*(?:<.+>)?$")]
    private static partial Regex TypeNameRe { get; }

    // ", and" before the last name: "IA, IB, and IC" is "IA, IB and IC".
    [GeneratedRegex(@",\s*and\s+", RegexOptions.IgnoreCase)]
    private static partial Regex OxfordAndRe { get; }

    /// <summary>
    /// The type names in <paramref name="types"/>, split on a comma or the word "and" outside
    /// angle brackets; null when an item is not a type name, or when a verb that takes one
    /// name is given a list.
    /// </summary>
    private static List<string>? ReadTypeNames(string types, bool single)
    {
        types = OxfordAndRe.Replace(types, ", ");
        var items = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i <= types.Length; i++)
        {
            var atEnd = i == types.Length;
            var separatorLength = 0;
            if (!atEnd)
            {
                var c = types[i];
                if (c == '<') depth++;
                else if (c == '>') depth--;
                else if (depth == 0 && c == ',') separatorLength = 1;
                else if (depth == 0 && char.IsWhiteSpace(c)
                    && string.Compare(types, i + 1, "and", 0, 3, StringComparison.OrdinalIgnoreCase) == 0
                    && i + 4 < types.Length && char.IsWhiteSpace(types[i + 4]))
                    separatorLength = 5;
            }

            if (!atEnd && separatorLength == 0) continue;

            items.Add(types[start..i].Trim());
            if (atEnd) break;
            start = i + separatorLength;
            i += separatorLength - 1;
        }

        if (depth != 0 || items.Exists(item => !TypeNameRe.IsMatch(item)) || (single && items.Count != 1))
            return null;
        return items;
    }

    // `and add|create|generate [a|an|new] [modifiers] method|function|property|field ...` after a
    // created type: its members, read by the extractor (a member for another type is refused first,
    // by TwoCommands).
    private const string MemberTail =
        @"(?:\s+and\s+(?:add|create|generate)\s+(?:(?:a|an|new)\s+)?"
        + @"(?:(?:abstract|readonly|private|static|required)\s+)*(?:method|function|property|field)\b.*)?";

    // `create class <name>` and `create class <name> with ...`, ahead of the mapper. NLE tags a
    // lower-case name as part of the target, so the mapper looked up "class employee" and
    // "create class employee" was not recognised at all, with or without properties. The name
    // comes from this group, PascalCased: Normalize rewrites manager -> service and
    // model/entity -> class, which would rename a class the user typed in lower case.
    // "class library" is a project, and a connective is not a name ("create class called X"
    // and "create class with ..." are left to the mapper as before).
    [GeneratedRegex(@"^(?:create|add|generate)\s+(?:(?:a|an|new)\s+)?class\s+"
            + @"(?!(?:library|with|called|named|that|which|for|to|in|of|from)\b)(?<class>[A-Za-z_]\w*)"
            + @"(?:(?:(?<colon>\s*:\s*)|\s+(?<clause>inherits|inherit|extends|derives\s+from|derived\s+from|implements|implement)\s+)"
            + @"(?<types>[A-Za-z_][\w.<>]*(?:(?:\s*,\s*|\s+and\s+)[A-Za-z_][\w.<>]*)*))?"
            + @"(?:\s+with\s+.+)?"
            // `create class Sled : Shape and add method Slide`: without this tail the line fell to the
            // mapper, which wrote the class with the method and no base.
            // `... and add property Size int` too: it fell to the mapper, which read no property.
            + MemberTail + "$", RegexOptions.IgnoreCase)]
    private static partial Regex CreateClassRe { get; }

    // `create [abstract|sealed|static] class|record|struct|record class|record struct <rest>`: the kind words are read here and
    // the rest is parsed as `create class <rest>`, so every create-class phrasing works for them.
    [GeneratedRegex(@"^(?<verb>create|add|generate)\s+(?:(?:a|an|new)\s+)?(?<mods>(?:(?:abstract|sealed|static)\s+)*)"
            + @"(?<kind>record\s+(?:class|struct)|class|record|struct)\s+(?<rest>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex TypeKindRe { get; }

    // `create enum <name> [with values|with members|having values|having members|with|having <a, b and c>]`,
    // ahead of the mapper, which has no enum. The list word alone (`with values`) is an empty list,
    // not a value called values. An `inherits|implements|extends` tail is kept so the handler can refuse it.
    [GeneratedRegex(@"^(?:create|add|generate)\s+(?:(?:a|an|new)\s+)?enum\s+(?<name>[A-Za-z_]\w*)"
            + @"(?:\s+(?<bad>inherits|implements|extends)\b.*"
            + @"|\s+(?:with|having)\s+(?:values|members)"
            + @"|\s+(?:(?:with|having)\s+(?:values|members)|with|having)\s+(?<values>.+?))?\s*[.!]?$", RegexOptions.IgnoreCase)]
    private static partial Regex CreateEnumRe { get; }

    // `add|create [a|an|new] [default|parameterless|empty] constructor [(with|taking) [the] [properties] <List>]
    // (to|for|in) [the] [class] <Class> [class] [(with|taking) [the] [properties] <List>]`, ahead of the mapper,
    // which has no constructor. The class comes after to/for/in, the list after with/taking, before or after
    // the class; <List> is <P1>(, <P2>| and <P2>|, and <P2>)*.
    private const string ConstructorList =
        @"\s+(?:with|taking)\s+(?:the\s+)?(?:(?:properties|property|parameters)\s+)?"
        + @"(?<props>\w+(?:(?:\s*,\s*(?:and\s+)?|\s+and\s+)\w+)*)";

    [GeneratedRegex(@"^(?:add|create)\s+(?:(?:a|an|new)\s+)*(?:(?<empty>default|parameterless|empty)\s+)?constructor"
            + $@"(?:{ConstructorList})?"
            + @"\s+(?:to|for|in)\s+(?:the\s+)?(?:(?:class|record|struct)\s+(?=\w))?(?<class>\w+)(?:\s+(?:class|record|struct))?"
            + $@"(?:{ConstructorList})?\s*[.!]?$", RegexOptions.IgnoreCase)]
    private static partial Regex AddConstructorRe { get; }

    // `add [a|an|the] value <V> to [the] [enum] <Enum>` / `remove|delete [a|an|the] value <V> from ...`,
    // ahead of the mapper, which has no enum value. The value and the enum are kept as typed.
    [GeneratedRegex(@"^(?:(?<add>add)\s+(?:(?:a|an|the)\s+)?value\s+(?<value>\w+)\s+to"
            + @"|(?:remove|delete)\s+(?:(?:a|an|the)\s+)?value\s+(?<value>\w+)\s+from)"
            + @"\s+(?:the\s+)?(?:enum\s+(?=\w))?(?<enum>\w+)(?:\s+enum)?\s*[.!]?$", RegexOptions.IgnoreCase)]
    private static partial Regex EnumValueRe { get; }

    private static void ApplyKind(ParsedCommand cmd, Match match)
    {
        // `record class` is a record; `record struct` is its own kind, a value type.
        var kind = Regex.Replace(match.Groups["kind"].Value.ToLowerInvariant(), @"\s+", " ");
        cmd.Kind = kind switch
        {
            "record" or "record class" => DeclaredKind.Record,
            "struct" => DeclaredKind.Struct,
            "record struct" => DeclaredKind.RecordStruct,
            _ => DeclaredKind.Class
        };
        if (kind == "record class")
            kind = "record";

        var words = match.Groups["mods"].Value
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.ToLowerInvariant())
            .Distinct()
            .ToList();

        if (words.Count > 1)
        {
            cmd.Metadata[ParsedCommand.KindErrorKey] =
                $"A {kind} cannot be both {words[0]} and {words[1]}.";
            return;
        }

        if (words.Count == 1)
        {
            cmd.Modifier = words[0] switch
            {
                "abstract" => TypeModifier.Abstract,
                "sealed" => TypeModifier.Sealed,
                _ => TypeModifier.Static
            };

            var refused = cmd.Modifier == TypeModifier.Static && cmd.Kind != DeclaredKind.Class
                || cmd.Modifier != TypeModifier.None && cmd.Kind.IsStruct();
            if (refused)
                cmd.Metadata[ParsedCommand.KindErrorKey] = $"A {kind} cannot be {words[0]}.";
        }
    }

    // `create [<type>] project [<name>]`, `create class library [<name>]`, `create worker service
    // [<name>]`, ahead of the mapper, which did not recognise a lower-case name ("create console
    // project shop" was "Command not recognized"). The name, type, folder and framework are read by
    // ExtractProjectInfo from the sentence as typed.
    [GeneratedRegex(@"^(?:create|new|make|generate)\s+(?:(?:a|an|new)\s+)?"
            + @"(?:(?:console|webapi|web\s+api|api|blazor|blazorserver|blazorwasm|wasm|wpf|winforms|mvc|worker)\s+)?"
            + @"(?:project|class\s+library|classlib|worker\s+service)(?:\s+.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex CreateProjectRe { get; }

    // `create interface <name>`, ahead of the mapper, for the create class reason: a lower-case
    // name is tagged as part of the target, so "create interface shape" was not recognised.
    [GeneratedRegex(@"^(?:create|generate|build)\s+(?:(?:a|an|new)\s+)?interface\s+"
            + @"(?!(?:with|called|named|that|which|for|to|in|of|from)\b)(?<name>[A-Za-z_]\w*)"
            + @"(?:\s+with\s+.+)?" + MemberTail + "$", RegexOptions.IgnoreCase)]
    private static partial Regex CreateInterfaceRe { get; }

    // `list|show properties|methods [of|in|for] [class] <Class>`. The mapper took the third word as
    // the class - "list methods of Employee" looked for a class called of - and found none at all
    // in the documented "show methods Customer"; a lower-case name was not recognised.
    [GeneratedRegex(@"^(?<verb>list|show|display|view)\s+(?<what>properties|methods)\s+(?:(?:of|in|for|on)\s+)?(?:(?:the\s+)?class\s+)?"
            + @"(?<class>[A-Za-z_]\w*)\s*[.!?]?$", RegexOptions.IgnoreCase)]
    private static partial Regex MemberListRe { get; }

    // `show|analyze|delete|restore class <Class>`, ahead of the mapper, which did not recognise a
    // lower-case name ("show class customer" was "Command not recognized"). The verbs are the
    // mapper's own for these intents.
    [GeneratedRegex(@"^(?<verb>show|view|display|open|analy[sz]e|delete|remove|restore|recover)\s+(?:the\s+)?class\s+"
            + @"(?<class>[A-Za-z_]\w*)\s*[.!?]?$", RegexOptions.IgnoreCase)]
    private static partial Regex ClassVerbRe { get; }

    // `rename class <old> to|as <new>`, for the same reason; "as" was "A new class name is required".
    [GeneratedRegex(@"^rename\s+(?:the\s+)?class\s+(?<old>[A-Za-z_]\w*)\s+(?:to|as|into)\s+(?<new>[A-Za-z_]\w*)\s*[.!]?$", RegexOptions.IgnoreCase)]
    private static partial Regex RenameClassRe { get; }

    // `add [abstract|static] method <name> [returns <type>] to <Class>`, for the same reason: "add method save to
    // Circle" was not recognised.
    // Parameters in the C# form, `Ship(string address)`, or the English form,
    // `Ship with parameters address string`, before ` to <Class>`.
    [GeneratedRegex(@"^(?:add|create|generate)\s+(?:(?:a|an|new)\s+)?(?<mods>(?:(?:abstract|static)\s+)*)method\s+(?<method>[A-Za-z_]\w*)"
            + @"(?:\s*\((?<cparams>[^)]*)\))?"
            + $@"(?:\s+returns?\s+(?<returns>{MethodParameterParser.TypePattern}))?"
            // "returns" can follow the English list too: "Ship with parameters address string
            // returns bool to Order" read "string returns bool" as the type of address.
            + $@"(?:\s+{MethodParameterParser.EnglishLead}\s+(?<eparams>.+?)"
            + $@"(?:\s+returns?\s+(?<returns>{MethodParameterParser.TypePattern}))?)?"
            + @"\s+(?:to|for|in|on)\s+(?:class\s+(?=\S))?(?<class>[A-Za-z_]\w*)\s*[.!]?$", RegexOptions.IgnoreCase)]
    private static partial Regex AddMethodRe { get; }

    // The word after method, when it is not a name: Do-It, 2nd, Swap<T>.
    [GeneratedRegex(@"^(?:add|create|generate)\s+(?:(?:a|an|new)\s+)?(?:(?:abstract|static)\s+)*method\s+"
            + @"(?<name>\d\w*|[A-Za-z_]\w*(?:<[^>(]*>|[-.#/$@]\w+))(?=[\s(]).*\s(?:to|for|in|on)\s+(?:class\s+)?[A-Za-z_]\w*\s*[.!]?$", RegexOptions.IgnoreCase)]
    private static partial Regex BadMethodNameRe { get; }

    // The start of `add property ...`; the rest is CommandEntityExtractor.AddPropertyRe, which
    // reads the fields.
    [GeneratedRegex(@"^(?:add|create)\s+(?:(?:a|an|new)\s+)?(?:(?:readonly|private|static|required)\s+)*(?:property|field)\s", RegexOptions.IgnoreCase)]
    private static partial Regex AddPropertyStartRe { get; }

    // A word of `add property` that only AddPropertyRe reads (a default or a modifier). When the
    // line has one and AddPropertyRe does not match it, the line is refused with the form to type:
    // the mapper read such a line as a property with no name, on the current class.
    [GeneratedRegex(@"(?:^|\s)(?:default|readonly|private|static|required|=)(?=\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex AddPropertyWordRe { get; }

    // The class at the end of an `add property` line that AddPropertyRe could not read.
    [GeneratedRegex(@"\s(?:to|in|on|into)\s+(?:class\s+)?(?<class>[A-Za-z_]\w*)\s*[.!]?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AddPropertyClassRe { get; }

    /// <summary>The refusal of an <c>add property</c> line that names a default or a modifier in a
    /// place it is not read.</summary>
    internal const string AddPropertyForm =
        "This add property line could not be read. Type it as: add [readonly|private|static|required] property "
        + "<Name> <type> [default <value>] to <Class>. A default of more than one word goes in quotes: default \"New York\".";

    // `rename property <old> to <new> in <Class>`. The mapper's Table is keyed on
    // (verb, whole remainder), so it cannot match an argument-bearing form; and
    // Normalize maps field -> property, so the fields come from these groups.
    [GeneratedRegex(@"^rename\s+(?:property|field)\s+(?<old>\w+)\s+to\s+(?<new>\w+)(?:\s+(?:in|on|of)\s+(?<class>\w+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex RenamePropertyRe { get; }

    // `remove method <name> from <Class>` / `delete method <name> in <Class>`. Ahead of the
    // mapper, whose (delete|remove) + property rule would otherwise not see a method at all.
    [GeneratedRegex(@"^(?:remove|delete)\s+method\s+(?<method>\w+)(?:\s+(?:from|in|on|of)\s+(?<class>\w+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex DeleteMethodRe { get; }

    // `remove property <name> from <Class>`. Ahead of the mapper, which recognised it only with a
    // capitalised name: "remove property price from item" was not recognised at all.
    [GeneratedRegex(@"^(?:remove|delete|drop)\s+(?:the\s+)?(?:property\s+(?<property>\w+)|(?<property>\w+)\s+property)"
            + @"\s+(?:from|in|on|of)\s+(?:the\s+)?(?<class>\w+)(?:\s+class)?$", RegexOptions.IgnoreCase)]
    private static partial Regex DeletePropertyRe { get; }

    // `rename method <old> to <new> in <Class>`, shaped like RenamePropertyRe.
    [GeneratedRegex(@"^rename\s+method\s+(?<old>\w+)\s+to\s+(?<new>\w+)(?:\s+(?:in|on|of)\s+(?<class>\w+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex RenameMethodRe { get; }

    // `change (the) type of (property|field) <name> to <type> in <Class>` and
    // `retype (property|field) <name> to <type> in <Class>`. The type is any run of
    // non-spaces so `List<string>` and `decimal?` arrive whole and a malformed one reaches
    // the handler to be refused by name, rather than falling through to the mapper; inside
    // angle brackets (one level of nesting) spaces are allowed too, because that is how
    // `Dictionary<string, int>` is written.
    // `retype <class> <field> <type>` without "property" is the build-app review loop's own.
    // The class can come before the type too: `change type of Tax in Order to int`. It is read in one
    // place only, so a line that names two classes is not read as either of them.
    [GeneratedRegex(@"^(?:change\s+(?:the\s+)?type\s+of|retype)\s+(?:(?:property|field)\s+)?(?<property>\w+)"
            + @"(?:\s+(?:in|on|of)\s+(?<class>\w+))?"
            + @"\s+to\s+(?<type>(?:[^\s<]|<[^<>]*(?:<[^<>]*>[^<>]*)*>|<)+)"
            + @"(?(class)|(?:\s+(?:in|on|of)\s+(?<class>\w+))?)$", RegexOptions.IgnoreCase)]
    private static partial Regex ChangePropertyTypeRe { get; }

    // `remove (business) validation` naming a field — `from Employee.Name` or, as add
    // validation says it, `on Name in Employee` — or a number `show validation` printed:
    // `2 from Employee`. A bare `from Employee` is matched too, so the handler can say
    // which of those to type instead of the mapper guessing at it.
    [GeneratedRegex(@"^(?:remove|delete)\s+(?<business>business\s+)?validation(?:\s+rules?)?\s+"
            + @"(?:(?<number>\d+)\s+(?:from|in|on|of)\s+(?<class>\w+)"
            + @"|from\s+(?<class>\w+)\.(?<property>\w+)"
            + @"|(?:on|from)\s+(?<property>\w+)\s+(?:in|on|of)\s+(?<class>\w+)"
            + @"|(?:from|in|on|of)\s+(?<class>\w+))$", RegexOptions.IgnoreCase)]
    private static partial Regex RemoveValidationRe { get; }

    public static ParsedCommand Parse(string input, string workspace)
    {
        // Correct near-miss spellings of the distinctive validation keywords up
        // front (e.g. "busniess" -> "business") so the guards below and the
        // extractor both see canonical text. Only those keywords are touched;
        // entity names and rule text pass through unchanged.
        var text = KeywordCorrector.Correct((input ?? string.Empty).Trim());

        if (LiteralCommandTable.TryResolve(text, out var literalIntent))
            return new ParsedCommand { Intent = literalIntent, OriginalSentence = input ?? string.Empty, Confidence = 1.0 };

        // The pattern guards, in order: the first that returns a command wins (CommandGuards.cs).
        foreach (var guard in Guards)
        {
            if (guard.TryParse(text, input, workspace) is { } guarded)
                return guarded;
        }

        SemanticResult? analysis = NlpActionProvider.Analyze(input ?? string.Empty);
        var intent = NlpCommandMapper.ResolveIntent(analysis);
        var command = CommandEntityExtractor.Extract(input ?? string.Empty, intent, workspace);
        command.Confidence = analysis?.Confidence ?? 0d;
        return command;
    }

    // A command on one class, named as typed in any case.
    private static ParsedCommand ClassCommand(IntentType intent, string typed, string? input, string workspace) =>
        new()
        {
            Intent = intent,
            ClassName = DeclaredClassName(workspace, typed),
            OriginalSentence = input ?? string.Empty,
            Confidence = 1.0
        };

    /// <summary>
    /// The class name as the workspace declares it, so "orderline"
    /// finds OrderLine; else the typed name PascalCased, as create class makes it. A deleted class
    /// is not in the workspace, and restore class matches its name without regard to case.
    /// </summary>
    internal static string DeclaredClassName(string workspace, string typed)
    {
        try
        {
            // Any project on purpose: this only restores the declared casing of a typed name.
            if (ClassFiles.FileOf(workspace, typed) is { } file)
                return ClassFiles.DeclaredName(file, typed) ?? Path.GetFileNameWithoutExtension(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return CommandEntityExtractor.ToPascalCase(typed);
    }

    // A guard's optional `class` group, or the class the session is on.
    private static string ClassOrCurrent(Match match) =>
        match.Groups["class"].Success
            ? match.Groups["class"].Value.Trim()
            : SessionContext.CurrentClass ?? string.Empty;

    /// <summary>Whether <see cref="ClassOrCurrent"/> took the class from the session.</summary>
    private static bool FromSession(Match match) =>
        !match.Groups["class"].Success && !string.IsNullOrEmpty(SessionContext.CurrentClass);

    // generate too, as the create-class parser takes it: "generate class Dice and add method Roll"
    // was refused as two commands.
    [GeneratedRegex(@"\b(?:create|generate)\s+(?:(?:a|an|new)\s+)?(?:(?:abstract|sealed|static)\s+)*(?:class|record|struct|enum|interface)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CreatesAType { get; }

    [GeneratedRegex(@"^(?:add|create|generate)\s+(?:(?:a|an|new)\s+)?(?:(?:abstract|readonly|private|static|required)\s+)*"
        + @"(?:property|field|method|function)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MemberAddition { get; }

    // "remove property Name from Item and add property Title string to Item": one line runs one
    // command, so a line that holds more is refused whole, with each command listed.
    // Where a further command starts inside a line: "and", "then", a comma or a semicolon before a
    // command verb and what it acts on, or before a member addition with modifiers ("and add required
    // property"). The verbs and kinds of a member addition are the create-class parser's (MemberTail).
    [GeneratedRegex(@"(?:\s+(?:and|then)|\s*[,;])\s+(?:then\s+)?(?=(?:(?:add|create|generate|remove|delete|drop|rename|change|retype)\s+"
        + @"(?:(?:a|an|the|new)\s+)?(?:property|field|method|function|class|interface|project|validation|value|constructor)\b"
        + @"|(?:add|create|generate)\s+(?:(?:a|an|new)\s+)?(?:(?:abstract|readonly|private|static|required)\s+)+"
        + @"(?:property|field|method|function)\b))", RegexOptions.IgnoreCase)]
    private static partial Regex NextCommandRe { get; }

    // Where a line names a type, the whole word there: after the kind word of a create, a delete, show,
    // analyze, restore or rename; the new name of a rename; and the class a member goes to.
    [GeneratedRegex(@"^(?:(?:create|add|generate|delete|remove|drop|show|analyze|restore|rename)\s+(?:(?:a|an|the|new)\s+)?"
        + @"(?:(?:abstract|sealed|static)\s+)*(?:class|record(?:\s+(?:class|struct))?|struct|enum|interface)\s+(?:(?:called|named)\s+)?(?<name>\S+)"
        + @"(?:\s+to\s+(?<name>\S+)$)?"
        + @"|(?:add|create)\s+.*\b(?:property|field|method|function)\b.*\s(?:to|in)\s+(?:class\s+)?(?<name>\S+)$)", RegexOptions.IgnoreCase)]
    private static partial Regex NamedType { get; }

    // A name with a character in it that C# does not take: Order-Line, Sales.Tax, Order#2. Not a
    // list, a base (Sled:Shape), a type argument or a file name (Order.cs).
    [GeneratedRegex(@"^[A-Za-z_]\w*[^\w\s:,;<>(){}\[\]""'=]+\w[^\s:,;<>(){}\[\]""'=]*$")]
    private static partial Regex CutNameRe { get; }

    /// <summary>
    /// The type name in <paramref name="text"/> that a parse would cut at a character C# does not take,
    /// or null. "delete class Order-Line" was read as Order, and deleted it.
    /// </summary>
    internal static string? CutName(string text) =>
        NamedType.Match(text).Groups["name"].Captures
            .Select(c => c.Value.TrimEnd('.', '!', '?', ',', ';'))
            .FirstOrDefault(n => CutNameRe.IsMatch(n) && !n.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));

    // The class a member addition names at its end: "... to|for|in|on|into [the] [class] Customer [class]".
    [GeneratedRegex(@"\s(?:to|for|in|on|into)\s+(?:(?:the|this)\s+)?(?:(?:class|record|struct|interface)\s+)?(?<name>[A-Za-z_]\w*)"
        + @"(?:\s+(?:class|record|struct|interface))?\s*[.!]?$", RegexOptions.IgnoreCase)]
    private static partial Regex MemberTarget { get; }

    // The name of the type a create command makes, right after its kind word.
    [GeneratedRegex(@"\G\s+(?:(?:called|named)\s+)?(?<name>[A-Za-z_]\w*)", RegexOptions.IgnoreCase)]
    private static partial Regex CreatedName { get; }

    /// <summary>
    /// The commands in <paramref name="text"/>, when it holds more than one; a build app description
    /// is prose, and is never split.
    /// </summary>
    /// <remarks>
    /// "create class Employee and add method AddEmployee": the members of the class being created
    /// are one command that the create-class parser reads whole. Each part after the create is
    /// checked on its own: a member for another class ("and add property Size int to Shape") or any
    /// other command is a command of its own, wherever it is in the line - only the end of the line
    /// was checked, so a member for another class in the middle went onto the new class.
    /// </remarks>
    internal static IReadOnlyList<string>? TwoCommands(string text)
    {
        if (text.StartsWith("build app", StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = Parts(text);
        if (parts.Count < 2)
            return null;

        // Each command, as a list of parts: a member for the type the latest create makes (no class
        // named, or that type's name) joins that create, wherever it is in the line.
        var commands = new List<List<string>>();
        List<string>? latestCreate = null;
        Match? createdName = null;
        foreach (var part in parts)
        {
            var created = CreatesAType.Match(part);
            if (created.Success)
            {
                latestCreate = [part];
                createdName = CreatedName.Match(part, created.Index + created.Length);
                commands.Add(latestCreate);
            }
            else if (latestCreate is not null && MemberAddition.IsMatch(part) && IsFor(part, createdName!))
                latestCreate.Add(part);
            else
                commands.Add([part]);
        }

        return commands.Count < 2 ? null : [.. commands.Select(c => string.Join(" and ", c))];
    }

    /// <summary>Whether the member addition <paramref name="part"/> is for the type <paramref name="createdName"/>
    /// read: it names no class, or that one.</summary>
    private static bool IsFor(string part, Match createdName)
    {
        // "to the class" / "to this class": the type being created, so the line was refused as
        // two commands.
        if (CommandEntityExtractor.OwnTypeTarget.IsMatch(part))
            return true;

        var target = MemberTarget.Match(part);
        return !target.Success
            || (createdName.Success
                && target.Groups["name"].Value.Equals(createdName.Groups["name"].Value, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// <paramref name="text"/> cut where each further command starts (<see cref="NextCommandRe"/>).
    /// The cuts are found on the text with each quoted value masked at the same length, so a
    /// separator inside a default ("x, add property y") is part of the value.
    /// </summary>
    private static List<string> Parts(string text)
    {
        var parts = new List<string>();
        var start = 0;
        foreach (Match next in NextCommandRe.Matches(CommandEntityExtractor.WithQuotedTextMasked(text)))
        {
            if (next.Index == 0)
                continue;
            parts.Add(text[start..next.Index].Trim().TrimEnd(',', ';').TrimEnd());
            start = next.Index + next.Length;
        }

        parts.Add(text[start..].Trim());
        return parts;
    }

    /// <summary>Outcome of running one command: whether the action succeeded
    /// (<see cref="Handled"/>) and, distinctly, whether the input was a
    /// command we understood at all (<paramref name="Recognized"/>). A recognized
    /// command whose handler fails for a real reason ("No project selected") is
    /// Handled=false but Recognized=true, so the CLI must not offer it the
    /// "did you mean" help meant for genuinely unintelligible input.</summary>
    /// <param name="NeededAi">True when the rules could not read the input and the AI's reading was
    /// accepted: a script, which never asks the AI, could not replay it as typed.</param>
    /// <param name="Result">How the command turned out; nothing found is handled, not failed.</param>
    public readonly record struct RunResult(CommandResult Result, bool Recognized, bool NeededAi = false)
    {
        /// <summary>Whether the command did not fail (<see cref="CommandResult.Ok"/>).</summary>
        public bool Handled => Result.Ok;

        public CommandOutcome Outcome => Result.Outcome;
    }

    /// <summary>Parse then execute one command. The demo shortcut and the NLE
    /// analysis callback (for display) live here so callers need only one entry.</summary>
    public static bool Run(
        string input,
        ref ProjectMetaData? project,
        List<PropertyRule> configuredRules,
        string workspace,
        Action<ProjectMetaData?> setLastCreatedProject,
        Action<SemanticResult?>? onAnalyzed = null)
        => RunDetailed(input, ref project, configuredRules, workspace, setLastCreatedProject, onAnalyzed).Handled;

    /// <summary>As <see cref="Run"/>, but also reports whether the input was
    /// recognized as a command (see <see cref="RunResult"/>).
    ///
    /// <paramref name="aiResolver"/> is consulted ONLY when rule-based parsing yields
    /// Unknown, and only when <paramref name="confirmAi"/> is also supplied — so the AI
    /// can never change, delay or degrade a command that already works today. With both
    /// null this method behaves exactly as it did before the AI layer existed.</summary>
    public static RunResult RunDetailed(
        string input,
        ref ProjectMetaData? project,
        List<PropertyRule> configuredRules,
        string workspace,
        Action<ProjectMetaData?> setLastCreatedProject,
        Action<SemanticResult?>? onAnalyzed = null,
        IIntentResolver? aiResolver = null,
        Func<AiResolution, bool>? confirmAi = null,
        CancellationToken ct = default)
    {
        // `demo` used to be intercepted here, printing CommandHandlingService.BuildDemo()'s canned
        // Customer class with its comment markers stripped — creating nothing, explaining nothing,
        // and running no workflow while the catalog called it one. It is now DemoCommand in the CLI,
        // which runs real commands back through this very method, so the demo cannot drift from
        // what the tool actually does.

        // Parsing moves the current class before the handler runs ("create class Class1" sets it
        // even when Class1 exists and the create is refused). A command that fails must leave the
        // session as it found it: otherwise the undo journal sees a changed state, records an empty
        // entry for the refusal and clears redo.
        var before = ParsingStateSnapshot.Capture();

        // Refused before it is parsed: a parse reads one half, and the half it read was not
        // always the first one.
        if (TwoCommands((input ?? string.Empty).Trim()) is { } commands)
        {
            string[] counts = ["two", "three", "four", "five", "six", "seven", "eight", "nine"];
            var count = commands.Count - 2 < counts.Length
                ? counts[commands.Count - 2]
                : commands.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Output.Error($"This line holds {count} commands. Type them one at a time:");
            foreach (var part in commands)
                Output.Detail($"  {part}");
            return new RunResult(new CommandResult(CommandOutcome.Failed, []), Recognized: true, NeededAi: false);
        }

        if (CutName((input ?? string.Empty).Trim()) is { } cut)
        {
            Output.Error($"'{cut}' is not a valid class name: use letters, digits and _, starting with a letter. Nothing was changed.");
            return new RunResult(new CommandResult(CommandOutcome.Failed, []), Recognized: true, NeededAi: false);
        }

        if (onAnalyzed is not null)
            onAnalyzed(NlpActionProvider.Analyze(input ?? string.Empty));

        var command = Parse(input ?? string.Empty, workspace);

        var neededAi = false;

        if (command.Intent == IntentType.Unknown && aiResolver is not null && confirmAi is not null)
        {
            var resolution = aiResolver.Resolve(input ?? string.Empty, ct);

            // The Unknown check is not redundant with the resolver contract: a resolver
            // may legally return a non-null resolution, and nothing stops that
            // resolution being Unknown. Confirming it would ask the user to approve
            // "I don't know", and accepting would mark the command Recognized while
            // executing nothing.
            if (resolution is not null &&
                resolution.Intent != IntentType.Unknown &&
                confirmAi(resolution))
            {
                command = CommandEntityExtractor.Extract(
                    input ?? string.Empty, resolution.Intent, workspace);
                command.Confidence = resolution.Confidence;
                neededAi = true;
            }
        }

        var recognized = command.Intent != IntentType.Unknown;
        var result = CommandHandlingService.Run(command, ref project, configuredRules, workspace, setLastCreatedProject);

        // Only a failure puts the parse state back: a command that found nothing still ran.
        if (!result.Ok)
            before.Restore();
        return new RunResult(result, recognized, neededAi);
    }
}
