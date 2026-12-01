using CodeGenerationEngine.Models;
using System.Text.RegularExpressions;
using CodeGenerationEngine.Helper;

namespace CodeGenerationEngine.Core;

/// <summary>
/// Provides functionality to validate class definitions
/// </summary>
public static class ClassValidator
{
    /// <param name="classDef">The class to check.</param>
    /// <param name="projectTyped">Properties whose type the project declares (checked by the
    /// caller): their type is not one <see cref="TypeValidator"/> knows, and is not refused for it.</param>
    public static List<string> Validate(ClassDefinition classDef, IReadOnlySet<PropertyDefinition>? projectTyped = null)
    {
        var errors = new List<string>();

        var classResult = ClassNameValidator.Validate(classDef.Name);

        if (!classResult.IsValid)
            errors.Add(classResult.Message);

        foreach (var property in classDef.Properties)
        {
            var result = PropertyValidator.Validate(property);

            if (!result.IsValid)
                errors.Add(result.Message);

            if (projectTyped?.Contains(property) == true)
                continue;

            result = TypeValidator.Validate(property.Type);

            if (!result.IsValid)
                errors.Add(result.Message);
        }

        var duplicateResult = DuplicatePropertyValidator.Validate(classDef.Properties);

        if (!duplicateResult.IsValid)
            errors.Add(duplicateResult.Message);

        foreach (var method in classDef.Methods)
        {
            var result = MethodValidator.Validate(method);

            if (!result.IsValid)
                errors.Add(result.Message);
        }

        return errors;
    }

    /// <summary>What <see cref="ShowClass"/> returns when it printed the class.</summary>
    public const string ClassShown = "Class details displayed.";

    public static string ShowClass(string workspaceRoot, string className)
    {
        // Found the way the edit commands find it: the selected project's class (this searched the
        // folder above it, and so saw every sibling project), and a name two files share refused.
        if (!ClassFiles.TryFindToRead(workspaceRoot, className, out var classFile, out var ambiguous))
        {
            Output.Error(ambiguous);
            return "Class name is ambiguous.";
        }

        if (classFile == null)
        {
            Output.Warning($"Class '{className}' not found.");
            return "Class not found.";
        }

        Console.WriteLine();
        Console.WriteLine($"----- {className} -----");
        Console.WriteLine();
        Console.WriteLine(File.ReadAllText(classFile));
        Console.WriteLine();
        return ClassShown;
    }

    public static bool IsValidClassName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        name = name.Trim();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "class", "classs", "classes", "with", "properties", "property", "create", "generate", "new", "project", "is", "are"
        };

        if (reserved.Contains(name))
            return false;
        if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$"))
            return false;
        if (name.Length == 1 && char.IsLower(name[0]))
            return false;

        return true;
    }

}