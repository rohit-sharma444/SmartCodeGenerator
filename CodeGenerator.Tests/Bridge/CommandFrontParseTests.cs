using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Bridge;

// CommandFront.Parse for a create-class phrase drives CommandEntityExtractor.Extract,
// which writes the un-synchronized static SessionContext.CurrentClass; the assembly
// runs method-parallel, so this class is opted out to match CommandEntityExtractorTests
// and BatchCommandDetectorTests.
[TestClass]
[DoNotParallelize]
public class CommandFrontParseTests
{
    [TestMethod]
    public void Create_class_named_A_inherits_keeps_the_name()
    {
        var cmd = CommandFront.Parse("create class A inherits Shape", "");
        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.AreEqual("A", cmd.ClassName);
        Assert.AreEqual("Shape", cmd.BaseClass);
    }

    [TestMethod]
    public void Create_class_extends_reads_the_base()
    {
        var cmd = CommandFront.Parse("create class A extends Shape", "");
        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.AreEqual("A", cmd.ClassName);
        Assert.AreEqual("Shape", cmd.BaseClass);
    }

    [TestMethod]
    public void Create_class_colon_reads_the_base()
    {
        var cmd = CommandFront.Parse("create class B : Shape", "");
        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.AreEqual("B", cmd.ClassName);
        Assert.AreEqual("Shape", cmd.BaseClass);
    }

    [TestMethod]
    public void Create_class_colon_with_properties()
    {
        var cmd = CommandFront.Parse("create class B : Shape with properties Size int", "");
        Assert.AreEqual("B", cmd.ClassName);
        Assert.AreEqual("Shape", cmd.BaseClass);
        Assert.HasCount(1, cmd.Properties);
        Assert.AreEqual("Size", cmd.Properties[0].Name);
    }

    // The colon form with a method tail fell to the mapper, which wrote the class with no base.
    [TestMethod]
    [DataRow("create class Sled : Shape and add method Slide")]
    [DataRow("create class Sled : Shape and create a method Slide")]
    [DataRow("create class Sled : Shape with properties Size int and add method Slide")]
    public void Create_class_colon_and_add_method_reads_base_and_method(string line)
    {
        var cmd = CommandFront.Parse(line, "");
        Assert.AreEqual(IntentType.CreateClass, cmd.Intent, line);
        Assert.AreEqual("Sled", cmd.ClassName, line);
        Assert.AreEqual("Shape", cmd.BaseClass, line);
        Assert.IsEmpty(cmd.Interfaces, line);
        CollectionAssert.AreEqual(new[] { "Slide" }, cmd.Methods.Select(m => m.Name).ToArray(), line);
        Assert.IsNull(CommandFront.TwoCommands(line), line);
    }

    // An `and add property` part was lost with no message: the line fell to the mapper, which read
    // no property from it (and, after a colon, no base), or the words stayed in the property list.
    [TestMethod]
    [DataRow("create class Kart : Shape and add property Size int", "Shape", "Size:int")]
    [DataRow("create class Kart inherits Shape and add property Size int", "Shape", "Size:int")]
    [DataRow("create class Kart and add property Size int", "", "Size:int")]
    [DataRow("create class Kart and add property Size int to Kart", "", "Size:int")]
    [DataRow("create class Kart and add a property Size int to the Kart class", "", "Size:int")]
    [DataRow("create class Kart and create field Size int", "", "Size:int")]
    [DataRow("create class Kart with properties Name string and add property Size int", "", "Name:string,Size:int")]
    [DataRow("create class Kart and add property Size int and add property Label string", "", "Size:int,Label:string")]
    [DataRow("create class Kart : Shape and add property Size int and add method Roll", "Shape", "Size:int")]
    public void Create_class_and_add_property_reads_the_property(string line, string baseClass, string properties)
    {
        var cmd = CommandFront.Parse(line, "");
        Assert.AreEqual(IntentType.CreateClass, cmd.Intent, line);
        Assert.AreEqual("Kart", cmd.ClassName, line);
        Assert.AreEqual(baseClass, cmd.BaseClass ?? string.Empty, line);
        Assert.AreEqual(properties, string.Join(",", cmd.Properties.Select(p => $"{p.Name}:{p.Type}")), line);
        Assert.IsEmpty(cmd.IgnoredProperties, line);
        Assert.IsEmpty(cmd.IgnoredWords, line);
        Assert.IsEmpty(cmd.IgnoredWordsBefore, line);
        Assert.IsNull(CommandFront.TwoCommands(line), line);
        if (line.EndsWith("Roll", StringComparison.Ordinal))
            CollectionAssert.AreEqual(new[] { "Roll" }, cmd.Methods.Select(m => m.Name).ToArray(), line);
        else
            Assert.IsEmpty(cmd.Methods, line);
    }

    // The class's own name as the property's TYPE is a self-reference, not the target: the strip of
    // a trailing own name made `Next Node` a string property called Next.
    [TestMethod]
    [DataRow("create class Node and add property Next Node", "Next:Node")]
    [DataRow("create class Node and add property Next Node to Node", "Next:Node")]
    [DataRow("create class Node and add property Children List<Node> for Node", "Children:List<Node>")]
    [DataRow("create class Node and add property Size int for Node", "Size:int")]
    public void Create_class_and_add_property_of_its_own_type(string line, string properties)
    {
        var cmd = CommandFront.Parse(line, "");
        Assert.AreEqual("Node", cmd.ClassName, line);
        Assert.AreEqual(properties, string.Join(",", cmd.Properties.Select(p => $"{p.Name}:{p.Type}")), line);
        Assert.IsEmpty(cmd.IgnoredWords, line);
    }

    [TestMethod]
    public void A_quoted_default_holding_and_add_property_is_one_value()
    {
        var cmd = CommandFront.Parse("create class Tom and add property Title string default \"x and add property y\"", "");
        var title = cmd.Properties.Single();
        Assert.AreEqual("Title", title.Name);
        Assert.AreEqual("\"x and add property y\"", title.Initializer);
    }

    // The entry of an `and add property` clause ended inside a quoted value that held a separator:
    // Note lost its default ("Ignored 'default'").
    [TestMethod]
    public void A_quoted_default_holding_a_separator_in_an_add_property_clause_is_kept()
    {
        var cmd = CommandFront.Parse("create class Kart and add property Note string default \"x, add property y\" and add function Roll", "");
        Assert.AreEqual("\"x, add property y\"", cmd.Properties.Single().Initializer);
        CollectionAssert.AreEqual(new[] { "Roll" }, cmd.Methods.Select(m => m.Name).ToArray());
        Assert.IsEmpty(cmd.IgnoredWords);
    }

    // The quoted value just before the clause was cut with it: Title lost its default.
    [TestMethod]
    [DataRow("create class Tom with properties Title string default \"x\" and add property Size int", "\"x\"")]
    [DataRow("create class Tom with properties Title string default 'x' and add property Size int", "'x'")]
    public void A_quoted_default_before_and_add_property_is_kept(string line, string initializer)
    {
        var cmd = CommandFront.Parse(line, "");
        Assert.AreEqual("Title:string,Size:int", string.Join(",", cmd.Properties.Select(p => $"{p.Name}:{p.Type}")), line);
        Assert.AreEqual(initializer, cmd.Properties[0].Initializer, line);
        Assert.IsEmpty(cmd.IgnoredWords, line);
    }

    [TestMethod]
    public void Create_interface_and_add_method_reads_the_method()
    {
        var cmd = CommandFront.Parse("create interface IX and add method Load", "");
        Assert.AreEqual(IntentType.CreateInterface, cmd.Intent);
        Assert.AreEqual("IX", cmd.InterfaceName);
        CollectionAssert.AreEqual(new[] { "Load" }, cmd.Methods.Select(m => m.Name).ToArray());
    }

    [TestMethod]
    public void Create_class_and_add_required_property_keeps_the_modifier()
    {
        var cmd = CommandFront.Parse("create class Kart and add required property Size int", "");
        Assert.AreEqual("Size", cmd.Properties.Single().Name);
        Assert.IsTrue(cmd.Properties.Single().Modifiers.HasFlag(PropertyModifiers.Required));
    }

    [TestMethod]
    public void Create_interface_and_add_property_reads_the_property()
    {
        var cmd = CommandFront.Parse("create interface IKart and add property Size int", "");
        Assert.AreEqual(IntentType.CreateInterface, cmd.Intent);
        Assert.AreEqual("IKart", cmd.InterfaceName);
        Assert.AreEqual("Size:int", string.Join(",", cmd.Properties.Select(p => $"{p.Name}:{p.Type}")));
        Assert.IsNull(CommandFront.TwoCommands("create interface IKart and add property Size int"));
    }

    [TestMethod]
    public void Create_a_class_a_inherits()
    {
        var cmd = CommandFront.Parse("create a class a inherits Shape", "");
        Assert.AreEqual("A", cmd.ClassName);
        Assert.AreEqual("Shape", cmd.BaseClass);
    }

    [TestMethod]
    public void Create_class_derives_from_reads_the_base()
    {
        var cmd = CommandFront.Parse("create class A derives from Shape", "");
        Assert.AreEqual("A", cmd.ClassName);
        Assert.AreEqual("Shape", cmd.BaseClass);
    }

    [TestMethod]
    public void Create_class_colon_list_is_base_then_interfaces()
    {
        var cmd = CommandFront.Parse("create class B : Shape, IFoo", "");
        Assert.AreEqual("B", cmd.ClassName);
        Assert.AreEqual("Shape", cmd.BaseClass);
        CollectionAssert.AreEqual(new[] { "IFoo" }, cmd.Interfaces.ToArray());
    }

    [TestMethod]
    public void Create_class_inherits_and_list_is_base_then_interfaces()
    {
        var cmd = CommandFront.Parse("create class A inherits Shape and IFoo", "");
        Assert.AreEqual("A", cmd.ClassName);
        Assert.AreEqual("Shape", cmd.BaseClass);
        CollectionAssert.AreEqual(new[] { "IFoo" }, cmd.Interfaces.ToArray());
    }

    [TestMethod]
    public void Create_class_implements_after_name()
    {
        var cmd = CommandFront.Parse("create class A implements IShape, IOther", "");
        Assert.AreEqual("A", cmd.ClassName);
        CollectionAssert.AreEqual(new[] { "IShape", "IOther" }, cmd.Interfaces.ToArray());
    }

    // "and" inside a name is not a list separator, and a member clause or a `with` clause after
    // the list is not an interface.
    [TestMethod]
    [DataRow("create class Order implements ICommand", "ICommand")]
    [DataRow("create class Order implements ICommandHandler", "ICommandHandler")]
    [DataRow("create class Order implements IBrand and IOperand", "IBrand,IOperand")]
    [DataRow("create class Order implements IShape and add method Area", "IShape")]
    [DataRow("create class Order implements IAuditable with properties Name string", "IAuditable")]
    public void Create_class_implements_reads_only_the_interface_names(string line, string expected)
    {
        var cmd = CommandFront.Parse(line, "");
        Assert.AreEqual("Order", cmd.ClassName);
        Assert.AreEqual(expected, string.Join(",", cmd.Interfaces));
    }

    [TestMethod]
    public void Create_class_resolves_intent_and_name()
    {
        var cmd = CommandFront.Parse("create a class called Customer", "");
        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.AreEqual("Customer", cmd.ClassName);
    }

    [TestMethod]
    public void Classes_in_project_guard_sets_intent_and_project_name()
    {
        var cmd = CommandFront.Parse("list classes in MyProject", "");
        Assert.AreEqual(IntentType.ListClassesInProject, cmd.Intent);
        Assert.AreEqual("MyProject", cmd.ProjectName);
    }

    [TestMethod]
    public void Literal_meta_command_bypasses_the_mapper()
    {
        var cmd = CommandFront.Parse("show learning", "");
        Assert.AreEqual(IntentType.ShowLearning, cmd.Intent);
    }

    [TestMethod]
    public void Unrecognized_input_is_Unknown()
    {
        var cmd = CommandFront.Parse("juggle the flamingo", "");
        Assert.AreEqual(IntentType.Unknown, cmd.Intent);
    }

    [TestMethod]
    public void Repository_intent_stays_dead()
    {
        // CreateRepository has no handler; the mapper must not reach it.
        var cmd = CommandFront.Parse("create a repository for Customer", "");
        Assert.AreNotEqual(IntentType.CreateRepository, cmd.Intent);
    }

    [TestMethod]
    public void Use_project_guard_sets_project_name()
    {
        var cmd = CommandFront.Parse("use project MyApp", "");
        Assert.AreEqual(IntentType.UseProject, cmd.Intent);
        Assert.AreEqual("MyApp", cmd.ProjectName);
    }

    [TestMethod]
    public void Add_validation_with_args_resolves_intent_and_fields()
    {
        var cmd = CommandFront.Parse(
            "add validation Email should not be blank on Email in Customer", "");
        Assert.AreEqual(IntentType.AddValidation, cmd.Intent);
        Assert.AreEqual("Email", cmd.PropertyName);
        Assert.AreEqual("Customer", cmd.ClassName);
    }

    [TestMethod]
    public void Show_validation_with_args_resolves_intent_and_class_name()
    {
        var cmd = CommandFront.Parse("show validation for Customer", "");
        Assert.AreEqual(IntentType.ShowValidation, cmd.Intent);
        Assert.AreEqual("Customer", cmd.ClassName);
    }

    [TestMethod]
    public void Generate_validator_resolves_intent_and_class_name()
    {
        var cmd = CommandFront.Parse("generate validator for Customer", "");
        Assert.AreEqual(IntentType.GenerateValidator, cmd.Intent);
        Assert.AreEqual("Customer", cmd.ClassName);
    }

    [TestMethod]
    public void Guard_command_reports_full_confidence()
    {
        var cmd = CommandFront.Parse("use project MyApp", "");
        Assert.AreEqual(1.0, cmd.Confidence);
    }

    [TestMethod]
    public void Mapper_command_carries_a_confidence()
    {
        var cmd = CommandFront.Parse("create a class called Customer", "");
        Assert.IsGreaterThan(0d, cmd.Confidence, $"expected NLE confidence, got {cmd.Confidence}");
    }

    [TestMethod]
    // "create class employee" was "Command not recognized" while "create class Employee"
    // worked: NLE tags a lower-case word as part of the target, so the mapper looked up
    // "class employee". The name is PascalCased, as the with-properties form already did,
    // and a lower-case manager/model/entity/field after "class" is a name, not a synonym.
    [DataRow("create class employee", "Employee")]
    [DataRow("create class manager", "Manager")]
    [DataRow("create class model", "Model")]
    [DataRow("create class entity", "Entity")]
    [DataRow("create class field", "Field")]
    [DataRow("create class order_line", "OrderLine")]
    [DataRow("Create Class employee", "Employee")]
    [DataRow("generate class invoice", "Invoice")]
    [DataRow("add class customer", "Customer")]
    [DataRow("create class Employee", "Employee")]
    [DataRow("create class Manager", "Manager")]
    public void Create_class_with_a_lower_case_name_is_recognised(string sentence, string expected)
    {
        var cmd = CommandFront.Parse(sentence, "");
        Assert.AreEqual(IntentType.CreateClass, cmd.Intent, sentence);
        Assert.AreEqual(expected, cmd.ClassName, sentence);
    }

    [TestMethod]
    public void Create_class_with_a_lower_case_name_and_properties_keeps_the_properties()
    {
        var cmd = CommandFront.Parse("create class employee with properties Name string, Age int", "");
        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.AreEqual("Employee", cmd.ClassName);
        CollectionAssert.AreEqual(
            new[] { "Name", "Age" },
            cmd.Properties.Select(p => p.Name).ToArray());
    }

    [TestMethod]
    // The lower-case form must not turn other commands or ordinary sentences into a class.
    [DataRow("create class library mylib")]
    [DataRow("create class with no name")]
    [DataRow("create classes for my shop")]
    [DataRow("I want to create class diagrams today")]
    public void A_sentence_that_is_not_create_class_name_is_not_a_class(string sentence)
    {
        var cmd = CommandFront.Parse(sentence, "");
        Assert.AreNotEqual(
            IntentType.CreateClass, cmd.Intent, $"{sentence} made class {cmd.ClassName}");
    }

    [TestMethod]
    // "create interface ishape" was "Command not recognized" while "create interface IShape"
    // worked - the create class defect again: NLE tags the lower-case name as part of the target.
    // The name follows InterfaceNaming: kept when it is I + a capital, else PascalCased and prefixed.
    [DataRow("create interface ishape", "IIshape")]
    [DataRow("create interface shape", "IShape")]
    [DataRow("generate interface repository", "IRepository")]
    [DataRow("create an interface shape", "IShape")]
    [DataRow("create interface IShape", "IShape")]
    [DataRow("create interface Shape", "IShape")]
    public void Create_interface_with_a_lower_case_name_is_recognised(string sentence, string expected)
    {
        var cmd = CommandFront.Parse(sentence, "");
        Assert.AreEqual(IntentType.CreateInterface, cmd.Intent, sentence);
        Assert.AreEqual(expected, cmd.InterfaceName, sentence);
        Assert.AreEqual(expected, cmd.ClassName, sentence);
    }

    [TestMethod]
    [DataRow("create interface with no name")]
    [DataRow("create interfaces for my shop")]
    [DataRow("I want to create interface diagrams today")]
    public void A_sentence_that_is_not_create_interface_name_is_not_an_interface(string sentence)
    {
        var cmd = CommandFront.Parse(sentence, "");
        Assert.AreNotEqual(
            IntentType.CreateInterface, cmd.Intent, $"{sentence} made interface {cmd.InterfaceName}");
    }
}
