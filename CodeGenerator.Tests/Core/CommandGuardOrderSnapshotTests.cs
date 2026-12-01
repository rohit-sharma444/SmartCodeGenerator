using System.Text;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerator.Tests.Helper;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Core;

/// <summary>
/// Pins what <see cref="CommandFront.Parse"/> makes of phrases that more than one recognition
/// source could take. The guards are tried in order and the first match wins, so moving them into
/// an ordered list must leave every line here the same. Each guard is hit at least once, together
/// with the literal table ahead of them and a few phrases that fall through to the mapper.
/// Some phrases also pin the extractor's verbatim set: a project name with a dot, a validation
/// regex, a quoted default and a generic type survive only when the sentence is not normalised.
/// </summary>
/// <remarks>Parse writes the static SessionContext.CurrentClass, so this class does not run in
/// parallel, and the session class is cleared before each phrase.</remarks>
[TestClass]
[DoNotParallelize]
public sealed class CommandGuardOrderSnapshotTests
{
    private static readonly string[] Phrases =
    [
        // Literal table, ahead of every guard.
        "help",
        "show validation",
        "add business validation",
        "validate project",
        // ClassesInProject, UseProjectRe.
        "list classes in Shop",
        "use project Shop",
        "open project Shop",
        // ClassInheritRe, ahead of create class.
        "Order inherits AuditableBase",
        "Order class inherits AuditableBase",
        "Order implements IAuditable, IComparable<Order> and IDisposable",
        "struct Point implements IShape",
        "create class A inherits Shape",
        // CreateProjectRe, ahead of create class ("class library" is a project).
        "create console project shop",
        "create class library Data.Core",
        "create static class library Data",
        "create static class Library",
        "create static class Library with properties Name string",
        "create abstract class Library inherits Base",
        "create worker service Jobs",
        // TypeKindRe, then CreateClassRe.
        "create abstract class Shape",
        "create record Point with properties X int and Y int",
        "create struct Point : IShape",
        "create static struct P",
        "create record struct P with properties X int and Y int",
        "create record class P",
        "create class Kart : Shape and add property Size int",
        "create class Sled and add method Slide",
        "create class employee",
        // CreateEnumRe, EnumValueRe.
        "create enum Status with values Draft, Sent and Paid",
        "create enum Status inherits Base",
        "add value Archived to Status",
        "remove value Draft from the Status enum",
        // AddConstructorRe.
        "add constructor with Name and Price to Product",
        "add default constructor to Product",
        // CreateInterfaceRe.
        "create interface shape",
        "create interface IShape and add method Area",
        // MemberListRe, ahead of ClassVerbRe.
        "list methods of Employee",
        "show properties for class customer",
        "show methods Customer",
        // ClassVerbRe, RenameClassRe.
        "show class customer",
        "analyse class Order",
        "delete class Order",
        "remove class Order",
        "recover class Order",
        "rename class Order to Purchase",
        "rename class Order as Purchase",
        // AddMethodRe.
        "add method Ship(string address) returns bool to Order",
        "add method Ship with parameters address string returns bool to Order",
        "add method save to Circle",
        "add static method Area(double radius) returns double to Shape",
        "add abstract static method Area to Shape",
        // Add property (AddPropertyRe, then the refusal), property versus field.
        "add property note string to Circle",
        "add field Count int to Circle",
        "add readonly property Total decimal to Order",
        "add property City string default \"New York\" to Customer",
        "add property Tags Dictionary<string, int> to Order",
        "add static property to Order",
        // RenamePropertyRe, DeleteMethodRe, DeletePropertyRe, RenameMethodRe, ChangePropertyTypeRe.
        "rename property Name to Title in Customer",
        "rename field Name to Title",
        "remove method Save from Order",
        "delete method Save",
        "remove property price from item",
        "delete the Price property from Order class",
        "rename method Save to Store in Order",
        "change the type of property Price to decimal? in Order",
        "retype field Tags to Dictionary<string, int> in Order",
        // RemoveValidationRe, ahead of the add/show validation guards.
        "remove validation 2 from Employee",
        "remove validation from Employee.Name",
        "remove business validation on Name in Employee",
        "remove validation from Employee",
        // Business validation guards, ahead of the plain validation guards.
        "add business validation Total must be positive in Order",
        "show business validation for Order",
        "add validation Email should match ^(a|b)?$ on Email in Customer",
        "show validation for Customer",
        "list validation Customer",
        // Validator.
        "generate validator for Customer",
        "create a validator for Customer class",
        // No guard: the mapper.
        "list classes",
        "list projects",
        "show deleted classes",
        "analyze project",
    ];

    [TestMethod]
    public void Ambiguous_phrases_parse_as_before()
    {
        var text = new StringBuilder($"# CommandFront.Parse: phrase, then the fields it fills ({Phrases.Length} phrases)\n");

        try
        {
            foreach (var phrase in Phrases)
            {
                SessionContext.CurrentClass = null;
                var cmd = CommandFront.Parse(phrase, string.Empty);
                text.Append(phrase).Append('\n');
                text.Append("    ").Append(Describe(cmd)).Append('\n');
            }
        }
        finally
        {
            SessionContext.CurrentClass = null;
        }

        SnapshotFile.AssertMatches("command-guard-order.txt", text.ToString());
    }

    // The fields a guard or the extractor fills; default values are left out to keep a line short.
    private static string Describe(ParsedCommand cmd)
    {
        var parts = new List<string> { $"Intent={cmd.Intent}" };

        void Add(string name, string? value, string? unset = "")
        {
            if (value is not null && value != unset)
                parts.Add($"{name}={value}");
        }

        Add("Project", cmd.ProjectName);
        Add("ProjectType", cmd.ProjectType?.ToString(), null);
        Add("Framework", cmd.Framework);
        Add("Class", cmd.ClassName);
        Add("ClassFromSession", cmd.ClassFromSession ? "true" : null, null);
        Add("NewClass", cmd.NewClassName);
        Add("Kind", cmd.Kind.ToString(), nameof(DeclaredKind.Class));
        Add("Modifier", cmd.Modifier.ToString(), nameof(TypeModifier.None));
        Add("Base", cmd.BaseClass, null);
        Add("Interfaces", cmd.Interfaces.Count == 0 ? null : string.Join(",", cmd.Interfaces), null);
        Add("Interface", cmd.InterfaceName, null);
        Add("EnumValues", cmd.EnumValues.Count == 0 ? null : string.Join(",", cmd.EnumValues), null);
        Add("Property", cmd.PropertyName);
        Add("PropertyType", cmd.PropertyType, "string");
        Add("PropertyModifiers", cmd.PropertyModifiers.ToString(), "None");
        Add("Default", cmd.PropertyDefault, null);
        Add("NewProperty", cmd.NewPropertyName);
        Add("Properties", cmd.Properties.Count == 0 ? null
            : string.Join(",", cmd.Properties.Select(p => $"{p.Name}:{p.Type}{(p.Initializer is null ? "" : "=" + p.Initializer)}")), null);
        Add("Method", cmd.MethodName);
        Add("NewMethod", cmd.NewMethodName);
        Add("Returns", cmd.ReturnType, "void");
        Add("Parameters", cmd.Parameters.Count == 0 ? null
            : string.Join(",", cmd.Parameters.Select(p => $"{p.Name}:{p.Type}")), null);
        Add("Methods", cmd.Methods.Count == 0 ? null
            : string.Join(",", cmd.Methods.Select(m => $"{m.Name}:{m.ReturnType}")), null);
        Add("Constructor", cmd.ConstructorProperties.Count == 0 ? null : string.Join(",", cmd.ConstructorProperties), null);
        Add("Parameterless", cmd.ConstructorParameterless ? "true" : null, null);
        Add("RuleNumber", cmd.RuleNumber?.ToString(), null);
        Add("ValidationText", cmd.ValidationText);
        Add("Confidence", cmd.Confidence == 1.0 ? null : "not 1", null);
        foreach (var pair in cmd.Metadata.OrderBy(p => p.Key, StringComparer.Ordinal))
            parts.Add($"{pair.Key}={pair.Value}");

        return string.Join(" | ", parts);
    }
}
