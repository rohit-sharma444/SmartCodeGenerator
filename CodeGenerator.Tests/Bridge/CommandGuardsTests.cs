using CodeGenerationEngine.Commands;
using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Bridge;

/// <summary>
/// The ordered guard list of <see cref="CommandFront.Parse"/> (<see cref="CommandFront.Guards"/>):
/// each guard is well formed and declared in the registry, and for a phrase that more than one guard
/// reads, the guard that comes first wins. A row names every guard that reads its phrase, so a
/// guard that starts or stops reading it fails here too, not only a change of order.
/// </summary>
/// <remarks>A guard and Parse write the static SessionContext.CurrentClass, so this class does
/// not run in parallel, and the session class is cleared around each parse.</remarks>
[TestClass]
[DoNotParallelize]
public sealed class CommandGuardsTests
{
    [TestMethod]
    public void Every_guard_has_a_name_and_produces_an_intent()
    {
        foreach (var guard in CommandFront.Guards)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(guard.Name), "A guard has no name.");
            Assert.IsNotEmpty(guard.Produces, $"Guard {guard.Name} produces no intent.");
            Assert.DoesNotContain(IntentType.Unknown, guard.Produces.ToList(), $"Guard {guard.Name} produces Unknown.");
            Assert.HasCount(guard.Produces.Count, guard.Produces.Distinct().ToList(),
                $"Guard {guard.Name} names an intent twice.");
        }
    }

    [TestMethod]
    public void Guard_names_are_unique()
    {
        var duplicates = CommandFront.Guards
            .GroupBy(g => g.Name, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        Assert.IsEmpty(duplicates, "Guard named twice: " + string.Join(", ", duplicates));
    }

    [TestMethod]
    public void Every_produced_intent_is_registered_as_recognised_by_a_guard()
    {
        var flagged = CommandRegistry.All.Where(d => d.RecognisedByGuard).Select(d => d.Intent).ToHashSet();
        var defined = CommandRegistry.All.Select(d => d.Intent).ToHashSet();

        var problems = CommandFront.Guards
            .SelectMany(g => g.Produces.Select(intent => (g.Name, intent)))
            .Where(p => !flagged.Contains(p.intent))
            .Select(p => defined.Contains(p.intent)
                ? $"{p.Name} -> {p.intent} (RecognisedByGuard not set)"
                : $"{p.Name} -> {p.intent} (no definition)")
            .ToList();

        Assert.IsEmpty(problems, string.Join("; ", problems));
    }

    [TestMethod]
    public void GuardedIntents_is_the_union_of_the_guards_in_order()
    {
        var expected = CommandFront.Guards.SelectMany(g => g.Produces).Distinct().ToList();

        CollectionAssert.AreEqual(expected, CommandFront.GuardedIntents.ToList());
    }

    // Phrase | the guard that wins (null: no guard, the mapper) | the intent Parse returns |
    // every guard that reads the phrase, in list order.
    [TestMethod]
    // A type created or changed versus the bare `validator` substring, which is the last guard.
    [DataRow("create class Validator", "CreateClass", IntentType.CreateClass, "CreateClass,GenerateValidator")]
    [DataRow("create enum Validator", "CreateEnum", IntentType.CreateEnum, "CreateEnum,GenerateValidator")]
    [DataRow("create interface validator", "CreateInterface", IntentType.CreateInterface, "CreateInterface,GenerateValidator")]
    [DataRow("Order implements validator", "ClassInherit", IntentType.ClassInherit, "ClassInherit,GenerateValidator")]
    [DataRow("use project validator", "UseProject", IntentType.UseProject, "UseProject,GenerateValidator")]
    // Member list versus class verb versus validator.
    [DataRow("list methods validator", "MemberList", IntentType.ListMethods, "MemberList,GenerateValidator")]
    [DataRow("show methods for the class Order", "MemberList", IntentType.ListMethods, "MemberList")]
    [DataRow("view properties on Order", "MemberList", IntentType.ListProperties, "MemberList")]
    [DataRow("show class validator", "ClassVerb", IntentType.ShowClass, "ClassVerb,GenerateValidator")]
    // Rename class versus rename property versus rename method.
    [DataRow("rename class Validator to Checker", "RenameClass", IntentType.RenameClass, "RenameClass,GenerateValidator")]
    [DataRow("rename property Validator to Checker", "RenameProperty", IntentType.RenameProperty, "RenameProperty,GenerateValidator")]
    [DataRow("rename field Total to Sum in Order", "RenameProperty", IntentType.RenameProperty, "RenameProperty")]
    [DataRow("rename method Save to Store", "RenameMethod", IntentType.RenameMethod, "RenameMethod")]
    // Add method, property, field and constructor.
    [DataRow("add method Validator to Order", "AddMethod", IntentType.CreateMethod, "AddMethod,GenerateValidator")]
    [DataRow("add property validator string to Order", "AddProperty", IntentType.CreateProperty, "AddProperty,GenerateValidator")]
    [DataRow("add static property Count int to Order", "AddProperty", IntentType.CreateProperty, "AddProperty,AddPropertyUnread")]
    [DataRow("add required field Name string to Customer", "AddProperty", IntentType.CreateProperty, "AddProperty,AddPropertyUnread")]
    [DataRow("add property Total = 5 to Order", "AddProperty", IntentType.CreateProperty, "AddProperty,AddPropertyUnread")]
    [DataRow("add field private Count int to Order", "AddPropertyUnread", IntentType.CreateProperty, "AddPropertyUnread")]
    [DataRow("add property constructor to Customer", "AddProperty", IntentType.CreateProperty, "AddProperty")]
    [DataRow("add constructor with Validator to Order", "AddConstructor", IntentType.AddConstructor, "AddConstructor,GenerateValidator")]
    [DataRow("create a constructor for Product with Name", "AddConstructor", IntentType.AddConstructor, "AddConstructor")]
    // Create class with members, kinds and bases, versus inherit on an existing class.
    [DataRow("create class Order and add property Total decimal", "CreateClass", IntentType.CreateClass, "CreateClass")]
    [DataRow("create class Order inherits Base", "CreateClass", IntentType.CreateClass, "CreateClass")]
    [DataRow("create abstract class Shape", "TypeKind", IntentType.CreateClass, "TypeKind")]
    [DataRow("create struct Point implements IShape", "TypeKind", IntentType.CreateClass, "TypeKind")]
    [DataRow("class Order inherits Base", "ClassInherit", IntentType.ClassInherit, "ClassInherit")]
    [DataRow("interface IA extends IB", "ClassInherit", IntentType.ClassInherit, "ClassInherit")]
    [DataRow("create class library Data", "CreateProject", IntentType.CreateProject, "CreateProject")]
    // ClassInherit declines a list it cannot read, so the line goes on to the mapper.
    [DataRow("Order implements IA and add method X", null, IntentType.CreateMethod, "")]
    // Enum values versus remove property; remove method versus remove property.
    [DataRow("remove value property from Status", "EnumValue", IntentType.RemoveEnumValue, "EnumValue,DeleteProperty")]
    [DataRow("add value property to Status", "EnumValue", IntentType.AddEnumValue, "EnumValue")]
    [DataRow("delete the value Draft from enum Status", "EnumValue", IntentType.RemoveEnumValue, "EnumValue")]
    [DataRow("remove method property from Order", "DeleteMethod", IntentType.DeleteMethod, "DeleteMethod,DeleteProperty")]
    [DataRow("remove property method from Order", "DeleteProperty", IntentType.DeleteProperty, "DeleteProperty")]
    // Change type versus validator.
    [DataRow("change type of property Total to Validator in Order", "ChangePropertyType", IntentType.ChangePropertyType,
        "ChangePropertyType,GenerateValidator")]
    // Remove validation forms, ahead of add, show and validator.
    [DataRow("remove validation from validator", "RemoveValidation", IntentType.RemoveValidation, "RemoveValidation,GenerateValidator")]
    [DataRow("remove business validation from Order.Name", "RemoveValidation", IntentType.RemoveBusinessValidation, "RemoveValidation")]
    [DataRow("delete business validation rule from Order", "RemoveValidation", IntentType.RemoveBusinessValidation, "RemoveValidation")]
    [DataRow("remove validation 3 in Order", "RemoveValidation", IntentType.RemoveValidation, "RemoveValidation")]
    [DataRow("remove validation validator from Order", "GenerateValidator", IntentType.GenerateValidator, "GenerateValidator")]
    // Add and show validation versus validator.
    [DataRow("add business validation validator in Order", "AddBusinessValidation", IntentType.AddBusinessValidation,
        "AddBusinessValidation,GenerateValidator")]
    [DataRow("add validation for validator in Customer", "AddValidation", IntentType.AddValidation, "AddValidation,GenerateValidator")]
    [DataRow("show validation validator", "ShowValidation", IntentType.ShowValidation, "ShowValidation,GenerateValidator")]
    public void The_first_guard_that_reads_a_phrase_wins(string phrase, string? winner, IntentType intent, string readers)
    {
        try
        {
            var matched = new List<string>();
            foreach (var guard in CommandFront.Guards)
            {
                SessionContext.CurrentClass = null;
                if (guard.TryParse(phrase, phrase, string.Empty) is not null)
                    matched.Add(guard.Name);
            }

            Assert.AreEqual(readers, string.Join(",", matched), $"The guards that read '{phrase}' changed.");
            Assert.AreEqual(winner, matched.FirstOrDefault(), $"The guard that wins '{phrase}' changed.");

            SessionContext.CurrentClass = null;
            Assert.AreEqual(intent, CommandFront.Parse(phrase, string.Empty).Intent, $"'{phrase}' parses as another intent.");
        }
        finally
        {
            SessionContext.CurrentClass = null;
        }
    }
}
