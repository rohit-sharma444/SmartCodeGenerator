using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using CodeGenerationEngine.Helper;
using CodeGenerationEngine.Results;

namespace CodeGenerationEngine.Service;

/// <summary>
/// Runs a parsed command: makes its <see cref="CommandExecutionContext"/>, dispatches it to the
/// handler its command definition gives (<see cref="CommandDefinition.Run"/>, in the Commands group
/// files), and maps the outcome. Dispatch only; the handlers do the work.
/// </summary>
public static class CommandHandlingService
{
    /// <summary>
    /// Executes an already-parsed command and says whether it did not fail - nothing found counts
    /// as not failing (<see cref="CommandResult.Ok"/>). See <see cref="Run"/>.
    /// </summary>
    public static bool Execute(
        ParsedCommand command,
        ref ProjectMetaData? currentProject,
        List<PropertyRule> configuredRules,
        string workspaceRoot,
        Action<ProjectMetaData?> setLastCreatedProject)
        => Run(command, ref currentProject, configuredRules, workspaceRoot, setLastCreatedProject).Ok;

    /// <summary>
    /// Executes an already-parsed command. This is the seam: the bridge is the
    /// producer of <see cref="ParsedCommand"/>; CodeGenerationEngine only executes.
    /// </summary>
    /// <remarks>
    /// The output still goes to the console as it is written; the result's blocks are empty until
    /// the hosts render from them.
    /// </remarks>
    public static CommandResult Run(
        ParsedCommand command,
        ref ProjectMetaData? currentProject,
        List<PropertyRule> configuredRules,
        string workspaceRoot,
        Action<ProjectMetaData?> setLastCreatedProject)
    {
        var context = new CommandExecutionContext
        {
            RawInput = command.OriginalSentence,
            Command = command,
            WorkspaceRoot = workspaceRoot,
            ConfiguredRules = configuredRules,
            CurrentProject = currentProject,
            SetLastCreatedProject = setLastCreatedProject
        };

        // The line did not name the class; say which one the command acts on, before any
        // "not found" that would otherwise name a class the user never typed on this line.
        if (command.ClassFromSession && !string.IsNullOrWhiteSpace(command.ClassName)
            && ClassTargetIntents.Contains(command.Intent))
            Output.Detail($"Using the current class '{command.ClassName}'.");

        var outcome = Dispatch(context).Outcome;

        // Feed the outcome back to the learning layer.
        LearningCoordinator.RecordOutcome(command.OriginalSentence, command.Intent, outcome, command);

        // Propagate any project change made by a handler back to the caller.
        currentProject = context.CurrentProject;
        return new CommandResult(outcome, []);
    }

    /// <summary>
    /// The intents that act on one class. The parser fills the session's class into every command
    /// that names none, create project included, so the note is kept to these.
    /// </summary>
    private static readonly IReadOnlySet<IntentType> ClassTargetIntents = CommandRegistry.ClassTargetIntents;

    /// <summary>
    /// Maps each intent to its handler: the <see cref="CommandDefinition.Run"/> of every command
    /// definition (the handlers live beside their definitions in the Commands group files), and
    /// the one fallback below.
    /// </summary>
    private static readonly IReadOnlyDictionary<IntentType, Func<CommandExecutionContext, CommandResult>> Handlers =
        BuildHandlers();

    private static Dictionary<IntentType, Func<CommandExecutionContext, CommandResult>> BuildHandlers()
    {
        var handlers = CommandRegistry.All
            .Where(definition => definition.Run is not null)
            .ToDictionary(definition => definition.Intent, definition => definition.Run!);

        // The fallback: Unknown is not a command, so it has no definition (CommandRegistry.Validate
        // refuses one), but it has always had a handler - the batch command and the corpus read
        // IsSupported(Unknown) as true.
        handlers[IntentType.Unknown] = CommandDefinition.FromBool(HandleUnknown);
        return handlers;
    }

    /// <summary>
    /// Whether <paramref name="intent"/> has a handler and can therefore actually
    /// run. Callers that preview commands before executing them — the batch
    /// command — use this to avoid offering an intent that would only print
    /// "not supported yet".
    /// </summary>
    public static bool IsSupported(IntentType intent) => Handlers.ContainsKey(intent);

    private static CommandResult Dispatch(CommandExecutionContext context)
    {
        if (Handlers.TryGetValue(context.Command.Intent, out var handler))
            return handler(context);

        Output.Line($"Intent '{context.Command.Intent}' is not supported yet.");

        // Nothing ran, so this is a failure. Reporting success here would let the
        // batch command count an unexecuted action as applied and skip its rollback.
        return new CommandResult(CommandOutcome.Failed, []);
    }

    private static bool HandleUnknown(CommandExecutionContext ctx)
    {
        // Report failure but stay silent: the CLI front-end owns the single
        // user-facing "Command not recognized / did you mean" message for
        // unrecognized input, keyed on PipelineOutcome.Recognized. Printing here
        // too produced two messages for the same unknown command.
        return false;
    }

    public static (string code, ParsedCommand parsed) BuildDemo()
    {
        var customer = new ClassDefinition
        {
            Name = "Customer",
            Properties =
            [
                new PropertyDefinition { Name = "Id", Type = "int" },
                new PropertyDefinition { Name = "Name", Type = "string" },
                new PropertyDefinition { Name = "Email", Type = "string" }
            ],
            Methods =
            [
                new MethodDefinition { Name = "Save", ReturnType = "void" },
                new MethodDefinition { Name = "Validate", ReturnType = "bool" }
            ]
        };

        var code = RoslynClassGenerator.Generate(customer);
        var parsed = new ParsedCommand
        {
            Intent = IntentType.CreateClass,
            ClassName = customer.Name,
            Properties = customer.Properties,
            Methods = customer.Methods
        };

        return (code, parsed);
    }
}
