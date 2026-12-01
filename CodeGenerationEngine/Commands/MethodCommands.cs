using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>Method commands.</summary>
public static class MethodCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateMethod)
        {
            Preview = command => command.MethodName,
            VerbTargets = new(["add", "create", "generate"], ["method"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 370,
                    Category = "Methods",
                    Command = "add method <method name> to <class name>",
                    Description = "Adds a method to a class or an interface. Give a return type with "
                                + "'add method <name> returns <type> to <class name>'. Give parameters as "
                                + "'add method <name>(<type> <name>, ...) to <class name>' or "
                                + "'add method <name> with parameters <name> <type>, ... to <class name>'. "
                                + "On an interface it names the implementers that lack the method. "
                                + "Use 'add abstract method <name> to <class name>' to add a method with no body to an abstract class.",
                    Example = "add method ApplyDiscount(decimal percent) returns decimal to Order"
                },
            ],
        },
        new(IntentType.ListMethods)
        {
            VerbTargets = new(["list", "show"], ["methods"], Priority: 90),
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 390,
                    Category = "Methods",
                    Command = "show methods <class name>",
                    Description = "Lists all methods in a class.",
                    Example = "show methods of Employee"
                },
            ],
        },
        new(IntentType.DeleteMethod)
        {
            Preview = command => command.MethodName,
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 400,
                    Category = "Methods",
                    Command = "remove method <method name> from <class name>",
                    Description = "Removes a method from a class or an interface. When the name is overloaded it lists "
                                + "them and removes none.",
                    Example = "remove method Save from Employee"
                },
            ],
        },
        new(IntentType.RenameMethod)
        {
            RecognisedByGuard = true,
            TargetsClass = true,
            Help =
            [
                new()
                {
                    HelpOrder = 410,
                    Category = "Methods",
                    Command = "rename method <old> to <new> in <class name>",
                    Description = "Renames a method on a class or an interface, every overload of it. References "
                                + "elsewhere are not updated; the command names the code that still uses the old name.",
                    Example = "rename method Save to Store in Employee"
                },
            ],
        },
    ];
}
