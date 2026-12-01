using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>
/// The <see cref="CommandDefinition.Preview"/> texts that more than one command shares. The batch
/// review list shows the text after the intent's name.
/// </summary>
public static class CommandPreviews
{
    public static string Project(ParsedCommand command) => command.ProjectName;

    public static string Class(ParsedCommand command) => command.ClassName;

    // The class too: "Email : string" did not say where it would go.
    public static string Property(ParsedCommand command) => string.IsNullOrWhiteSpace(command.ClassName)
        ? $"{command.PropertyName} : {command.PropertyType}"
        : $"{command.ClassName}.{command.PropertyName} : {command.PropertyType}";

    // A bare "AddValidation" said nothing about what would be added, or to what.
    public static string Validation(ParsedCommand command) => string.IsNullOrWhiteSpace(command.ClassName)
        ? command.ValidationText ?? string.Empty
        : $"{command.ClassName}: {command.ValidationText}";

    public static string EnumValues(ParsedCommand command) =>
        $"{command.ClassName}.{string.Join(", ", command.EnumValues)}";
}
