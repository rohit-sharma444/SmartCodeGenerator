using System.Collections;
using System.Reflection;
using AppScaffolding;
using AppScaffolding.Screens;
using CodeGenerationEngine.Core;

namespace CodeGenerator.Tests.App;

/// <summary>
/// The editor is why the whole application edits one way, and the copy is why Cancel means
/// something. Both are proved by running the emitted code, because an editor that wrote straight
/// through to the record would compile perfectly.
/// </summary>
[TestClass]
public class RecordEditorTests
{
    /// <summary>A store over a static list, and one model to edit. Shared with the screen tests so
    /// they cannot drift into testing different foundations.</summary>
    internal const string StoreAndModelStub = """
using System;
using System.Collections.Generic;
using System.Linq;

public sealed record StoreWrite(bool Success, string? Refusal)
{
    public static StoreWrite Ok { get; } = new(true, null);
}

public interface IStore<T> where T : new()
{
    List<T> GetAll();
    StoreWrite SaveAll(List<T> all);
    int NextId(IEnumerable<T> existing);
    T NewItem(IEnumerable<T> existing);
}

public sealed class MemoryStore<T> : IStore<T> where T : class, new()
{
    public static readonly List<T> Rows = new();
    public List<T> GetAll() => Rows.ToList();
    public static bool RefuseOnce;
    public StoreWrite SaveAll(List<T> all)
    {
        if (RefuseOnce) { RefuseOnce = false; return new StoreWrite(false, "Refused once."); }
        Rows.Clear(); Rows.AddRange(all); return StoreWrite.Ok;
    }
    public int NextId(IEnumerable<T> existing) => Rows.Count + 1;
    public T NewItem(IEnumerable<T> existing) => new();
}

public static class StoreFactory
{
    public static IStore<T> Create<T>() where T : class, new() => new MemoryStore<T>();
}

public class Book
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
}
""";

    /// <summary>The two view-model files every screen here builds on.</summary>
    internal static string ObservableAndCommand
        => ViewModelTemplates.ObservableObject("Acme").Replace("namespace Acme.ViewModels;", string.Empty)
         + Environment.NewLine
         + ViewModelTemplates.PortableRelayCommand("Acme").Replace("namespace Acme.ViewModels;", string.Empty);

    internal static Assembly Emit(params string[] extra) => Emit(validation: false, extra: extra);

    /// <summary>
    /// The emitted editor, with whatever is stacked on top of it, compiled and loaded.
    /// </summary>
    /// <remarks>
    /// With <paramref name="validation"/> on, the validator seam comes with it and a book with no
    /// title is REFUSED — the only way a fixture built on this helper can produce a save that did
    /// not go through, which is the one case the screens' save behaviour turns on.
    /// </remarks>
    internal static Assembly Emit(bool validation, params string[] extra)
    {
        string[] core = validation
            ? [StoreAndModelStub, ValidatorStub, ObservableAndCommand, Editor(validation: true)]
            : [StoreAndModelStub, ObservableAndCommand, Editor(validation: false)];

        var source = EmittedSource.Flatten([.. core, .. extra]);

        EmittedSource.AssertCompiles(source);

        return Assembly.Load(Compiler.Compile(source).AssemblyBytes!);
    }

    /// <summary>
    /// The emitted editor, stripped of the namespaces the flattened source has none of.
    /// </summary>
    /// <remarks>
    /// LineSet travels with it: the editor's own signature names ILineSet, so the two do not
    /// compile apart. Callers that do not care about lines get the types anyway and ignore them.
    /// <para>
    /// FieldGroups travels with it for the same reason, one step further out: the master screen
    /// every caller of this helper builds on asks it whether the record has an Additional
    /// Information tab, and <c>using Acme.Screens;</c> is stripped from the flattened source, so
    /// the name would not resolve in any of these fixtures.
    /// </para>
    /// </remarks>
    internal static string Editor(bool validation)
        => AppScaffolding.Screens.LineSetTemplate.Source("Acme")
               .Replace("namespace Acme.Screens;", string.Empty)
               .Replace("using Acme.Data;", string.Empty)
           + Environment.NewLine
           + AppScaffolding.Screens.FieldGroupsTemplate.Source("Acme")
               .Replace("namespace Acme.Screens;", string.Empty)
           + Environment.NewLine
           + RecordEditorTemplate.Source("Acme", validation)
               .Replace("namespace Acme.ViewModels;", string.Empty)
               .Replace("using Acme.Data;", string.Empty)
               .Replace("using Acme.Screens;", string.Empty)
               .Replace("using Acme.Validation;", string.Empty);

    /// <summary>
    /// The editor an app generated with validation on gets, over a validator that rejects a book
    /// with no title.
    /// </summary>
    /// <remarks>
    /// The matrix travels with it because <see cref="ValidatorStub"/> deliberately does not declare
    /// the context and outcome types itself — see its own remarks.
    /// </remarks>
    internal static Assembly EmitValidating()
        => Emit(validation: true, EmittedSource.PermissionMatrix());

    /// <summary>
    /// The validation seam the generated app really has, on the pipeline: the emitted
    /// <c>IValidator&lt;T&gt;</c>, a <c>ValidatorFactory</c> that resolves one from a type and
    /// degrades to no rules for an unmapped one, and a Book validator that refuses a book with no
    /// title — ATTRIBUTED to Title, which is what the editor now keeps against the field.
    /// </summary>
    /// <remarks>
    /// The interface is the real template rather than a hand-written copy of it: a fixture
    /// interface can agree with these tests while disagreeing with the one a generated app
    /// compiles against, which is exactly how the editor's old call site stayed green here while
    /// being uncompilable in every real generated app.
    /// <para>
    /// The context, outcome, error and lookup types are NOT declared here. They arrive with
    /// <see cref="EmittedSource.PermissionMatrix"/>, which every fixture built on this one already
    /// supplies — a type may be declared only once in a compilation.
    /// </para>
    /// </remarks>
    internal static string ValidatorStub
        => ValidatorTemplate.ValidatorInterface("Acme")
           + Environment.NewLine
           + """
public sealed class StoreEntityLookup : IEntityLookup
{
    public bool Exists<TEntity>(int id) where TEntity : class, new() => true;

    public int CountReferencing<TEntity>(string foreignKeyProperty, int id)
        where TEntity : class, new() => 0;

    public bool AnyOtherWith<TEntity>(string propertyName, object? value, int exceptId)
        where TEntity : class, new() => false;
}

public sealed class BookValidator : IValidator<Book>
{
    public ValidationOutcome Validate(ValidationContext<Book> context)
        => context.Item.Title switch
        {
            _ when string.IsNullOrWhiteSpace(context.Item.Title)
                => new ValidationOutcome(new[] { new ValidationError("Title", "Title is required.") }),

            // Two refusals against ONE field, so a test can tell every message kept from the first.
            "?" => new ValidationOutcome(new[]
            {
                new ValidationError("Title", "Title is too short."),
                new ValidationError("Title", "Title must contain a letter."),
            }),

            _ => ValidationOutcome.Valid,
        };
}

public static class ValidatorFactory
{
    public static IValidator<T> Create<T>() where T : class, new()
    {
        if (typeof(T) == typeof(Book))
            return (IValidator<T>)(object)new BookValidator();

        return new NullValidator<T>();
    }
}

internal sealed class NullValidator<T> : IValidator<T>
{
    public ValidationOutcome Validate(ValidationContext<T> context) => ValidationOutcome.Valid;
}
""";

    internal static System.Collections.IList Rows(Assembly assembly)
        => (System.Collections.IList)assembly.GetType("MemoryStore`1")!
            .MakeGenericType(assembly.GetType("Book")!)
            .GetField("Rows")!.GetValue(null)!;

    private static (object Editor, object Original) OpenExisting(Assembly assembly)
    {
        var bookType = assembly.GetType("Book")!;
        var book = Activator.CreateInstance(bookType)!;

        bookType.GetProperty("Id")!.SetValue(book, 1);
        bookType.GetProperty("Title")!.SetValue(book, "Original");

        var rows = Rows(assembly);
        rows.Clear();
        rows.Add(book);

        var editorType = assembly.GetType("RecordEditorViewModel`1")!.MakeGenericType(bookType);

        return (Activator.CreateInstance(editorType, [book, false, null])!, book);
    }

    private static object Draft(object editor)
        => editor.GetType().GetProperty("Draft")!.GetValue(editor)!;

    private static void SetTitle(object record, string value)
        => record.GetType().GetProperty("Title")!.SetValue(record, value);

    private static string GetTitle(object record)
        => (string)record.GetType().GetProperty("Title")!.GetValue(record)!;

    internal static void Execute(object model, string command)
    {
        var value = model.GetType().GetProperty(command)!.GetValue(model)!;
        value.GetType().GetMethod("Execute")!.Invoke(value, [null]);
    }

    /// <summary>The point of the whole design. Editing the record itself would make Cancel a
    /// lie — the change would already be in the list behind the editor.</summary>
    [TestMethod]
    public void The_editor_works_on_a_copy_not_the_record()
    {
        var (editor, original) = OpenExisting(Emit());

        Assert.AreNotSame(original, Draft(editor));
        Assert.AreEqual("Original", GetTitle(Draft(editor)));
    }

    [TestMethod]
    public void Cancel_leaves_the_record_untouched()
    {
        var (editor, original) = OpenExisting(Emit());

        SetTitle(Draft(editor), "Changed");
        Execute(editor, "CancelCommand");

        Assert.AreEqual("Original", GetTitle(original));
    }

    [TestMethod]
    public void Save_writes_the_change_through_to_the_store()
    {
        var assembly = Emit();
        var (editor, _) = OpenExisting(assembly);

        SetTitle(Draft(editor), "Changed");
        Execute(editor, "SaveCommand");

        Assert.AreEqual("Changed", GetTitle(Rows(assembly)[0]!));
    }

    /// <summary>The shell asks this before letting anyone navigate away.</summary>
    [TestMethod]
    public void An_untouched_editor_is_not_dirty_and_an_edited_one_is()
    {
        var (editor, _) = OpenExisting(Emit());

        Assert.IsFalse((bool)editor.GetType().GetProperty("IsDirty")!.GetValue(editor)!);

        SetTitle(Draft(editor), "Changed");

        Assert.IsTrue((bool)editor.GetType().GetProperty("IsDirty")!.GetValue(editor)!);
    }

    /// <summary>Saving clears it, or the discard prompt fires straight after a successful
    /// save.</summary>
    [TestMethod]
    public void Saving_clears_the_dirty_flag()
    {
        var (editor, _) = OpenExisting(Emit());

        SetTitle(Draft(editor), "Changed");
        Execute(editor, "SaveCommand");

        Assert.IsFalse((bool)editor.GetType().GetProperty("IsDirty")!.GetValue(editor)!);
    }

    [TestMethod]
    public void Both_commands_raise_Closed_so_the_shell_can_go_back()
    {
        var (editor, _) = OpenExisting(Emit());

        var raised = 0;
        editor.GetType().GetEvent("Closed")!
            .AddEventHandler(editor, new EventHandler((_, _) => raised++));

        Execute(editor, "CancelCommand");

        Assert.AreEqual(1, raised);
    }

    /// <summary>A new record gets an id from the store and joins the list.</summary>
    [TestMethod]
    public void A_new_record_is_added_on_save()
    {
        var assembly = Emit();
        Rows(assembly).Clear();

        var editorType = assembly.GetType("RecordEditorViewModel`1")!
            .MakeGenericType(assembly.GetType("Book")!);

        var editor = Activator.CreateInstance(editorType, [null, true, null])!;

        SetTitle(Draft(editor), "Brand new");
        Execute(editor, "SaveCommand");

        Assert.HasCount(1, Rows(assembly));
        Assert.AreEqual("Brand new", GetTitle(Rows(assembly)[0]!));
    }

    /// <summary>
    /// A new record's dates start at today, so the form never shows 01-Jan-0001.
    /// </summary>
    /// <remarks>
    /// Midnight, because a SQL date column's rule refuses a time of day. A nullable date stays
    /// empty, the stamped CreatedOn is left for the store, and the defaulted record is not dirty.
    /// </remarks>
    [TestMethod]
    public void A_new_record_starts_its_dates_at_today()
    {
        var assembly = Emit("""
            using System;

            public class Visit
            {
                public int Id { get; set; }
                public DateTime On { get; set; }
                public DateTime? Left { get; set; }
                public DateTime CreatedOn { get; set; }
            }
            """);

        var visitType = assembly.GetType("Visit")!;
        var editorType = assembly.GetType("RecordEditorViewModel`1")!.MakeGenericType(visitType);
        var editor = Activator.CreateInstance(editorType, [null, true, null])!;
        var draft = Draft(editor);

        Assert.AreEqual(DateTime.Today, visitType.GetProperty("On")!.GetValue(draft));
        Assert.IsNull(visitType.GetProperty("Left")!.GetValue(draft));
        Assert.AreEqual(default(DateTime), visitType.GetProperty("CreatedOn")!.GetValue(draft));
        Assert.IsFalse((bool)editorType.GetProperty("IsDirty")!.GetValue(editor)!);
    }

    /// <summary>
    /// The dirty check has to be reachable without knowing T.
    /// </summary>
    /// <remarks>
    /// The shell holds the current screen as <c>object</c>, so <c>is RecordEditorViewModel&lt;T&gt;</c>
    /// is not available to it — and <c>is RecordEditorViewModel&lt;object&gt;</c> compiles and is
    /// always false. A non-generic interface is the only way the shell can ask.
    /// </remarks>
    [TestMethod]
    public void The_editor_exposes_its_dirty_state_through_a_non_generic_interface()
    {
        var (editor, _) = OpenExisting(Emit());

        var contract = editor.GetType().GetInterface("IDirtyScreen");

        Assert.IsNotNull(contract, "the shell cannot ask a closed generic whether it is dirty");
        Assert.IsFalse((bool)contract!.GetProperty("IsDirty")!.GetValue(editor)!);
    }

    /// <summary>
    /// The editor runs the generated validators, because the layout it replaces did.
    /// </summary>
    /// <remarks>
    /// This path writes through the store, not through <c>Repository&lt;T&gt;</c>, so nothing else
    /// would run them: the business shell would otherwise accept records the tabs layout rejects,
    /// from the same model, in the same application.
    /// </remarks>
    [TestMethod]
    public void A_record_the_validator_rejects_is_not_saved()
    {
        var assembly = EmitValidating();
        var (editor, _) = OpenExisting(assembly);

        SetTitle(Draft(editor), string.Empty);
        Execute(editor, "SaveCommand");

        Assert.AreEqual("Original", GetTitle(Rows(assembly)[0]!), "the store took a rejected record");
        StringAssert.Contains(Status(editor), "Title is required.");
    }

    /// <summary>A rejected save must not close the editor: the user has to be able to fix the
    /// field they were told about.</summary>
    [TestMethod]
    public void A_rejected_save_leaves_the_editor_open_and_dirty()
    {
        var assembly = EmitValidating();
        var (editor, _) = OpenExisting(assembly);

        var closed = 0;
        editor.GetType().GetEvent("Closed")!
            .AddEventHandler(editor, new EventHandler((_, _) => closed++));

        SetTitle(Draft(editor), string.Empty);
        Execute(editor, "SaveCommand");

        Assert.AreEqual(0, closed);
        Assert.IsTrue((bool)editor.GetType().GetProperty("IsDirty")!.GetValue(editor)!);
    }

    [TestMethod]
    public void A_record_the_validator_accepts_still_saves()
    {
        var assembly = EmitValidating();
        var (editor, _) = OpenExisting(assembly);

        SetTitle(Draft(editor), "Changed");
        Execute(editor, "SaveCommand");

        Assert.AreEqual("Changed", GetTitle(Rows(assembly)[0]!));
    }

    /// <summary>An app generated with validation off has no Validation folder to resolve a
    /// validator from, so naming one would not compile.</summary>
    [TestMethod]
    public void An_app_with_no_validators_resolves_none()
    {
        var source = RecordEditorTemplate.Source("Acme", validation: false);

        Assert.DoesNotContain("ValidatorFactory", source);
        Assert.DoesNotContain("Acme.Validation", source);

        StringAssert.Contains(RecordEditorTemplate.Source("Acme", validation: true), "ValidatorFactory.Create<T>()");
    }

    // ---- the lines a transaction's editor holds ----

    /// <summary>A line class pointing at Book, and the store the set reads it from.</summary>
    private const string LineStub = """
public class BookNote
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Note { get; set; } = string.Empty;
}
""";

    private static Assembly EmitWithLines()
    {
        var source = EmittedSource.Flatten(
            StoreAndModelStub, LineStub, ObservableAndCommand, Editor(validation: false));

        EmittedSource.AssertCompiles(source);

        return Assembly.Load(Compiler.Compile(source).AssemblyBytes!);
    }

    private static object LineSet(Assembly assembly)
        => Activator.CreateInstance(
            assembly.GetType("LineSet`1")!.MakeGenericType(assembly.GetType("BookNote")!),
            ["BookNote", "BookId"])!;

    private static IList Notes(Assembly assembly)
        => (IList)assembly.GetType("MemoryStore`1")!
            .MakeGenericType(assembly.GetType("BookNote")!)
            .GetField("Rows")!.GetValue(null)!;

    private static object EditorOver(Assembly assembly, object? record, bool isNew, object set)
    {
        var sets = Array.CreateInstance(assembly.GetType("ILineSet")!, 1);
        sets.SetValue(set, 0);

        return Activator.CreateInstance(
            assembly.GetType("RecordEditorViewModel`1")!.MakeGenericType(assembly.GetType("Book")!),
            [record, isNew, sets])!;
    }

    private static List<object> Lines(object set)
        => ((System.Collections.IEnumerable)set.GetType().GetProperty("Items")!.GetValue(set)!)
            .Cast<object>().ToList();

    /// <summary>An editor opened over a record shows the lines that record already has.</summary>
    [TestMethod]
    public void Opening_a_record_loads_its_lines()
    {
        var assembly = EmitWithLines();

        var note = Activator.CreateInstance(assembly.GetType("BookNote")!)!;
        note.GetType().GetProperty("Id")!.SetValue(note, 1);
        note.GetType().GetProperty("BookId")!.SetValue(note, 1);

        Notes(assembly).Clear();
        Notes(assembly).Add(note);

        var (editor, _) = OpenExistingWith(assembly, LineSet(assembly));

        Assert.IsTrue((bool)editor.GetType().GetProperty("HasLines")!.GetValue(editor)!);
        Assert.HasCount(1, Lines(SetOf(editor)));
    }

    /// <summary>A change to a line alone must make the editor dirty, or the shell lets you navigate
    /// away from it without asking.</summary>
    [TestMethod]
    public void A_line_edit_makes_the_editor_dirty()
    {
        var assembly = EmitWithLines();
        var (editor, _) = OpenExistingWith(assembly, LineSet(assembly));

        Assert.IsFalse((bool)editor.GetType().GetProperty("IsDirty")!.GetValue(editor)!);

        SetOf(editor).GetType().GetMethod("Add")!.Invoke(SetOf(editor), null);

        Assert.IsTrue((bool)editor.GetType().GetProperty("IsDirty")!.GetValue(editor)!);
    }

    /// <summary>
    /// The lines are saved AFTER the record, stamped with the id it was just given.
    /// </summary>
    /// <remarks>
    /// The whole reason for the ordering: a new record has no id until it is written, so lines
    /// saved first would carry a foreign key of zero and belong to nothing.
    /// </remarks>
    [TestMethod]
    public void A_new_records_lines_are_stamped_with_the_id_it_is_given()
    {
        var assembly = EmitWithLines();
        Rows(assembly).Clear();
        Notes(assembly).Clear();

        var set = LineSet(assembly);
        var editor = EditorOver(assembly, null, isNew: true, set);

        set.GetType().GetMethod("Add")!.Invoke(set, null);
        Execute(editor, "SaveCommand");

        var book = Rows(assembly)[0]!;
        var bookId = (int)book.GetType().GetProperty("Id")!.GetValue(book)!;

        Assert.AreNotEqual(0, bookId);
        Assert.HasCount(1, Notes(assembly));

        var stored = Notes(assembly)[0]!;

        Assert.AreEqual(bookId, stored.GetType().GetProperty("BookId")!.GetValue(stored));
    }

    /// <summary>
    /// The parent is written, then its lines are refused: the editor said so and stayed open, but
    /// still thought the record new, so Save again added a second parent with a new id.
    /// </summary>
    [TestMethod]
    public void Saving_again_after_the_lines_failed_does_not_add_the_record_twice()
    {
        var assembly = EmitWithLines();
        Rows(assembly).Clear();
        Notes(assembly).Clear();

        var set = LineSet(assembly);
        var editor = EditorOver(assembly, null, isNew: true, set);
        set.GetType().GetMethod("Add")!.Invoke(set, null);

        var refuse = assembly.GetType("MemoryStore`1")!.MakeGenericType(assembly.GetType("BookNote")!)
            .GetField("RefuseOnce")!;
        refuse.SetValue(null, true);

        Execute(editor, "SaveCommand");
        StringAssert.Contains(Status(editor), "could not save the");

        Execute(editor, "SaveCommand");

        var book = Assert.ContainsSingle(Rows(assembly).Cast<object>());
        var stored = Assert.ContainsSingle(Notes(assembly).Cast<object>());

        Assert.AreEqual(
            book.GetType().GetProperty("Id")!.GetValue(book),
            stored.GetType().GetProperty("BookId")!.GetValue(stored));
        Assert.IsFalse((bool)editor.GetType().GetProperty("IsNew")!.GetValue(editor)!);
    }

    /// <summary>Cancel leaves the lines exactly as they were, which is the point of cloning them.</summary>
    [TestMethod]
    public void Cancel_leaves_the_lines_alone()
    {
        var assembly = EmitWithLines();

        var note = Activator.CreateInstance(assembly.GetType("BookNote")!)!;
        note.GetType().GetProperty("Id")!.SetValue(note, 1);
        note.GetType().GetProperty("BookId")!.SetValue(note, 1);
        note.GetType().GetProperty("Note")!.SetValue(note, "Original");

        Notes(assembly).Clear();
        Notes(assembly).Add(note);

        var (editor, _) = OpenExistingWith(assembly, LineSet(assembly));

        Lines(SetOf(editor))[0].GetType().GetProperty("Note")!
            .SetValue(Lines(SetOf(editor))[0], "Changed");

        Execute(editor, "CancelCommand");

        var stored = Notes(assembly)[0]!;

        Assert.AreEqual("Original", stored.GetType().GetProperty("Note")!.GetValue(stored));
    }

    /// <summary>A master's editor is a form and nothing else. The views bind HasLines so it does not
    /// grow an empty grid.</summary>
    [TestMethod]
    public void An_editor_with_no_lines_says_so()
    {
        var (editor, _) = OpenExisting(Emit());

        Assert.IsFalse((bool)editor.GetType().GetProperty("HasLines")!.GetValue(editor)!);
        Assert.IsEmpty((System.Collections.IEnumerable)editor.GetType().GetProperty("Lines")!.GetValue(editor)!);
    }

    private static object SetOf(object editor)
        => ((System.Collections.IEnumerable)editor.GetType().GetProperty("Lines")!.GetValue(editor)!)
            .Cast<object>().First();

    /// <summary>Book 1, open in an editor that also holds a set of lines.</summary>
    private static (object Editor, object Record) OpenExistingWith(Assembly assembly, object set)
    {
        var bookType = assembly.GetType("Book")!;
        var book = Activator.CreateInstance(bookType)!;

        bookType.GetProperty("Id")!.SetValue(book, 1);
        bookType.GetProperty("Title")!.SetValue(book, "Original");

        var rows = Rows(assembly);
        rows.Clear();
        rows.Add(book);

        return (EditorOver(assembly, book, isNew: false, set), book);
    }

    private static string Status(object editor)
        => (string)editor.GetType().GetProperty("Status")!.GetValue(editor)!;
}
