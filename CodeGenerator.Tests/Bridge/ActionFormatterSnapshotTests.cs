using System.Text;
using CodeGenerationEngine.Models;
using CodeGenerator.Tests.Helper;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Bridge;

/// <summary>
/// Pins ActionFormatter's line for every IntentType, so moving each intent's preview into its
/// command definition (docs/superpowers/specs/2026-12-01-command-registry-design.md) changes no
/// byte. Each intent is rendered with three commands: every field filled, every field filled but
/// no class, and an empty command. Regenerate on purpose only:
/// <code>UPDATE_COMMAND_SNAPSHOTS=1 dotnet test CodeGenerator.Tests --filter "FullyQualifiedName~Snapshot"</code>
/// </summary>
[TestClass]
public sealed class ActionFormatterSnapshotTests
{
    [TestMethod]
    public void ActionFormatter_previews_are_unchanged()
    {
        var text = new StringBuilder("# ActionFormatter.Format per IntentType: full | no class | empty\n");
        foreach (var intent in Enum.GetValues<IntentType>().Where(i => i != IntentType.Unknown))
        {
            text.Append($"{intent}\n");
            text.Append($"  full:     [{Format(intent, Full())}]\n");
            var noClass = Full();
            noClass.ClassName = string.Empty;
            text.Append($"  no class: [{Format(intent, noClass)}]\n");
            text.Append($"  empty:    [{Format(intent, new ParsedCommand())}]\n");
        }

        text.Append($"unactionable: [{ActionFormatter.Format(new DetectedAction("the big red car", IntentType.Unknown, 0, null, "not understood"))}]\n");

        SnapshotFile.AssertMatches("action-formatter.txt", text.ToString());
    }

    private static string Format(IntentType intent, ParsedCommand command) =>
        ActionFormatter.Format(new DetectedAction("some sentence", intent, 0.9, command, null));

    private static ParsedCommand Full() => new()
    {
        ProjectName = "Shop",
        ClassName = "Customer",
        NewClassName = "Client",
        MethodName = "Save",
        NewMethodName = "Store",
        PropertyName = "Email",
        PropertyType = "string",
        NewPropertyName = "Mail",
        ValidationText = "Name is required",
        EnumValues = ["Red", "Green"],
        InterfaceName = "ICustomer",
        ServiceName = "PaymentService",
        RepositoryName = "OrderRepository",
        ControllerName = "HomeController",
        ApiName = "BillingApi",
        BaseClass = "Person",
    };
}
