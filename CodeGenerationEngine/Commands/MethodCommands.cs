using CodeGenerationEngine.Core;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Factory;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;
using CodeGenerationEngine.Service;
using static CodeGenerationEngine.Commands.HandlerHelpers;

namespace CodeGenerationEngine.Commands;

/// <summary>Method commands.</summary>
public static class MethodCommands
{
    public static IReadOnlyList<CommandDefinition> All { get; } =
    [
        new(IntentType.CreateMethod)
        {
            Run = CommandDefinition.FromBool(HandleCreateMethod),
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
            Run = CommandDefinition.FromBool(HandleListMethods),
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
            Run = CommandDefinition.FromBool(HandleDeleteMethod),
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
            Run = CommandDefinition.FromBool(HandleRenameMethod),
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

    // ----- Handlers -------------------------------------------------------

    private static bool HandleCreateMethod(CommandExecutionContext ctx)
    {
        if (ctx.Command.Metadata.TryGetValue(ParsedCommand.ParameterErrorKey, out var parameterError))
        {
            Output.Error($"Method '{ctx.Command.MethodName}' was not added: {parameterError}");
            return false;
        }

        UseDeclaredNames(ctx, member: null);
        var ok = ClassMethodService.AddMethod(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.MethodName, ctx.Command.ReturnType, ctx.Command.Parameters,
            ctx.Command.Modifier == TypeModifier.Abstract, out var message);
        Output.Result(ok, message);
        if (ok)
            WarnOfImplementersLacking(ctx, ctx.Command.MethodName);
        return ok;
    }

    private static bool HandleListMethods(CommandExecutionContext ctx)
    {
        return ctx.Report(ClassMethodLister.ListMethods(ctx.WorkspaceRoot, ctx.Command.ClassName));
    }

    private static bool HandleDeleteMethod(CommandExecutionContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Line("No class specified for the method delete.");
            return false;
        }

        UseDeclaredNames(ctx, member: "Method");

        var ok = ClassMethodEditService.DeleteMethod(
            ctx.WorkspaceRoot, ctx.Command.ClassName, ctx.Command.MethodName, out var message);
        Output.Line(message);
        if (ok)
        {
            WarnOfUsers(ctx, ctx.Command.MethodName, "Method", "removed");
            WarnOfImplementers(ctx, $"any {ctx.Command.MethodName} declared there stays, no longer part of the interface.");
        }
        return ok;
    }

    private static bool HandleRenameMethod(CommandExecutionContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Command.ClassName))
        {
            Output.Line("No class specified for the method rename.");
            return false;
        }

        UseDeclaredNames(ctx, member: "Method");

        var ok = ClassMethodEditService.RenameMethod(
            ctx.WorkspaceRoot, ctx.Command.ClassName,
            ctx.Command.MethodName, ctx.Command.NewMethodName, out var message);
        Output.Line(message);
        if (ok)
        {
            WarnOfUsers(ctx, ctx.Command.MethodName, "Method", "renamed");
            WarnOfImplementers(ctx, $"rename {ctx.Command.MethodName} to {ctx.Command.NewMethodName} there as well, or that code will not compile.");
        }
        return ok;
    }
}
