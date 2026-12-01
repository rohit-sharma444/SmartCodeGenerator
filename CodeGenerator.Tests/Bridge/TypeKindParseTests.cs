using CodeGenerationEngine.Core;
using CodeGenerationEngine.Models;
using NaturalLanguageBridge;

namespace CodeGenerator.Tests.Bridge;

/// <summary>
/// record, struct and abstract/static/sealed in a create command are read into
/// <see cref="ParsedCommand.Kind"/> and <see cref="ParsedCommand.Modifier"/>.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TypeKindParseTests
{
    private string _workspace = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        SessionContext.Clear();
        ProjectManager.CurrentProject = null;
        LearnedIntentStore.UseInMemory();
        _workspace = Path.Combine(Path.GetTempPath(), "cg_typekind_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workspace);
    }

    [TestCleanup]
    public void Cleanup()
    {
        SessionContext.Clear();
        try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
    }

    [TestMethod]
    [DataRow("create record Money with properties Amount decimal and Currency string", "Money", DeclaredKind.Record, TypeModifier.None)]
    [DataRow("create struct Point with properties X int and Y int", "Point", DeclaredKind.Struct, TypeModifier.None)]
    [DataRow("create abstract class Shape with methods Area returns decimal", "Shape", DeclaredKind.Class, TypeModifier.Abstract)]
    [DataRow("create static class Helpers", "Helpers", DeclaredKind.Class, TypeModifier.Static)]
    [DataRow("create sealed class Token", "Token", DeclaredKind.Class, TypeModifier.Sealed)]
    [DataRow("create abstract record Entity", "Entity", DeclaredKind.Record, TypeModifier.Abstract)]
    [DataRow("create sealed record Money", "Money", DeclaredKind.Record, TypeModifier.Sealed)]
    [DataRow("create a record money", "Money", DeclaredKind.Record, TypeModifier.None)]
    [DataRow("create record Model with properties Amount decimal", "Model", DeclaredKind.Record, TypeModifier.None)]
    [DataRow("create struct Entity", "Entity", DeclaredKind.Struct, TypeModifier.None)]
    [DataRow("create class Record", "Record", DeclaredKind.Class, TypeModifier.None)]
    [DataRow("create class Struct", "Struct", DeclaredKind.Class, TypeModifier.None)]
    [DataRow("create record struct P", "P", DeclaredKind.RecordStruct, TypeModifier.None)]
    [DataRow("create a record struct P with properties X int and Y int", "P", DeclaredKind.RecordStruct, TypeModifier.None)]
    [DataRow("create record class P", "P", DeclaredKind.Record, TypeModifier.None)]
    [DataRow("create sealed record class P", "P", DeclaredKind.Record, TypeModifier.Sealed)]
    public void Kind_and_modifier_are_read(string sentence, string name, DeclaredKind kind, TypeModifier modifier)
    {
        var cmd = CommandFront.Parse(sentence, _workspace);

        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.AreEqual(name, cmd.ClassName);
        Assert.AreEqual(kind, cmd.Kind);
        Assert.AreEqual(modifier, cmd.Modifier);
        Assert.IsFalse(cmd.Metadata.ContainsKey(ParsedCommand.KindErrorKey));
    }

    [TestMethod]
    public void Record_keeps_its_properties()
    {
        var cmd = CommandFront.Parse("create record Money with properties Amount decimal and Currency string", _workspace);

        Assert.HasCount(2, cmd.Properties);
    }

    [TestMethod]
    public void Abstract_class_keeps_its_methods()
    {
        var cmd = CommandFront.Parse("create abstract class Shape with methods Area returns decimal", _workspace);

        Assert.HasCount(1, cmd.Methods);
    }

    [TestMethod]
    public void Record_keeps_its_interfaces()
    {
        var cmd = CommandFront.Parse("create record Money implements IEquatable", _workspace);

        CollectionAssert.AreEqual(new[] { "IEquatable" }, cmd.Interfaces);
        Assert.AreEqual(DeclaredKind.Record, cmd.Kind);
    }

    [TestMethod]
    [DataRow("create static struct P", "A struct cannot be static.")]
    [DataRow("create sealed abstract class S", "A class cannot be both sealed and abstract.")]
    [DataRow("create static record R", "A record cannot be static.")]
    [DataRow("create abstract struct P", "A struct cannot be abstract.")]
    [DataRow("create sealed struct P", "A struct cannot be sealed.")]
    [DataRow("create abstract record struct P", "A record struct cannot be abstract.")]
    [DataRow("create sealed record struct P", "A record struct cannot be sealed.")]
    [DataRow("create static record struct P", "A record struct cannot be static.")]
    public void Impossible_pairs_are_refused_with_the_rule(string sentence, string rule)
    {
        var cmd = CommandFront.Parse(sentence, _workspace);

        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.IsTrue(cmd.Metadata.TryGetValue(ParsedCommand.KindErrorKey, out var error));
        StringAssert.Contains(error, rule);
    }

    [TestMethod]
    public void Record_struct_keeps_its_properties_and_reads_interfaces_after_a_colon()
    {
        var cmd = CommandFront.Parse("create record struct P : IShape with properties X int and Y int", _workspace);

        Assert.AreEqual(DeclaredKind.RecordStruct, cmd.Kind);
        CollectionAssert.AreEqual(new[] { "X", "Y" }, cmd.Properties.Select(p => p.Name).ToArray());
        Assert.IsTrue(string.IsNullOrEmpty(cmd.BaseClass), cmd.BaseClass);
        CollectionAssert.AreEqual(new[] { "IShape" }, cmd.Interfaces);
    }

    [TestMethod]
    [DataRow("create static class library Data", "static", "Data")]
    [DataRow("create a static class library Data", "static", "Data")]
    [DataRow("create abstract class library Data", "abstract", "Data")]
    [DataRow("create sealed class library Data", "sealed", "Data")]
    [DataRow("create static class library Books", "static", "Books")]
    public void A_modifier_on_a_class_library_is_refused(string sentence, string modifier, string name)
    {
        var cmd = CommandFront.Parse(sentence, _workspace);

        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.IsTrue(cmd.Metadata.TryGetValue(ParsedCommand.KindErrorKey, out var error));
        Assert.AreEqual(
            $"A class library is a project, and a project cannot be {modifier}. "
            + $"Did you mean 'create class library {name}' or 'create {modifier} class {name}'?",
            error);
    }

    [TestMethod]
    public void A_class_library_with_no_modifier_is_still_a_project()
    {
        Assert.AreEqual(IntentType.CreateProject, CommandFront.Parse("create class library Data", _workspace).Intent);
        Assert.AreEqual(IntentType.CreateProject, CommandFront.Parse("create a class library Data", _workspace).Intent);
        // Unchanged: with no modifier, `class Library` is the existing project phrasing.
        Assert.AreEqual(IntentType.CreateProject, CommandFront.Parse("create class Library", _workspace).Intent);
    }

    [TestMethod]
    [DataRow("create static class Library", TypeModifier.Static, "", "", "")]
    [DataRow("create static class library", TypeModifier.Static, "", "", "")]
    [DataRow("create static class Library with properties Name string", TypeModifier.Static, "Name", "", "")]
    [DataRow("create abstract class Library inherits Base", TypeModifier.Abstract, "", "Base", "")]
    [DataRow("create sealed class Library : Base", TypeModifier.Sealed, "", "Base", "")]
    [DataRow("create sealed class Library implements IShape", TypeModifier.Sealed, "", "", "IShape")]
    [DataRow("create static class LibraryItem", TypeModifier.Static, "", "", "")]
    public void A_modified_class_named_library_is_a_class_with_its_tail(
        string sentence, TypeModifier modifier, string property, string baseClass, string iface)
    {
        var cmd = CommandFront.Parse(sentence, _workspace);

        Assert.AreEqual(IntentType.CreateClass, cmd.Intent);
        Assert.AreEqual(sentence.EndsWith("LibraryItem", StringComparison.Ordinal) ? "LibraryItem" : "Library", cmd.ClassName);
        Assert.AreEqual(modifier, cmd.Modifier);
        Assert.IsFalse(cmd.Metadata.ContainsKey(ParsedCommand.KindErrorKey), cmd.Metadata.GetValueOrDefault(ParsedCommand.KindErrorKey));
        CollectionAssert.AreEqual(property.Length == 0 ? Array.Empty<string>() : new[] { property },
            cmd.Properties.Select(p => p.Name).ToArray());
        Assert.AreEqual(baseClass, cmd.BaseClass ?? string.Empty);
        CollectionAssert.AreEqual(iface.Length == 0 ? Array.Empty<string>() : new[] { iface }, cmd.Interfaces);
    }

    [TestMethod]
    [DataRow("create enum Status with values")]
    [DataRow("create enum Status with members")]
    [DataRow("create enum Status having values")]
    public void Create_enum_with_only_the_list_word_has_no_values(string sentence)
    {
        var cmd = CommandFront.Parse(sentence, _workspace);

        Assert.AreEqual(IntentType.CreateEnum, cmd.Intent);
        Assert.IsEmpty(cmd.EnumValues);
        Assert.IsFalse(cmd.Metadata.ContainsKey(ParsedCommand.KindErrorKey));
    }

    [TestMethod]
    [DataRow("create enum Color having values Red, Green", new[] { "Red", "Green" })]
    [DataRow("create enum Color with values Red, Green, and Blue", new[] { "Red", "Green", "Blue" })]
    public void Create_enum_reads_the_values(string sentence, string[] values)
    {
        var cmd = CommandFront.Parse(sentence, _workspace);

        Assert.AreEqual(IntentType.CreateEnum, cmd.Intent);
        CollectionAssert.AreEqual(values, cmd.EnumValues);
    }

    [TestMethod]
    [DataRow("add value Archived to enum Status", IntentType.AddEnumValue)]
    [DataRow("add a value Archived to Status", IntentType.AddEnumValue)]
    [DataRow("add the value Archived to Status", IntentType.AddEnumValue)]
    [DataRow("remove the value Archived from Status", IntentType.RemoveEnumValue)]
    [DataRow("delete a value Archived from enum Status", IntentType.RemoveEnumValue)]
    public void Enum_value_edits_take_an_article_and_the_word_enum(string sentence, IntentType intent)
    {
        var cmd = CommandFront.Parse(sentence, _workspace);

        Assert.AreEqual(intent, cmd.Intent);
        Assert.AreEqual("Status", cmd.ClassName);
        CollectionAssert.AreEqual(new[] { "Archived" }, cmd.EnumValues);
    }

    [TestMethod]
    [DataRow("record")]
    [DataRow("struct")]
    [DataRow("record struct")]
    [DataRow("abstract class")]
    [DataRow("static class")]
    [DataRow("sealed class")]
    public void Help_names_each_kind(string kind)
    {
        StringAssert.Contains(CommandDictionary.GetHelpText(), kind);
        Assert.IsTrue(
            CommandDictionary.Commands.Any(c => c.Command.Contains(kind, StringComparison.Ordinal)
                || c.Description.Contains(kind, StringComparison.Ordinal)),
            $"no command entry names '{kind}'");
    }

    [TestMethod]
    public void Record_and_add_method_is_one_command()
    {
        Assert.IsNull(CommandFront.TwoCommands("create record Money and add method Total to Money"));
        Assert.IsNull(CommandFront.TwoCommands("create abstract class Shape and add method Area to Shape"));
    }
}
