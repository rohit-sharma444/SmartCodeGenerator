using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Service;
using CodeGenerationEngine.Results;

namespace CodeGenerationEngine.Commands;

/// <summary>
/// The helpers handlers in more than one group file share: the create commands' checks and
/// notes, the member edits' declared names and warnings, and a report's printing. Moved here
/// unchanged from CommandHandlingService.
/// </summary>
internal static partial class HandlerHelpers
{
    /// <summary>
    /// The outcome of a handler step that says only whether it worked: true is
    /// <see cref="CommandOutcome.Succeeded"/>, false is <see cref="CommandOutcome.Failed"/>.
    /// </summary>
    internal static CommandOutcome OutcomeOf(bool ok) => ok ? CommandOutcome.Succeeded : CommandOutcome.Failed;

    // A failure is a failure to the caller too: a batch rolls back on it and learning does not
    // reinforce the reading that produced it.
    internal static CommandOutcome Print(CommandReport report)
    {
        if (report.Ok)
            Output.Line(report.Text);
        else
            Output.Warning(report.Text);
        return report.Outcome;
    }

    /// <summary>
    /// Why a property in a create class or create interface list cannot be written because of its
    /// type, or null. A type <see cref="TypeValidator"/> does not know is parsed and bound in the
    /// target project as add property binds it (<see cref="TypeResolution.Resolves(string, string, Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax, Microsoft.CodeAnalysis.CSharp.Syntax.TypeSyntax, out string, out Microsoft.CodeAnalysis.ITypeSymbol?)"/>):
    /// a class or enum of the project in any of its folders, a .NET type such as DateTimeOffset or
    /// <c>Dictionary&lt;string, int&gt;</c>, with any <c>?</c>, <c>[]</c> or <c>List&lt;&gt;</c>.
    /// </summary>
    /// <param name="ctx">The command and where it runs.</param>
    /// <param name="projectTyped">The properties whose type was bound so.</param>
    /// <param name="initials">The initial value add property gives each of them in a project with
    /// nullable annotations on (<see cref="PropertyInitializers.SafeFor"/> of the bound type).</param>
    internal static string? ProjectTypeRefusal(CommandExecutionContext ctx,
        out HashSet<PropertyDefinition> projectTyped, out List<(PropertyDefinition Property, string Initial)> initials)
    {
        projectTyped = [];
        initials = [];

        // A missing type is inferred from the name, and a built-in one is checked as before. Each
        // other type is parsed as add property parses it; null when it is not a C# type at all.
        var checkedTypes = ctx.Command.Properties
            .Where(p => !string.IsNullOrWhiteSpace(p.Type) && !TypeValidator.Validate(p.Type).IsValid)
            .Select(p =>
            {
                var written = p.Type.Trim();
                var type = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseTypeName(written);
                return (Property: p, Type: !type.ContainsDiagnostics && type.ToString() == written ? type : null);
            })
            .ToList();

        if (checkedTypes.Count == 0)
            return null;

        // ProjectLocator.Resolve makes <workspace>\Generated when there is no project; a refused
        // command should not leave it behind.
        var generated = Path.Combine(ctx.WorkspaceRoot, "Generated");
        var generatedExisted = Directory.Exists(generated);

        // Bound where the new type will be written, in the namespace it will declare, all in one
        // compilation of the project.
        var parsed = checkedTypes.Where(c => c.Type is not null).Select(c => c.Type!).ToList();
        IReadOnlyList<TypeResolution.Resolution> resolutions = [];
        var nullableOn = false;
        if (parsed.Count > 0)
        {
            var target = ProjectLocator.Resolve(ctx.Command, ctx.CurrentProject, ctx.WorkspaceRoot);
            // The stub is the new type itself, with its own name and kind, so a property of the type
            // being created (Manager Employee, Children List<Category>, Next INode) binds to it.
            var name = ctx.Command.Intent == IntentType.CreateInterface && !string.IsNullOrWhiteSpace(ctx.Command.InterfaceName)
                ? ctx.Command.InterfaceName
                : ctx.Command.ClassName;
            if (string.IsNullOrWhiteSpace(name) || !Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name))
                name = "__NewTypeProbe";
            var kind = ctx.Command.Intent == IntentType.CreateInterface
                ? "interface"
                : ctx.Command.Kind.Keyword();
            var probeFile = Path.Combine(target.Directory, name + ".cs");
            var stub = CodeFormatter.Format($"public {kind} {name} {{ }}", ProjectNamespace.For(target.ProjectFile));
            var probeNode = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(stub, path: probeFile).GetRoot()
                .DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>().First();
            nullableOn = PropertyInitializers.ProjectNullable(ctx.WorkspaceRoot, probeFile)
                is Microsoft.CodeAnalysis.NullableContextOptions.Enable or Microsoft.CodeAnalysis.NullableContextOptions.Annotations;
            resolutions = TypeResolution.ResolveAll(ctx.WorkspaceRoot, probeFile, probeNode, parsed);
        }

        var next = 0;
        foreach (var (property, type) in checkedTypes)
        {
            var reason = string.Empty;
            if (type is not null)
            {
                var resolution = resolutions[next++];
                if (resolution.Resolves)
                {
                    projectTyped.Add(property);
                    if (nullableOn && PropertyInitializers.SafeFor(type, resolution.Bound) is { } initial)
                        initials.Add((property, initial));
                    continue;
                }

                reason = resolution.Reason;
            }

            if (!generatedExisted && Directory.Exists(generated) && !Directory.EnumerateFileSystemEntries(generated).Any())
                Directory.Delete(generated);

            // "required Name": the name was left out, so the modifier was read as the name.
            var hint = ModifierWords.Contains(property.Name)
                ? " Did you leave out the type?"
                : reason.IndexOf("Did you mean", StringComparison.Ordinal) is var at and >= 0
                    ? " " + reason[at..]
                    : string.Empty;
            return $"Type '{property.Type}' of '{property.Name}' is not a built-in type and the project does not declare it.{hint}";
        }

        return null;
    }

    /// <summary>The words a property list gives before or after a property, never as its name.</summary>
    internal static readonly HashSet<string> ModifierWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "readonly", "private", "static", "required", "unique",
    };

    /// <summary>The words a validation rule is given in (<c>min length 3</c>, <c>unique</c>).</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(?:min|max|minimum|maximum|minlength|maxlength|length|greater|less|between|range|allowed|unique|email|pattern|regex|custom|positive|negative|nonempty|not\s+empty|not\s+blank)\b|[<>@]", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    internal static partial System.Text.RegularExpressions.Regex ValidationWords { get; }

    /// <summary>"Name string": a property as the list typed it.</summary>
    internal static string TypedProperty(ParsedCommand command, string property) =>
        command.Properties.FirstOrDefault(p => p.Name == property) is { } found
            ? $"{property} {found.Type}"
            : property;

    /// <summary>
    /// Says which words after a property's type nothing read: they were dropped with no word
    /// before. A validation rule has its own command, which the note gives - but not on an
    /// interface, which takes no validation.
    /// </summary>
    internal static void ReportIgnoredWords(ParsedCommand command, bool isInterface = false)
    {
        foreach (var (property, words) in command.IgnoredWordsBefore)
        {
            Output.Warning($"Ignored '{words}' before {TypedProperty(command, property)}"
                + (isInterface
                    ? ": an interface property is written as its name and type only."
                    : ": only readonly, private, static or required are read before a property's name."));
        }

        foreach (var (property, words) in command.IgnoredWords)
        {
            Output.Warning($"Ignored '{words}' after {TypedProperty(command, property)}"
                + (isInterface
                    ? ": an interface property is written as its name and type only."
                    : ValidationWords.IsMatch(words)
                        ? $": use add validation ... on {property} in {command.ClassName}"
                        : ": only a default value (default <value> or = <value>) and readonly, private, static or required are read after the type."));
        }
    }

    /// <summary>
    /// Says which entries in a property list went nowhere: an entry that is not a name and a type.
    /// </summary>
    /// <remarks>
    /// The list is carried on the command rather than re-derived here: it is found in
    /// <c>CommandEntityExtractor</c>, which is in an assembly that references this one and not the
    /// other way round, so the data has to travel and the handler has to be the one that speaks.
    /// A warning rather than an error - nothing failed, the class was written, and part of what
    /// was asked for was not.
    /// </remarks>
    internal static void ReportIgnoredProperties(ParsedCommand command)
    {
        foreach (var ignored in command.IgnoredProperties)
        {
            // "2x int" was told it had a type that is not primitive, when the name was the fault.
            var name = ignored.Split(' ', 2)[0];
            if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name))
            {
                Output.Warning($"Ignored '{ignored}': '{name}' is not a valid property name.");
                continue;
            }

            // A name and a type is read as a property (a type of the project included), so what is
            // left is a name with no type ("Email" beside "Name string") or words that are neither.
            Output.Warning(name == ignored
                ? $"Ignored '{ignored}': it has no type; give one after the name, as in {ignored} string."
                : $"Ignored '{ignored}': it is not a property name followed by its type, as in Name string.");
        }

        // A method whose parameter list could not be read was left out, not written half-done.
        foreach (var (entry, error) in command.IgnoredMethods)
            Output.Warning($"Ignored method '{entry}': {error}");
    }

    // The class, and the member the command edits, as declared: the warnings after an edit repeated
    // what was typed - "rules still name name", "rename area to Size there as well" for Area. The
    // services already find a name in another case; this makes the handlers' own messages agree.
    // A member that cannot be told (none, or two differing only in case) is left as typed, and the
    // service then says why.
    internal static void UseDeclaredNames(CommandExecutionContext ctx, string? member)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName)
            || !ClassMethodEditService.TryLoadParts(ctx.WorkspaceRoot, ctx.Command.ClassName, out var parts, out _))
            return;

        ctx.Command.ClassName = parts[0].Node.Identifier.Text;

        if (member == "Property" && !string.IsNullOrWhiteSpace(ctx.Command.PropertyName)
            && ClassMethodEditService.PropertyNamed(parts, ctx.Command.PropertyName) is { } property)
            ctx.Command.PropertyName = property.Property.Identifier.Text;

        if (member == "Method" && !string.IsNullOrWhiteSpace(ctx.Command.MethodName)
            && ClassMethodEditService.MethodNamed(parts, ctx.Command.MethodName) is { } method)
            ctx.Command.MethodName = method;
    }

    // After a member is added to an interface: the classes implementing it that do not have it yet;
    // after an abstract method is added to an abstract class: the classes that do not override it.
    // They are named, not edited - what their member should do is theirs to say.
    internal static void WarnOfImplementersLacking(CommandExecutionContext ctx, string member)
    {
        if (InterfaceImplementers.AddedWarning(ctx.WorkspaceRoot, ctx.Command.ClassName, member) is { } warning)
            Output.Warning(warning);
    }

    // After a member of an interface is removed, renamed or retyped: the classes implementing it,
    // which the edit left as they were.
    internal static void WarnOfImplementers(CommandExecutionContext ctx, string consequence)
    {
        if (InterfaceImplementers.ChangedWarning(ctx.WorkspaceRoot, ctx.Command.ClassName, consequence) is { } warning)
            Output.Warning(warning);
    }

    // After a member is removed or renamed: name the code that still uses its old name, which
    // the edit left alone and which no longer compiles.
    internal static void WarnOfUsers(
        CommandExecutionContext ctx, string oldName, string what, string done, IReadOnlyCollection<string>? skipFiles = null)
    {
        if (MemberReferences.Warning(ctx.WorkspaceRoot, ctx.Command.ClassName, oldName, what, done, skipFiles) is { } warning)
            Output.Warning(warning);
    }

    // After a member is removed: the base class or interface that still asks for it.
    internal static void WarnOfStillRequired(CommandExecutionContext ctx, string member)
    {
        if (MemberReferences.StillRequiredWarning(ctx.WorkspaceRoot, ctx.Command.ClassName, member) is { } warning)
            Output.Warning(warning);
    }

    /// <summary>
    /// The file already holding the type <c>create class</c> or <c>create interface</c> would write
    /// (both save to <c>&lt;ClassName&gt;.cs</c>), or null. Looked for where the type would be saved —
    /// the file itself, matched without case because writing <c>employee.cs</c> on Windows replaces
    /// <c>Employee.cs</c>, and anywhere else in that folder (a built app keeps its classes in
    /// <c>Models</c>), skipping build output and DeletedClasses.
    /// </summary>
    internal static string? ExistingTypeFile(CommandExecutionContext ctx)
    {
        var className = ctx.Command.ClassName;
        if (string.IsNullOrWhiteSpace(className))
            return null;

        var directory = ProjectLocator.Resolve(ctx.Command, ctx.CurrentProject, ctx.WorkspaceRoot).Directory;

        var sameFolder = Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f)
                .Equals(className, StringComparison.OrdinalIgnoreCase));

        // Or a type of that name declared in another file: a record OrderLine in Order.cs.
        return sameFolder ?? ClassFiles.FileOf(directory, className) ?? ClassFiles.DeclaringFile(directory, className);
    }

    /// <summary>
    /// Generates the type for the current command, completes and checks it beside the rest of its
    /// project, and saves it. Shared by CreateClass, CreateEnum and CreateInterface, its only callers.
    /// </summary>
    internal static bool GenerateAndSave(CommandExecutionContext ctx)
    {
        var code = Core.CodeGenerationEngine.Generate(ctx.Command);
        if (string.IsNullOrWhiteSpace(code))
            return false;

        // Checked beside the rest of its project, which also fills in the members of the
        // interfaces it implements: compiled alone, a project interface was "CS0246 not found".
        var target = ProjectLocator.Resolve(ctx.Command, ctx.CurrentProject, ctx.WorkspaceRoot);
        var completed = NewClassCompletion.Complete(code, target);

        // Checked with its project's files, an error is the class's own: saved, it made the
        // project fail dotnet build while create class reported success.
        if (completed.Errors.Count > 0 && !string.IsNullOrWhiteSpace(target.ProjectFile))
        {
            NewClassCompletion.ReportRefused(completed);
            return false;
        }

        NewClassCompletion.Report(completed);
        GeneratedCodeService.Save(ctx.Command, completed.Code, ctx.CurrentProject, ctx.WorkspaceRoot);
        return true;
    }
}
