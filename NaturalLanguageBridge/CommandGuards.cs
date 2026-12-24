using System.Text.RegularExpressions;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Service;

namespace NaturalLanguageBridge;

/// <summary>
/// One pattern guard of <see cref="CommandFront.Parse"/>: the intents it can produce, and the parse
/// itself, which returns null when the line is not its own (the next guard is then tried).
/// </summary>
/// <param name="Name">The guard, as tests and failure messages name it.</param>
/// <param name="Produces">Every intent <paramref name="TryParse"/> can return.</param>
/// <param name="TryParse">(text after keyword correction, the input as typed, workspace) to a command, or null.</param>
public sealed partial record CommandGuard(
    string Name,
    IReadOnlyList<IntentType> Produces,
    Func<string, string?, string, ParsedCommand?> TryParse);

public static partial class CommandFront
{
    /// <summary>
    /// The pattern guards, in the order <see cref="Parse"/> tries them: the first that returns a
    /// command wins. They run after the literal table and before the intent mapper. Order matters
    /// (`create class library X` is a project, `Order inherits X` is not a create), so a new guard
    /// goes where its phrases must win, and the order tests say which phrases each guard owns.
    /// </summary>
    public static IReadOnlyList<CommandGuard> Guards { get; } =
    [
        new("ClassesInProject", [IntentType.ListClassesInProject], ParseClassesInProject),
        new("UseProject", [IntentType.UseProject], ParseUseProject),
        new("ClassInherit", [IntentType.ClassInherit], ParseClassInherit),
        new("CreateProject", [IntentType.CreateProject], ParseCreateProject),
        new("TypeKind", [IntentType.CreateClass], ParseTypeKind),
        new("CreateClass", [IntentType.CreateClass], ParseCreateClass),
        new("CreateEnum", [IntentType.CreateEnum], ParseCreateEnum),
        new("EnumValue", [IntentType.AddEnumValue, IntentType.RemoveEnumValue], ParseEnumValue),
        new("AddConstructor", [IntentType.AddConstructor], ParseAddConstructor),
        new("CreateInterface", [IntentType.CreateInterface], ParseCreateInterface),
        new("MemberList", [IntentType.ListProperties, IntentType.ListMethods], ParseMemberList),
        new("ClassVerb",
            [IntentType.ShowClass, IntentType.DeleteClass, IntentType.RestoreClass, IntentType.AnalyzeClass],
            ParseClassVerb),
        new("RenameClass", [IntentType.RenameClass], ParseRenameClass),
        new("AddMethod", [IntentType.CreateMethod], ParseAddMethod),
        new("AddProperty", [IntentType.CreateProperty], ParseAddProperty),
        new("AddPropertyUnread", [IntentType.CreateProperty], ParseAddPropertyUnread),
        new("RenameProperty", [IntentType.RenameProperty], ParseRenameProperty),
        new("DeleteMethod", [IntentType.DeleteMethod], ParseDeleteMethod),
        new("DeleteProperty", [IntentType.DeleteProperty], ParseDeleteProperty),
        new("RenameMethod", [IntentType.RenameMethod], ParseRenameMethod),
        new("ChangePropertyType", [IntentType.ChangePropertyType], ParseChangePropertyType),
        new("RemoveValidation",
            [IntentType.RemoveValidation, IntentType.RemoveBusinessValidation], ParseRemoveValidation),
        new("AddBusinessValidation", [IntentType.AddBusinessValidation], ParseAddBusinessValidation),
        new("ShowBusinessValidation", [IntentType.ShowBusinessValidation], ParseShowBusinessValidation),
        new("AddValidation", [IntentType.AddValidation], ParseAddValidation),
        new("ShowValidation", [IntentType.ShowValidation], ParseShowValidation),
        new("GenerateValidator", [IntentType.GenerateValidator], ParseGenerateValidator),
    ];

    /// <summary>The intents the guards can produce, in guard order: computed from
    /// <see cref="CommandGuard.Produces"/>, so it cannot miss a guard. The reachable-intent gate test
    /// reads it to check each intent has a handler behind it.</summary>
    /// <remarks>Declared after <see cref="Guards"/> in this file, so it is initialised after it.</remarks>
    public static IReadOnlyCollection<IntentType> GuardedIntents { get; } =
        [.. Guards.SelectMany(g => g.Produces).Distinct()];

    private static ParsedCommand? ParseClassesInProject(string text, string? input, string workspace)
    {
        var classesIn = ClassesInProject.Match(text);
        if (classesIn.Success)
            return new ParsedCommand
            {
                Intent = IntentType.ListClassesInProject,
                ProjectName = classesIn.Groups["project"].Value.Trim(),
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };
        return null;
    }

    private static ParsedCommand? ParseUseProject(string text, string? input, string workspace)
    {
        var useMatch = UseProjectRe.Match(text);
        if (useMatch.Success)
            return new ParsedCommand
            {
                Intent = IntentType.UseProject,
                ProjectName = useMatch.Groups["project"].Value.Trim(),
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };
        return null;
    }

    private static ParsedCommand? ParseClassInherit(string text, string? input, string workspace)
    {
        var inheritMatch = ClassInheritRe.Match(text);
        if (inheritMatch.Success)
        {
            var implements = inheritMatch.Groups["verb"].Value.StartsWith("implement", StringComparison.OrdinalIgnoreCase);
            var typeNames = ReadTypeNames(inheritMatch.Groups["types"].Value, single: !implements);
            if (typeNames is not null)
                return new ParsedCommand
                {
                    Intent = IntentType.ClassInherit,
                    ClassName = inheritMatch.Groups["class"].Value.Trim(),
                    BaseClass = implements ? string.Empty : typeNames[0],
                    Interfaces = implements ? typeNames : [],
                    OriginalSentence = input ?? string.Empty,
                    Confidence = 1.0
                };
        }
        return null;
    }

    private static ParsedCommand? ParseCreateProject(string text, string? input, string workspace)
    {
        if (CreateProjectRe.IsMatch(text))
        {
            var projectCmd = CommandEntityExtractor.Extract(text, IntentType.CreateProject, workspace);
            projectCmd.OriginalSentence = input ?? string.Empty;
            projectCmd.Confidence = 1.0;
            return projectCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseTypeKind(string text, string? input, string workspace)
    {
        var kindMatch = TypeKindRe.Match(text);
        if (kindMatch.Success
            && (kindMatch.Groups["mods"].Value.Length > 0
                || !kindMatch.Groups["kind"].Value.Equals("class", StringComparison.OrdinalIgnoreCase)))
        {
            var rest = kindMatch.Groups["rest"].Value;
            var library = kindMatch.Groups["kind"].Value.Equals("class", StringComparison.OrdinalIgnoreCase)
                ? ClassLibraryRestRe.Match(rest)
                : Match.Empty;

            // `create static class library X`: a class library is a project, which takes no modifier.
            // Refused here, so the line is not read as a class or a project and nothing is created.
            if (library.Success && library.Groups["name"].Success)
                return ModifiedClassLibrary(kindMatch, library, input);

            // `create static class Library [with ...|inherits ...]`: a class named Library. Parsed with a
            // placeholder name, as `create class Library` alone is the project phrasing.
            if (library.Success)
                rest = LibraryPlaceholder + rest[library.Groups["word"].Length..];

            var plain = Parse($"{kindMatch.Groups["verb"].Value} class {rest}", workspace);
            if (plain.Intent == IntentType.CreateClass)
            {
                if (library.Success)
                {
                    plain.ClassName = "Library";
                    SessionContext.CurrentClass = "Library";
                }

                // A struct has no base: after `:` every name is an interface (C# says the same).
                if (kindMatch.Groups["kind"].Value.EndsWith("struct", StringComparison.OrdinalIgnoreCase)
                    && plain.BaseClass is { Length: > 0 }
                    && Regex.IsMatch(kindMatch.Groups["rest"].Value, @"^[A-Za-z_]\w*\s*:"))
                {
                    plain.Interfaces.Insert(0, plain.BaseClass);
                    plain.BaseClass = null;
                }

                ApplyKind(plain, kindMatch);
                plain.OriginalSentence = input ?? string.Empty;
                return plain;
            }
        }
        return null;
    }

    // `library` after a modified `class`, and the project name after it when one follows. A create class
    // word or tail (`with`, `inherits`, `:` ...) is no name: `create static class Library with ...` is a class.
    [GeneratedRegex(@"^(?<word>library)\b(?:\s+(?!(?:with|having|and|inherits?|extends|implements?|derives|derived|called|named|that|which|for|to|in|of|from)\b)"
            + @"(?<name>[A-Za-z_][\w.]*))?", RegexOptions.IgnoreCase)]
    private static partial Regex ClassLibraryRestRe { get; }

    private const string LibraryPlaceholder = "LibraryClassPlaceholder";

    private static ParsedCommand ModifiedClassLibrary(Match kindMatch, Match library, string? input)
    {
        var modifier = kindMatch.Groups["mods"].Value
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0].ToLowerInvariant();
        var name = library.Groups["name"].Value;
        var cmd = new ParsedCommand
        {
            Intent = IntentType.CreateClass,
            ClassName = library.Groups["name"].Value,
            OriginalSentence = input ?? string.Empty,
            Confidence = 1.0
        };
        cmd.Metadata[ParsedCommand.KindErrorKey] =
            $"A class library is a project, and a project cannot be {modifier}. "
            + $"Did you mean 'create class library {name}' or 'create {modifier} class {name}'?";
        return cmd;
    }

    private static ParsedCommand? ParseCreateClass(string text, string? input, string workspace)
    {
        var createClassMatch = CreateClassRe.Match(text);
        if (createClassMatch.Success)
        {
            // `B : Shape` reads as `B inherits Shape`; the extractor already reads the inherits form.
            var colon = createClassMatch.Groups["colon"];
            var extractText = colon.Success
                ? string.Concat(text.AsSpan(0, colon.Index), " inherits ", text.AsSpan(colon.Index + colon.Length))
                : text;
            var createCmd = CommandEntityExtractor.Extract(extractText, IntentType.CreateClass, workspace);
            // After `:`, inherits, extends or derives from, the first name is the base and the rest are
            // interfaces, as typed (the project compile refuses a wrong kind). `implements` keeps all as
            // interfaces. Both come from the `types` group, never from the extractor: its list ran to the
            // end of the line, so "implements IShape and add method Area" gained an interface
            // "add method Area", and "ICommand" split at its "and" into "IComm".
            var clause = createClassMatch.Groups["clause"].Value;
            if (createClassMatch.Groups["types"].Success)
            {
                var names = Regex.Split(createClassMatch.Groups["types"].Value, @"\s*,\s*|\s+and\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                var implements = clause.StartsWith("implement", StringComparison.OrdinalIgnoreCase);
                if (!implements)
                    createCmd.BaseClass = CommandEntityExtractor.ToPascalCase(names[0]);
                createCmd.Interfaces.Clear();
                createCmd.Interfaces.AddRange(implements ? names : names.Skip(1));
            }
            createCmd.ClassName = CommandEntityExtractor.ToPascalCase(createClassMatch.Groups["class"].Value);
            createCmd.OriginalSentence = input ?? string.Empty;
            createCmd.Confidence = 1.0;
            SessionContext.CurrentClass = createCmd.ClassName;
            return createCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseCreateEnum(string text, string? input, string workspace)
    {
        var createEnumMatch = CreateEnumRe.Match(text);
        if (createEnumMatch.Success)
        {
            // Fields from this guard's own groups, on the raw text (Normalize rewrites model/entity/object).
            var name = CommandEntityExtractor.ToPascalCase(createEnumMatch.Groups["name"].Value);
            var enumCmd = new ParsedCommand
            {
                Intent = IntentType.CreateEnum,
                Kind = DeclaredKind.Enum,
                ClassName = name,
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };

            if (createEnumMatch.Groups["bad"].Success)
                enumCmd.Metadata[ParsedCommand.KindErrorKey] =
                    "An enum cannot inherit from a type or implement an interface.";
            else if (EnumValueParser.TryParse(createEnumMatch.Groups["values"].Value, out var enumValues, out var enumError))
                enumCmd.EnumValues = enumValues;
            else
                enumCmd.Metadata[ParsedCommand.KindErrorKey] = enumError!;

            SessionContext.CurrentClass = name;
            return enumCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseEnumValue(string text, string? input, string workspace)
    {
        var enumValueMatch = EnumValueRe.Match(text);
        if (enumValueMatch.Success)
        {
            var adding = enumValueMatch.Groups["add"].Success;
            var valueCmd = new ParsedCommand
            {
                Intent = adding ? IntentType.AddEnumValue : IntentType.RemoveEnumValue,
                Kind = DeclaredKind.Enum,
                ClassName = enumValueMatch.Groups["enum"].Value,
                EnumValues = [enumValueMatch.Groups["value"].Value],
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };

            // The one rule for a value's name (EnumValueParser), checked here because the service
            // cannot reach it; a removed value only has to match one, so it is not checked.
            if (adding && !EnumValueParser.TryParse(valueCmd.EnumValues[0], out _, out var valueError))
                valueCmd.Metadata[ParsedCommand.KindErrorKey] = valueError!;

            return valueCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseAddConstructor(string text, string? input, string workspace)
    {
        var constructorMatch = AddConstructorRe.Match(text);
        if (constructorMatch.Success)
        {
            // Fields from this guard's own groups, on the raw text (Normalize rewrites model/entity/object).
            var constructorCmd = new ParsedCommand
            {
                Intent = IntentType.AddConstructor,
                ClassName = constructorMatch.Groups["class"].Value,
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };

            // The list may come before the class or after it: each capture is a part of it.
            constructorCmd.ConstructorProperties =
            [
                .. constructorMatch.Groups["props"].Captures
                    .SelectMany(c => Regex.Split(c.Value, @"\s*(?:,|\band\b)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    .Where(p => p.Length > 0)
            ];

            // `add a default constructor to Order`: one that takes nothing, not every property.
            if (constructorMatch.Groups["empty"].Success)
            {
                if (constructorCmd.ConstructorProperties.Count > 0)
                    constructorCmd.Metadata[ParsedCommand.ConstructorErrorKey] =
                        $"A default constructor takes no properties. Type add default constructor to {constructorCmd.ClassName}, "
                        + $"or add constructor with {string.Join(" and ", constructorCmd.ConstructorProperties)} to {constructorCmd.ClassName}.";
                constructorCmd.ConstructorParameterless = true;
            }

            return constructorCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseCreateInterface(string text, string? input, string workspace)
    {
        var createInterfaceMatch = CreateInterfaceRe.Match(text);
        if (createInterfaceMatch.Success)
        {
            var interfaceCmd = CommandEntityExtractor.Extract(text, IntentType.CreateInterface, workspace);

            // The one rule (InterfaceNaming): IShape kept, anything else PascalCased and prefixed.
            var name = InterfaceNaming.NameFor(createInterfaceMatch.Groups["name"].Value);

            interfaceCmd.InterfaceName = name;
            interfaceCmd.ClassName = name;
            interfaceCmd.OriginalSentence = input ?? string.Empty;
            interfaceCmd.Confidence = 1.0;
            SessionContext.CurrentClass = name;
            return interfaceCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseMemberList(string text, string? input, string workspace)
    {
        var memberListMatch = MemberListRe.Match(text);
        if (memberListMatch.Success)
            return ClassCommand(
                memberListMatch.Groups["what"].Value.Equals("methods", StringComparison.OrdinalIgnoreCase)
                    ? IntentType.ListMethods
                    : IntentType.ListProperties,
                memberListMatch.Groups["class"].Value, input, workspace);
        return null;
    }

    private static ParsedCommand? ParseClassVerb(string text, string? input, string workspace)
    {
        var classVerbMatch = ClassVerbRe.Match(text);
        if (classVerbMatch.Success)
        {
            var verb = classVerbMatch.Groups["verb"].Value.ToLowerInvariant();
            var classIntent = verb switch
            {
                "delete" or "remove" => IntentType.DeleteClass,
                "restore" or "recover" => IntentType.RestoreClass,
                "analyze" or "analyse" => IntentType.AnalyzeClass,
                _ => IntentType.ShowClass,
            };
            return ClassCommand(classIntent, classVerbMatch.Groups["class"].Value, input, workspace);
        }
        return null;
    }

    private static ParsedCommand? ParseRenameClass(string text, string? input, string workspace)
    {
        var renameClassMatch = RenameClassRe.Match(text);
        if (renameClassMatch.Success)
        {
            var renameClassCmd = ClassCommand(
                IntentType.RenameClass, renameClassMatch.Groups["old"].Value, input, workspace);
            // The new name as typed: the rename service refuses one that is no identifier.
            renameClassCmd.NewClassName = renameClassMatch.Groups["new"].Value;
            return renameClassCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseAddMethod(string text, string? input, string workspace)
    {
        var addMethodMatch = AddMethodRe.Match(text);
        if (addMethodMatch.Success)
        {
            var addMethodCmd = ClassCommand(
                IntentType.CreateMethod, addMethodMatch.Groups["class"].Value, input, workspace);
            addMethodCmd.MethodName = CommandEntityExtractor.ToPascalCase(addMethodMatch.Groups["method"].Value);
            // abstract or static before the word method; C# allows a class method only one of them.
            var mods = addMethodMatch.Groups["mods"].Value.ToLowerInvariant();
            var isAbstract = Regex.IsMatch(mods, @"\babstract\b");
            var isStatic = Regex.IsMatch(mods, @"\bstatic\b");
            if (isAbstract && isStatic)
                addMethodCmd.Metadata[ParsedCommand.KindErrorKey] = "A method cannot be both abstract and static.";
            else if (isAbstract)
                addMethodCmd.Modifier = TypeModifier.Abstract;
            else if (isStatic)
                addMethodCmd.Modifier = TypeModifier.Static;
            addMethodCmd.ReturnType = addMethodMatch.Groups["returns"].Success
                ? addMethodMatch.Groups["returns"].Value
                : "void";

            var (parameterText, order) = addMethodMatch.Groups["cparams"].Success
                ? (addMethodMatch.Groups["cparams"].Value, MethodParameterParser.Order.TypeFirst)
                : (addMethodMatch.Groups["eparams"].Value, MethodParameterParser.Order.NameFirst);

            // A list that cannot be read is carried to the handler, which refuses the method by
            // that reason: dropping the list would write a method the user did not ask for.
            if (MethodParameterParser.TryParse(parameterText, order, out var parameters, out var error))
                addMethodCmd.Parameters = parameters;
            else
                addMethodCmd.Metadata[ParsedCommand.ParameterErrorKey] = error!;

            return addMethodCmd;
        }

        // A name with a character in it that a name cannot have ("Do-It", "Swap<T>(T a)") fell to the
        // mapper, which answered "A method name is required." to a line that gives one.
        var badName = BadMethodNameRe.Match(text);
        if (badName.Success)
        {
            var name = badName.Groups["name"].Value;
            return new ParsedCommand
            {
                Intent = IntentType.CreateMethod,
                MethodName = name,
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0,
                Metadata =
                {
                    [ParsedCommand.ParameterErrorKey] = name.Contains('<')
                        ? "a method with type parameters cannot be added here. Type it in the file."
                        : "it is not a valid method name: use letters, digits and _, starting with a letter."
                }
            };
        }
        return null;
    }

    // `add property <name> [<type>] to <Class>`, ahead of the mapper, which needs a capitalised
    // name to see a property: "add property note string to Circle" was not recognised, and a
    // name that is no identifier ("9x") never reached the handler to be refused by name.
    private static ParsedCommand? ParseAddProperty(string text, string? input, string workspace)
    {
        if (AddPropertyStartRe.IsMatch(text) && CommandEntityExtractor.AddPropertyRe.IsMatch(text))
        {
            var addPropertyCmd = CommandEntityExtractor.Extract(text, IntentType.CreateProperty, workspace);
            addPropertyCmd.OriginalSentence = input ?? string.Empty;
            addPropertyCmd.Confidence = 1.0;
            return addPropertyCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseAddPropertyUnread(string text, string? input, string workspace)
    {
        if (AddPropertyStartRe.IsMatch(text) && AddPropertyWordRe.IsMatch(text))
        {
            // Not the current class: the line named one, or the refusal names none.
            var unread = new ParsedCommand
            {
                Intent = IntentType.CreateProperty,
                ClassName = AddPropertyClassRe.Match(text) is { Success: true } named
                    ? named.Groups["class"].Value
                    : string.Empty,
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };
            unread.Metadata[ParsedCommand.PropertyErrorKey] = AddPropertyForm;
            return unread;
        }
        return null;
    }

    private static ParsedCommand? ParseRenameProperty(string text, string? input, string workspace)
    {
        var renamePropertyMatch = RenamePropertyRe.Match(text);
        if (renamePropertyMatch.Success)
        {
            var renameCmd = new ParsedCommand
            {
                Intent = IntentType.RenameProperty,
                PropertyName = renamePropertyMatch.Groups["old"].Value.Trim(),
                NewPropertyName = renamePropertyMatch.Groups["new"].Value.Trim(),
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };

            renameCmd.ClassName = renamePropertyMatch.Groups["class"].Success
                ? renamePropertyMatch.Groups["class"].Value.Trim()
                : SessionContext.CurrentClass ?? string.Empty;
            renameCmd.ClassFromSession = FromSession(renamePropertyMatch);

            return renameCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseDeleteMethod(string text, string? input, string workspace)
    {
        var deleteMethodMatch = DeleteMethodRe.Match(text);
        if (deleteMethodMatch.Success)
            return new ParsedCommand
            {
                Intent = IntentType.DeleteMethod,
                MethodName = deleteMethodMatch.Groups["method"].Value.Trim(),
                ClassName = ClassOrCurrent(deleteMethodMatch),
                ClassFromSession = FromSession(deleteMethodMatch),
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };
        return null;
    }

    private static ParsedCommand? ParseDeleteProperty(string text, string? input, string workspace)
    {
        var deletePropertyMatch = DeletePropertyRe.Match(text);
        if (deletePropertyMatch.Success)
            return new ParsedCommand
            {
                Intent = IntentType.DeleteProperty,
                PropertyName = deletePropertyMatch.Groups["property"].Value.Trim(),
                ClassName = deletePropertyMatch.Groups["class"].Value.Trim(),
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };
        return null;
    }

    private static ParsedCommand? ParseRenameMethod(string text, string? input, string workspace)
    {
        var renameMethodMatch = RenameMethodRe.Match(text);
        if (renameMethodMatch.Success)
            return new ParsedCommand
            {
                Intent = IntentType.RenameMethod,
                MethodName = renameMethodMatch.Groups["old"].Value.Trim(),
                NewMethodName = renameMethodMatch.Groups["new"].Value.Trim(),
                ClassName = ClassOrCurrent(renameMethodMatch),
                ClassFromSession = FromSession(renameMethodMatch),
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };
        return null;
    }

    private static ParsedCommand? ParseChangePropertyType(string text, string? input, string workspace)
    {
        var changeTypeMatch = ChangePropertyTypeRe.Match(text);
        if (changeTypeMatch.Success)
            return new ParsedCommand
            {
                Intent = IntentType.ChangePropertyType,
                PropertyName = changeTypeMatch.Groups["property"].Value.Trim(),
                PropertyType = changeTypeMatch.Groups["type"].Value.Trim(),
                ClassName = ClassOrCurrent(changeTypeMatch),
                ClassFromSession = FromSession(changeTypeMatch),
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };
        return null;
    }

    private static ParsedCommand? ParseRemoveValidation(string text, string? input, string workspace)
    {
        var removeValidationMatch = RemoveValidationRe.Match(text);
        if (removeValidationMatch.Success)
            return new ParsedCommand
            {
                Intent = removeValidationMatch.Groups["business"].Success
                    ? IntentType.RemoveBusinessValidation
                    : IntentType.RemoveValidation,
                ClassName = removeValidationMatch.Groups["class"].Value.Trim(),
                PropertyName = removeValidationMatch.Groups["property"].Value.Trim(),
                RuleNumber = removeValidationMatch.Groups["number"].Success
                    && int.TryParse(removeValidationMatch.Groups["number"].Value, out var number)
                        ? number
                        : null,
                OriginalSentence = input ?? string.Empty,
                Confidence = 1.0
            };
        return null;
    }

    private static ParsedCommand? ParseAddBusinessValidation(string text, string? input, string workspace)
    {
        if (AddBusinessValidationRe.IsMatch(text))
        {
            var cmd = CommandEntityExtractor.Extract(text, IntentType.AddBusinessValidation, workspace);
            cmd.Confidence = 1.0;
            return cmd;
        }
        return null;
    }

    private static ParsedCommand? ParseShowBusinessValidation(string text, string? input, string workspace)
    {
        if (ShowBusinessValidationRe.IsMatch(text))
        {
            var cmd = CommandEntityExtractor.Extract(text, IntentType.ShowBusinessValidation, workspace);
            cmd.Confidence = 1.0;
            return cmd;
        }
        return null;
    }

    private static ParsedCommand? ParseAddValidation(string text, string? input, string workspace)
    {
        if (AddValidationRe.IsMatch(text))
        {
            var addValidationCmd = CommandEntityExtractor.Extract(text, IntentType.AddValidation, workspace);
            addValidationCmd.Confidence = 1.0;
            return addValidationCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseShowValidation(string text, string? input, string workspace)
    {
        if (ShowValidationRe.IsMatch(text))
        {
            var showValidationCmd = CommandEntityExtractor.Extract(text, IntentType.ShowValidation, workspace);
            showValidationCmd.Confidence = 1.0;
            return showValidationCmd;
        }
        return null;
    }

    private static ParsedCommand? ParseGenerateValidator(string text, string? input, string workspace)
    {
        if (Validator.IsMatch(text))
        {
            var validatorCmd = CommandEntityExtractor.Extract(text, IntentType.GenerateValidator, workspace);
            // The extractor's switch has no GenerateValidator case, so fill the
            // class name from the sentence here — exactly what HandleGenerateValidator
            // used to do with the raw input, now done in the bridge.
            CommandEntityExtractor.ExtractClassName(text, validatorCmd);
            validatorCmd.Confidence = 1.0;
            return validatorCmd;
        }
        return null;
    }
}
