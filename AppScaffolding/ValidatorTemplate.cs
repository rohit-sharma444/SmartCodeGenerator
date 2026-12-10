using System.Text;
using System.Text.RegularExpressions;
using CodeGenerationEngine.Core.Validation;
using CodeGenerationEngine.Models;

namespace AppScaffolding;

/// <summary>
/// Emits the generated app's <c>Validation/</c> folder: the <c>IValidator&lt;T&gt;</c> seam, the
/// <c>IEntityLookup</c> foreign-key seam, a <c>ValidatorFactory</c> that resolves a validator from
/// a type, and one validator per model.
/// </summary>
/// <remarks>
/// The factory exists because the front-end templates are generic over T (EntityMenu&lt;T&gt;,
/// MapEntity&lt;T&gt;, EntityViewModel&lt;T&gt;) and so cannot name CustomerValidator directly. It
/// deliberately mirrors StoreFactory.Create&lt;T&gt;().
/// </remarks>
public static class ValidatorTemplate
{
    /// <summary>Source of <c>Validation/IValidator.cs</c>.</summary>
    public static string ValidatorInterface(string rootNamespace) => $$"""
namespace {{rootNamespace}}.Validation;

/// <summary>Validates one entity against the whole picture: the record, the operation, the stored
/// version, other records, and the acting user.</summary>
public interface IValidator<T>
{
    /// <summary>Every rule this operation breaks. An outcome with no errors means valid.</summary>
    ValidationOutcome Validate(ValidationContext<T> context);
}
""";

    /// <summary>Source of <c>Validation/IEntityLookup.cs</c>.</summary>
    public static string EntityLookupInterface(string rootNamespace) => $$"""
namespace {{rootNamespace}}.Validation;

/// <summary>Existence and reference counts a validator needs. Injected so a validator can be
/// unit-tested with a fake and no store on disk.</summary>
public interface IEntityLookup
{
    /// <summary>True when a record of this type with this Id exists.</summary>
    bool Exists<TEntity>(int id) where TEntity : class, new();

    /// <summary>How many records of this type carry this foreign key value.</summary>
    int CountReferencing<TEntity>(string foreignKeyProperty, int id)
        where TEntity : class, new();

    /// <summary>Whether any record of this type OTHER than <paramref name="exceptId"/> holds
    /// this value for this property.</summary>
    /// <remarks>
    /// The exception is what lets an Update save an unchanged record: without it every record
    /// would be a duplicate of itself the second time it was saved.
    /// </remarks>
    bool AnyOtherWith<TEntity>(string propertyName, object? value, int exceptId)
        where TEntity : class, new();

    /// <summary>Whether any record of this type OTHER than <paramref name="exceptId"/> holds
    /// all of these values for these properties together.</summary>
    /// <remarks>
    /// Has a body so a lookup written before it existed still compiles; such a lookup finds no
    /// duplicate, as it always did.
    /// </remarks>
    bool AnyOtherWithAll<TEntity>(string[] propertyNames, object?[] values, int exceptId)
        where TEntity : class, new() => false;
}
""";

    /// <summary>Source of <c>Validation/StoreEntityLookup.cs</c>.</summary>
    public static string StoreEntityLookup(string rootNamespace) => $$"""
using System;
using System.Reflection;
using {{rootNamespace}}.Data;

namespace {{rootNamespace}}.Validation;

/// <summary>The real <see cref="IEntityLookup"/>: reads through the configured store.</summary>
public sealed class StoreEntityLookup : IEntityLookup
{
    /// <inheritdoc />
    public bool Exists<TEntity>(int id) where TEntity : class, new()
    {
        foreach (var item in StoreFactory.Create<TEntity>().GetAll())
            if (IdOf(item) == id)
                return true;

        return false;
    }

    /// <inheritdoc />
    public int CountReferencing<TEntity>(string foreignKeyProperty, int id) where TEntity : class, new()
    {
        var property = typeof(TEntity).GetProperty(foreignKeyProperty,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

        // A name that is not there counts nothing rather than throwing. The name came from
        // ForeignKeys at generation time; if a rename ever leaves the two disagreeing, a quiet
        // zero leaves the delete behaving as it did before this phase, where a reflection
        // exception would refuse every delete in the app. It also skips a full-table scan for a
        // property that was never going to match on this large a store.
        if (property is null)
            return 0;

        var count = 0;
        foreach (var item in StoreFactory.Create<TEntity>().GetAll())
            if (property.GetValue(item) is int value && value == id)
                count++;

        return count;
    }

    /// <inheritdoc />
    public bool AnyOtherWith<TEntity>(string propertyName, object? value, int exceptId)
        where TEntity : class, new()
    {
        var property = typeof(TEntity).GetProperty(propertyName,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

        // A name that is not there finds nothing rather than throwing, for the reason
        // CountReferencing gives: the name came from the model at generation time, and a rename
        // that leaves the two disagreeing must leave the delete and the save behaving as they
        // did before this phase.
        if (property is null)
            return false;

        foreach (var item in StoreFactory.Create<TEntity>().GetAll())
        {
            if (IdOf(item) == exceptId)
                continue;

            if (Equals(property.GetValue(item), value))
                return true;
        }

        return false;
    }

    /// <inheritdoc />
    public bool AnyOtherWithAll<TEntity>(string[] propertyNames, object?[] values, int exceptId)
        where TEntity : class, new()
    {
        var properties = new PropertyInfo?[propertyNames.Length];

        for (var i = 0; i < propertyNames.Length; i++)
        {
            properties[i] = typeof(TEntity).GetProperty(propertyNames[i],
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

            // As AnyOtherWith: a name that is not there finds nothing.
            if (properties[i] is null)
                return false;
        }

        foreach (var item in StoreFactory.Create<TEntity>().GetAll())
        {
            if (IdOf(item) == exceptId)
                continue;

            var same = true;
            for (var i = 0; i < properties.Length && same; i++)
                same = Equals(properties[i]!.GetValue(item), values[i]);

            if (same)
                return true;
        }

        return false;
    }

    private static int IdOf<TEntity>(TEntity item)
    {
        var property = typeof(TEntity).GetProperty("Id",
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        return (int)(property?.GetValue(item) ?? 0);
    }
}
""";

    /// <summary>Source of <c>Validation/ValidatorFactory.cs</c> for <paramref name="entityNames"/>.</summary>
    public static string Factory(string rootNamespace, IReadOnlyList<string> entityNames)
    {
        var arms = string.Join("\n", entityNames.Select(name => $$"""
        if (typeof(T) == typeof({{name}}))
            return (IValidator<T>)(object)new {{name}}Validator();
"""));

        if (arms.Length == 0)
            arms = "        // This app declares no entities.";

        return $$"""
using System;
using System.Collections.Generic;
using {{rootNamespace}}.Models;

namespace {{rootNamespace}}.Validation;

/// <summary>Resolves the validator for an entity type. Mirrors StoreFactory.Create&lt;T&gt;().</summary>
public static class ValidatorFactory
{
    /// <summary>The validator for entity type <typeparamref name="T"/>, or a no-op validator when
    /// this app generated none for it.</summary>
    public static IValidator<T> Create<T>() where T : class, new()
    {
{{arms}}

        return new NullValidator<T>();
    }
}

/// <summary>Validates nothing. Repository&lt;T&gt; is generic, so an unmapped T must degrade to
/// "no rules" rather than throw.</summary>
internal sealed class NullValidator<T> : IValidator<T>
{
    /// <inheritdoc />
    public ValidationOutcome Validate(ValidationContext<T> context) => ValidationOutcome.Valid;
}
""";
    }

    /// <summary>Rule name recorded by DomainModelMapper for a required field.</summary>
    private const string RequiredRule = "required";

    /// <summary>Rule name recorded by DomainModelMapper for a length bound.</summary>
    private const string MaxLengthRule = "maxlength";

    private const string MinValueRule = "minvalue";
    private const string MaxValueRule = "maxvalue";
    private const string ScaleRule = "scale";
    private const string MinDateRule = "mindate";
    private const string DateOnlyRule = "dateonly";
    private const string AllowedValuesRule = "allowedvalues";
    private const string PatternRule = "pattern";

    /// <summary>
    /// Every (property type, rule name) pair <see cref="Checks"/> knows how to emit. Inference is
    /// tested against this, so a rule kind recorded with no emitter fails a test rather than
    /// vanishing into a generated validator that reports success over a check that is not there.
    /// </summary>
    /// <remarks>
    /// Pairs rather than bare names, because <see cref="Checks"/> emits every rule inside a guard
    /// on the property's TYPE: a name alone cannot say whether a rule will produce anything. A
    /// list of the seven names would call a <c>scale</c> rule on an int emittable, and a
    /// <c>required</c> rule on an int emittable, and both emit nothing at all. The type strings
    /// are the five the generator emits, compared as <see cref="Checks"/> compares them — Ordinal,
    /// against <see cref="PropertyDefinition.Type"/>.
    /// <para>
    /// <c>required</c> pairs with <c>string</c> and <c>DateTime</c> only: a blank string and a
    /// date left at <c>default</c> (0001-01-01) are both plainly "not filled in". A non-nullable
    /// <c>int</c> cannot be null and <c>0</c> is a legitimate value, so there is nothing for a
    /// required check to assert.
    /// </para>
    /// </remarks>
    public static IReadOnlyCollection<(string Type, string Rule)> EmittableRules { get; } =
    [
        ("string", RequiredRule), ("string", MaxLengthRule),
        ("string", AllowedValuesRule), ("string", PatternRule),
        ("int", MinValueRule), ("int", MaxValueRule),
        ("decimal", MinValueRule), ("decimal", MaxValueRule), ("decimal", ScaleRule),
        ("DateTime", MinDateRule), ("DateTime", DateOnlyRule), ("DateTime", RequiredRule)
    ];

    /// <summary>
    /// Whether <see cref="Checks"/> emits anything for a <paramref name="ruleName"/> rule sitting
    /// on a property of type <paramref name="propertyType"/>.
    /// </summary>
    public static bool CanEmit(string propertyType, string ruleName)
        => EmittableRules.Any(pair =>
            string.Equals(pair.Type, DomainModelMapper.BaseType(propertyType), StringComparison.Ordinal)
            && string.Equals(pair.Rule, ruleName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Rule name recorded by DomainModelMapper for a uniqueness constraint.</summary>
    private const string UniqueRule = "unique";

    /// <summary>
    /// Every (property type, rule name) pair the ENTITY stage knows how to emit.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="EmittableRules"/>, which is the Field stage's register and is
    /// derived from what <see cref="Checks"/> emits. Adding an entity-stage rule to that list
    /// would claim <c>Checks</c> emits something for it, which it does not — and the guard test
    /// that reads it would then pass over a rule with no emitter at all.
    /// <para>
    /// A bool is excluded deliberately: two records with the same true is not a collision, it is
    /// a boolean.
    /// </para>
    /// </remarks>
    public static IReadOnlyCollection<(string Type, string Rule)> EntityStageRules { get; } =
    [
        ("string", UniqueRule), ("int", UniqueRule),
        ("decimal", UniqueRule), ("DateTime", UniqueRule)
    ];

    /// <summary>Whether the Entity stage emits anything for a <paramref name="ruleName"/> rule on
    /// a property of type <paramref name="propertyType"/>.</summary>
    public static bool CanEmitEntityRule(string propertyType, string ruleName)
        => EntityStageRules.Any(pair =>
            string.Equals(pair.Type, DomainModelMapper.BaseType(propertyType), StringComparison.Ordinal)
            && string.Equals(pair.Rule, ruleName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether <paramref name="key"/> must be set: as the source declared its column
    /// when it declared one (NOT NULL: a link the database never let be empty, which the app must
    /// not let be 0; nullable: a payment not yet approved, which a transaction's rule must not
    /// refuse), else <paramref name="byKind"/>, the rule for the kind of class.</summary>
    private static bool IsKeyRequired(ClassDefinition definition, string key, bool byKind)
        => definition.Properties
               .FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.Ordinal))
               ?.Facts?.IsNullable is { } nullable
            ? !nullable
            : byKind;

    /// <summary>
    /// Whether <paramref name="property"/> carries the required rule DomainModelMapper recorded.
    /// </summary>
    /// <remarks>
    /// The one predicate both this validator's generated check and
    /// <see cref="Screens.RequiredFieldsTemplate"/>'s emitted map call, so the asterisk and the
    /// validator read a single scan rather than two independent copies that merely happen to
    /// agree today.
    /// </remarks>
    internal static bool IsRequired(PropertyDefinition property)
        => property.Rules.Any(r => string.Equals(r.Name, RequiredRule, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Source of <c>Validation/&lt;Model&gt;Validator.Generated.cs</c>: the inferred rules, plus the
    /// call to the hand-written hook. Regenerated on every build, so nothing here may be edited.
    /// </summary>
    /// <remarks>
    /// Rules are read from the Rules/Attributes that DomainModelMapper.AddValidation already
    /// recorded, never re-inferred, so a model's attributes and its validator cannot disagree.
    /// Each property's checks sit in their own try/catch: it scopes any locals the checks declare,
    /// and it keeps one throwing rule from aborting the rest — the same best-effort stance
    /// ValidationEngine.EmitSection takes.
    /// </remarks>
    public static string Generated(
        string rootNamespace, ClassDefinition definition, IReadOnlyList<string> foreignKeyTargets,
        bool referencesRequired,
        IReadOnlyList<(string Entity, string Property)>? referencedBy = null,
        IReadOnlyList<IValidationRule>? businessRules = null,
        IReadOnlyList<IValidationRule>? workflowRules = null)
        => GeneratedForLinks(
            rootNamespace, definition,
            [.. foreignKeyTargets.Select(t => new ForeignKeys.Link(t + "Id", t, t))],
            referencesRequired, referencedBy, businessRules, workflowRules);

    /// <inheritdoc cref="Generated(string, ClassDefinition, IReadOnlyList{string}, bool, IReadOnlyList{ValueTuple{string, string}}?, IReadOnlyList{IValidationRule}?, IReadOnlyList{IValidationRule}?)"/>
    /// <param name="foreignKeys">
    /// Every key the class holds (<see cref="ForeignKeys.LinksOf"/>), a role's as well as one
    /// spelled for its target: a payment's <c>ApprovedById</c> must name a real member of staff
    /// as surely as its <c>CustomerId</c> names a real customer.
    /// </param>
    /// <param name="referencesRequired">
    /// Whether every key must be set - true for a transaction or a document line. A key whose
    /// column the source declared NOT NULL is required whatever the class is, and one it declared
    /// nullable is not.
    /// </param>
    public static string GeneratedForLinks(
        string rootNamespace, ClassDefinition definition, IReadOnlyList<ForeignKeys.Link> foreignKeys,
        bool referencesRequired,
        IReadOnlyList<(string Entity, string Property)>? referencedBy = null,
        IReadOnlyList<IValidationRule>? businessRules = null,
        IReadOnlyList<IValidationRule>? workflowRules = null)
    {
        referencedBy ??= Array.Empty<(string Entity, string Property)>();
        businessRules ??= Array.Empty<IValidationRule>();
        workflowRules ??= Array.Empty<IValidationRule>();

        var blocks = new List<string>();

        foreach (var property in definition.Properties)
            if (Checks(property) is { Count: > 0 } checks)
                blocks.Add(Block(checks));

        if (BlankRecordCheck(definition) is { } blank)
            blocks.Add(Block(blank));

        var body = blocks.Count == 0
            ? "        // This model declares no inferred rules."
            : string.Join("\n\n", blocks);

        // Reads context.Lookup rather than a constructor-injected field: a static stage method
        // has no instance to hold one, and the context is exactly what Repository<T> supplies it
        // through at the call site. One Block() PER target, never one shared block for the whole
        // stage: Block's try/catch is silent, so a single throwing lookup must not be able to
        // skip the checks for every OTHER foreign key on this entity.
        var entityBlocks = new List<string>();

        // Uniqueness checks come BEFORE the foreign-key blocks below, and each gets its own
        // Block() for the identical reason the foreign-key loop does: Block's try/catch is
        // silent, so one throwing uniqueness check must not be able to skip the checks for every
        // OTHER property -- or every foreign key -- on this same entity.
        foreach (var property in definition.Properties)
        {
            if (!property.Rules.Any(r =>
                    string.Equals(r.Name, UniqueRule, StringComparison.OrdinalIgnoreCase)))
                continue;

            if (!CanEmitEntityRule(property.Type, UniqueRule))
                continue;

            // A blank is never a collision, and for a number or a date the generated model's
            // blank IS its default: the seed file writes a blank cell as nothing, so every blank
            // row loads as 0 or 0001-01-01. Counting that as a value refuses the second blank row
            // against the first, in a column whose scan found no two values alike.
            var guard = property.Type == "string"
                ? $"if (!string.IsNullOrWhiteSpace(item.{property.Name}) && "
                : $"if (item.{property.Name} != default && ";

            var uniqueChecks = new List<string>
            {
                $"{guard}context.Lookup.AnyOtherWith<{definition.Name}>(\"{property.Name}\", item.{property.Name}, item.Id))",
                $"    errors.Add(new ValidationError(\"{property.Name}\", \"Another {definition.Name} already has this {property.Name}.\"));",
            };

            entityBlocks.Add(Block(uniqueChecks));
        }

        // A key over several columns: no two records share the whole combination, though each
        // value alone may repeat. A blank text or a missing value is no collision, as above.
        foreach (var group in definition.UniqueTogether)
        {
            var members = group
                .Select(name => definition.Properties.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal)))
                .ToList();

            if (members.Count < 2 || members.Any(p => p is null))
                continue;

            var guards = members
                .Select(p => p!.Type == "string" ? $"!string.IsNullOrWhiteSpace(item.{p.Name})"
                    : DomainModelMapper.IsNullable(p.Type) ? $"item.{p.Name} != null"
                    : null)
                .OfType<string>()
                .Select(g => g + " && ");

            var names = string.Join(", ", members.Select(p => $"\"{p!.Name}\""));
            var values = string.Join(", ", members.Select(p => $"item.{p!.Name}"));
            var said = string.Join(" and ", members.Select(p => p!.Name));

            entityBlocks.Add(Block(
            [
                $"if ({string.Concat(guards)}context.Lookup.AnyOtherWithAll<{definition.Name}>(new[] {{ {names} }}, new object[] {{ {values} }}, item.Id))",
                $"    errors.Add(new ValidationError(null, \"Another {definition.Name} already has this {said}.\"));",
            ]));
        }

        foreach (var link in foreignKeys)
        {
            var (key, navigation, target) = (link.Property, link.Navigation, link.Target);
            var checks = new List<string>();

            if (IsKeyRequired(definition, key, referencesRequired))
            {
                checks.Add($"if (item.{key} == 0)");
                checks.Add($"    errors.Add(new ValidationError(\"{key}\", \"{navigation} is required.\"));");
                checks.Add($"else if (!context.Lookup.Exists<{target}>(item.{key}))");
                checks.Add($"    errors.Add(new ValidationError(\"{key}\", \"{key} does not refer to a known {target}.\"));");
            }
            else
            {
                checks.Add($"if (item.{key} != 0 && !context.Lookup.Exists<{target}>(item.{key}))");
                checks.Add($"    errors.Add(new ValidationError(\"{key}\", \"{key} does not refer to a known {target}.\"));");
            }

            entityBlocks.Add(Block(checks));
        }

        // The delete-refusal check comes LAST and is its own thing: one Op == Delete guard,
        // hoisted once, with one Block() PER referencing entity nested inside it -- never one flat
        // unprotected block covering every entity. A throw from CountReferencing<Invoice> must not
        // silently cancel the refusal check for a later entity like OrderLine in the same delete.
        if (referencedBy.Count > 0)
        {
            var deleteChecks = new List<string>
            {
                "if (context.Op == ValidationOperation.Delete)",
                "{",
            };

            foreach (var (entity, property) in referencedBy)
            {
                var checks = new List<string>
                {
                    $"var referencing{entity} = context.Lookup.CountReferencing<{entity}>(\"{property}\", item.Id);",
                    $"if (referencing{entity} > 0)",
                    $"    errors.Add(new ValidationError(null, $\"This {definition.Name} cannot be deleted — {{referencing{entity}}} {entity} record(s) refer to it.\"));",
                };
                deleteChecks.Add(Block(checks));
            }

            deleteChecks.Add("}");
            entityBlocks.Add(string.Join("\n", deleteChecks));
        }

        var entityStage = entityBlocks.Count == 0
            ? string.Empty
            : $$"""


    /// <summary>What cannot be judged from the record in hand: whether the records it names
    /// exist. Runs only after Field has passed, so a lookup never runs over a record whose own
    /// fields were wrong.</summary>
    private static void Entity(ValidationContext<{{definition.Name}}> context, List<ValidationError> errors)
    {
        var item = context.Item;
        if (item is null)
            return;

{{string.Join("\n\n", entityBlocks)}}
    }
""";

        var stageList = entityBlocks.Count == 0
            ? "        Security,\n        Field,"
            : "        Security,\n        Field,\n        Entity,";

        // Business runs last: a rule stated across more than one field, hand-typed via
        // `add business validation` or accepted from a Cross-Field/Calculation proposal, should
        // trust that Entity has already passed. Emit(ValidationEmitContext) is the OLDER
        // generate-validator command's shape — a literal `this.Property` and a literal local
        // named `errors` of type List<string> — so this stage renames its OWN List<ValidationError>
        // parameter to `pipelineErrors`, giving `errors` back to the rules unchanged, and rewrites
        // `this.` to `item.` on the accumulated text: a static stage method has no `this`.
        //
        // Each rule gets its OWN StringBuilder/ValidationEmitContext and its OWN try/catch, exactly
        // like every sibling stage's entityBlocks: ComparisonRule/EitherOrRule/SameAsRule/
        // ArithmeticRule/RequiredWhenRule all declare locals (__l, __r, __a, __b, __t, __c, ...) at
        // the top level of whatever scope Emit runs in, with no braces of their own. Two rules of
        // the same kind sharing one flat scope would redeclare the same local twice -- CS0128 -- so
        // collecting every rule into a single shared StringBuilder (as this used to) compiles only
        // by accident, for exactly as long as no generated app carries more than one business rule.
        var businessBlocks = new List<string>();

        foreach (var rule in businessRules)
        {
            var ruleSource = new StringBuilder();
            var ruleCtx = new ValidationEmitContext(ruleSource, definition.Properties);
            rule.Emit(ruleCtx);

            var ruleText = ruleSource.ToString();
            if (ruleText.Length == 0)
                continue;

            businessBlocks.Add(WrapBusinessRule(ruleText));
        }

        var businessBody = string.Join("\n\n", businessBlocks).Replace("this.", "item.");

        var businessStage = businessBody.Length == 0
            ? string.Empty
            : $$"""


    /// <summary>What no single property or foreign key can judge: a rule spanning more than one
    /// field, either typed by hand or accepted from a proposal the data supported. Runs last,
    /// after Entity has already passed.</summary>
    private static void Business(ValidationContext<{{definition.Name}}> context, List<ValidationError> pipelineErrors)
    {
        var item = context.Item;
        if (item is null)
            return;

        var errors = new List<string>();

{{businessBody}}
        foreach (var m in errors)
            pipelineErrors.Add(new ValidationError(null, m));
    }
""";

        if (businessBody.Length > 0)
            stageList += "\n        Business,";

        // Workflow runs last: a status transition should trust every other stage, including
        // hand-stated and inferred business rules, has already passed. Unlike Business, its rule
        // needs the FULL context -- both Item and Stored -- since a transition check compares two
        // records, not one. Each rule still gets its own StringBuilder/ValidationEmitContext and
        // its own try/catch, same CS0128 lesson as Business.
        var workflowBlocks = new List<string>();

        foreach (var rule in workflowRules)
        {
            var ruleSource = new StringBuilder();
            var ruleCtx = new ValidationEmitContext(ruleSource, definition.Properties);
            rule.Emit(ruleCtx);

            var ruleText = ruleSource.ToString();
            if (ruleText.Length == 0)
                continue;

            workflowBlocks.Add(WrapBusinessRule(ruleText));
        }

        var workflowBody = string.Join("\n\n", workflowBlocks);

        var workflowStage = workflowBody.Length == 0
            ? string.Empty
            : $$"""


    /// <summary>A status column's transitions: forward-only through a stated order, and no
    /// move away from a value marked final. Runs last, after Business has already passed.</summary>
    private static void Workflow(ValidationContext<{{definition.Name}}> context, List<ValidationError> pipelineErrors)
    {
        var item = context.Item;
        var stored = context.Stored;
        if (item is null)
            return;

        var errors = new List<string>();

{{workflowBody}}
        foreach (var m in errors)
            pipelineErrors.Add(new ValidationError(null, m));
    }
""";

        if (workflowBody.Length > 0)
            stageList += "\n        Workflow,";

        return $$"""
using System;
using System.Collections.Generic;
using {{rootNamespace}}.Models;

namespace {{rootNamespace}}.Validation;

/// <summary>Inferred rules for {{definition.Name}}. REGENERATED — edit
/// {{definition.Name}}Validator.Custom.cs instead.</summary>
/// <remarks>
/// No field, no constructor: every stage is a static method, and the one thing a stage used to
/// reach through an injected field — the entity lookup — now arrives on the context each call
/// carries, so there is nothing left for an instance to hold.
/// </remarks>
public sealed partial class {{definition.Name}}Validator : IValidator<{{definition.Name}}>
{
    /// <summary>Security first, then the inferred field rules, then -- only when this model
    /// declares a foreign key -- Entity. Security exists because of the operation rather than
    /// the data, and Field always owns the null guard and the hand-written hook, whether or not
    /// this model has any inferred rule at all; Entity is conditional on there being a lookup to
    /// run.</summary>
    private static readonly ValidationPipeline.Stage<{{definition.Name}}>[] Stages =
    [
{{stageList}}
    ];

    /// <inheritdoc />
    public ValidationOutcome Validate(ValidationContext<{{definition.Name}}> context)
        => ValidationPipeline.Run(Stages, context);

    /// <summary>Refuses an operation this user may not perform, before any field is examined —
    /// so an unauthorised caller is never told which fields were wrong.</summary>
    private static void Security(ValidationContext<{{definition.Name}}> context, List<ValidationError> errors)
    {
        if (!Permissions.Allows(context.Op, "{{definition.Name}}", context.UserRole))
            errors.Add(new ValidationError(null, Permissions.Refusal(context.Op, "{{definition.Name}}")));
    }

    /// <summary>The inferred per-property rules and the hand-written hook — in that order, after
    /// Security has already let the caller through. A foreign key is no longer checked here; see
    /// Entity.</summary>
    private static void Field(ValidationContext<{{definition.Name}}> context, List<ValidationError> errors)
    {
        var item = context.Item;
        if (item is null)
        {
            errors.Add(new ValidationError(null, "{{definition.Name}} is null."));
            return;
        }

{{body}}

        ValidateCustom(item, errors);
    }
{{entityStage}}{{businessStage}}{{workflowStage}}
    /// <summary>Hand-written rules, implemented in {{definition.Name}}Validator.Custom.cs.</summary>
    private static partial void ValidateCustom({{definition.Name}} item, List<ValidationError> errors);
}
""";
    }

    /// <summary>Source of the write-once <c>Validation/&lt;Model&gt;Validator.Custom.cs</c>.</summary>
    public static string CustomStub(string rootNamespace, string className) => $$"""
using System.Collections.Generic;
using {{rootNamespace}}.Models;

namespace {{rootNamespace}}.Validation;

/// <summary>Hand-written rules for {{className}}.</summary>
public sealed partial class {{className}}Validator
{
    /// <summary>Add rules the generator cannot infer — cross-field checks, business rules.
    /// Regenerating the app never overwrites this file.</summary>
    private static partial void ValidateCustom({{className}} item, List<ValidationError> errors)
    {
    }
}
""";

    /// <summary>The doc comment <see cref="CustomStub"/> puts above the hook, one entry per line.</summary>
    public static IReadOnlyList<string> CustomHookDocLines { get; } =
    [
        "/// <summary>Add rules the generator cannot infer \u2014 cross-field checks, business rules.",
        "/// Regenerating the app never overwrites this file.</summary>",
    ];

    /// <summary>The declaration an outdated stub has to be changed to, for
    /// <paramref name="className"/>.</summary>
    public static string CustomHookDeclaration(string className)
        => $"private static partial void ValidateCustom({className} item, List<ValidationError> errors)";

    /// <summary>
    /// Whether <paramref name="source"/> — an already-written <c>Validator.Custom.cs</c> — still
    /// declares its hand-written hook in the shape emitted before the validation pipeline.
    /// </summary>
    /// <remarks>
    /// The pipeline changed the hook from an instance <c>partial void ValidateCustom(T item,
    /// List&lt;string&gt; errors)</c> to <c>private static partial void ValidateCustom(T item,
    /// List&lt;ValidationError&gt; errors)</c>. The <c>.Custom.cs</c> half is written once and
    /// never overwritten, so a folder generated by an earlier version of this tool keeps the old
    /// declaration beside a freshly regenerated <c>.Generated.cs</c> and the pair cannot compile:
    /// CS0759 on the implementing declaration, CS8795 on the defining one. An UNTOUCHED empty stub
    /// breaks it too, which is why this asks about the SIGNATURE and never about the body.
    /// <para>
    /// Deliberately a report and NOT a rewrite. Changing the declaration in place would leave a
    /// hand-written body that calls <c>errors.Add("a sentence")</c> failing CS1503 instead — a file
    /// the tool half-migrated, whose remaining error no longer names the thing that moved. An
    /// honest sentence naming the file and the replacement line is the better outcome, and it is
    /// the user's own two lines to change.
    /// </para>
    /// <para>
    /// Conservative by construction: only a single-line declaration is recognised, which is the
    /// only shape any version of <see cref="CustomStub"/> has ever emitted, and anything
    /// unrecognised is reported as current. A stub falsely accused would send someone editing a
    /// file that was already right; a stub missed still produces the compiler's own message.
    /// </para>
    /// </remarks>
    public static bool HasOutdatedCustomHook(string source)
    {
        var declaration = Regex.Match(
            source, @"^[^\r\n]*\bvoid\s+ValidateCustom\s*\([^)\r\n]*\)", RegexOptions.Multiline);

        if (!declaration.Success)
            return false;

        return !Regex.IsMatch(declaration.Value, @"\bstatic\b")
            || !Regex.IsMatch(declaration.Value, @"List\s*<\s*ValidationError\s*>");
    }

    /// <summary>
    /// <see cref="HasOutdatedCustomHook(string)"/> for a file on disk. Best-effort in the same
    /// spirit as <see cref="ReconcileCustomStubNamespace"/>: a stub that cannot be read is
    /// reported as current, because a scaffold must not fail over a warning it could not compose.
    /// </summary>
    public static bool HasOutdatedCustomHookAt(string path)
    {
        try
        {
            return File.Exists(path) && HasOutdatedCustomHook(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The sentence that reports one such stub: the file, and the line to put in it.
    /// </summary>
    /// <remarks>
    /// It says "the shape emitted before the validation pipeline" rather than quoting the old
    /// declaration back, because <see cref="HasOutdatedCustomHook(string)"/> recognises anything
    /// that is not the CURRENT shape — quoting a specific previous one would be a claim it did
    /// not check.
    /// </remarks>
    public static string OutdatedCustomHookReport(string file, string className)
        => $"{file} declares ValidateCustom in the shape emitted before the validation pipeline; "
         + $"change it to '{CustomHookDeclaration(className)}' and have each of its rules add a "
         + "ValidationError rather than a string";

    /// <summary>
    /// Repoints an already-written <c>Validator.Custom.cs</c> stub's <c>namespace</c> declaration
    /// and any <c>using</c> line rooted at the app's own (old) namespace, at
    /// <paramref name="rootNamespace"/>. Best-effort and idempotent, in the same spirit as
    /// <see cref="WpfProjectFixup.ReconcileNamespace"/>.
    /// </summary>
    /// <remarks>
    /// This is the fourth reconciliation point: <see cref="CustomStub"/> is written once and never
    /// overwritten (the user's own hand-written rules live in its body, below the header), so a
    /// re-scaffold under a changed prefix would otherwise leave it declaring — and importing from —
    /// a namespace no generated file declares any more. Only the header moves; the body is never
    /// touched.
    /// <para>
    /// Matches the SHAPE, never a remembered previous value: the file's own current
    /// <c>namespace …Validation;</c> (or <c>namespace …Validation { … }</c>) line names the old
    /// root, and only <c>using</c> lines rooted there are rewritten. A user's unrelated addition —
    /// <c>using System.Text.RegularExpressions;</c>, or a reference into their own library — never
    /// starts with the old root and so is left alone.
    /// </para>
    /// <para>
    /// Both namespace forms: a file-scoped declaration is what every template here emits, but a
    /// user may have reformatted their stub to the block form since it was written, and this must
    /// not silently no-op on it — see <see cref="WpfProjectFixup.ReconcileNamespace"/>, which
    /// handles the same two shapes for the same reason. The namespace regexes below replace only
    /// <c>namespace X.Validation</c>, never the terminator that follows it, so whichever of
    /// <c>;</c> or <c>{</c> the file already has is left exactly as it was.
    /// </para>
    /// </remarks>
    public static void ReconcileCustomStubNamespace(string path, string rootNamespace)
    {
        try
        {
            if (!File.Exists(path))
                return;

            var original = File.ReadAllText(path);

            var declaration = Regex.Match(
                original, @"^namespace\s+([^;{\s]+)\.Validation\b", RegexOptions.Multiline);
            if (!declaration.Success)
                return;

            var oldRoot = declaration.Groups[1].Value;

            var updated = Regex.Replace(
                original,
                $@"^using\s+{Regex.Escape(oldRoot)}\.",
                $"using {rootNamespace}.",
                RegexOptions.Multiline);

            updated = Regex.Replace(
                updated,
                $@"^namespace\s+{Regex.Escape(oldRoot)}\.Validation\b",
                $"namespace {rootNamespace}.Validation",
                RegexOptions.Multiline);

            if (!string.Equals(original, updated, StringComparison.Ordinal))
                File.WriteAllText(path, updated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leave it; the build error that follows is clearer than a crash in the scaffolder.
        }
    }

    /// <summary>Wraps one property's (or one relationship's) checks in its own try/catch.</summary>
    private static string Block(IReadOnlyList<string> checks)
    {
        var indented = string.Join("\n", checks.Select(line => "            " + line));
        return "        try\n        {\n" + indented + "\n        }\n        catch (Exception) { }";
    }

    /// <summary>Wraps one business rule's ALREADY-INDENTED <see cref="ValidationEmitContext.Line"/>
    /// output in its own try/catch, exactly as <see cref="Block"/> does for one property or
    /// relationship.</summary>
    /// <remarks>
    /// Deliberately not <see cref="Block"/> itself: <see cref="Block"/> re-indents each raw,
    /// unindented check line by 12 spaces, which is right for <c>entityBlocks</c>'s callers but
    /// would double-indent text <see cref="ValidationEmitContext.Line"/> has already indented by
    /// 12 spaces itself.
    /// </remarks>
    private static string WrapBusinessRule(string emittedLines)
    {
        if (emittedLines.Length == 0)
            return string.Empty;

        return "        try\n        {\n" + emittedLines.TrimEnd('\n') + "\n        }\n        catch (Exception) { }";
    }

    /// <summary>The fields the app stamps itself, which say nothing about whether the user
    /// filled the record in. The same list <c>ValidationPipeline.IsBlank</c> skips.</summary>
    private static readonly HashSet<string> StampedFields =
        new(StringComparer.OrdinalIgnoreCase) { "Id", "CreatedOn", "ModifiedOn", "CreatedBy", "ModifiedBy" };

    /// <summary>The five types <c>ValidationPipeline.IsBlank</c> judges a record by.</summary>
    private static readonly HashSet<string> ScalarTypes =
        new(StringComparer.Ordinal) { "string", "int", "decimal", "bool", "DateTime" };

    /// <summary>
    /// A check that refuses a record with nothing filled in, or null when the class has fewer
    /// than two fields a user fills in, or none that is text or a date.
    /// </summary>
    /// <remarks>
    /// New then Save stored an all-empty record in every generated app, its dates 0001-01-01. This
    /// makes no single field stricter — a discovered domain must not become stricter than the user
    /// described it, so a record with ANY one value still saves — and it never refuses a delete.
    /// With one field, "fill in at least one" would be that field made required, so it is left
    /// alone; so is a class of numbers and flags, where all zeros can be a real record.
    /// The test itself lives in <c>ValidationPipeline.IsBlank</c>, which every validator shares.
    /// </remarks>
    private static List<string>? BlankRecordCheck(ClassDefinition definition)
    {
        var fields = definition.Properties
            .Where(p => !StampedFields.Contains(p.Name)
                        && ScalarTypes.Contains(DomainModelMapper.BaseType(p.Type)))
            .ToList();

        if (fields.Count < 2
            || !fields.Any(p => DomainModelMapper.BaseType(p.Type) is "string" or "DateTime"))
            return null;

        return
        [
            "if (context.Op != ValidationOperation.Delete && ValidationPipeline.IsBlank(item))",
            $"    errors.Add(new ValidationError(null, \"Fill in at least one field before saving this {definition.Name}.\"));",
        ];
    }

    /// <summary>The checks for one property, from the rules DomainModelMapper recorded. A
    /// navigation property and a [Key] Id both yield none.</summary>
    private static List<string> Checks(PropertyDefinition property)
    {
        var checks = new List<string>();
        var name = property.Name;

        // A nullable property ("decimal?") takes its kind's checks, each of which passes a null:
        // a missing value is what the column holds, not a value out of range.
        var type = DomainModelMapper.BaseType(property.Type);
        var nullable = DomainModelMapper.IsNullable(property.Type);

        if (property.Type == "string")
        {
            if (IsRequired(property))
            {
                checks.Add($"if (string.IsNullOrWhiteSpace(item.{name}))");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", \"{name} is required.\"));");
            }

            var max = property.Rules
                .FirstOrDefault(r => string.Equals(r.Name, MaxLengthRule, StringComparison.OrdinalIgnoreCase))
                ?.MaxLength;

            // A bound of int.MaxValue bounds nothing - no string is longer - and the pattern
            // `Length: > 2147483647` is one the compiler refuses outright (CS8518).
            if (max is < int.MaxValue)
            {
                checks.Add($"if (item.{name} is {{ Length: > {max.Value} }})");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", \"{name} must be {max.Value} characters or fewer.\"));");
            }

            if (Rule(property, AllowedValuesRule)?.AllowedValues is { Count: > 0 } allowed)
            {
                var literals = string.Join(", ", allowed.Select(Quoted));
                var listed = string.Join(", ", allowed);

                checks.Add($"if (!string.IsNullOrWhiteSpace(item.{name})");
                checks.Add($"    && System.Array.IndexOf(new[] {{ {literals} }}, item.{name}) < 0)");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", {Quoted($"{name} must be one of: {listed}.")}));");
            }

            if (Rule(property, PatternRule) is { RegexPattern.Length: > 0 } format)
            {
                checks.Add($"if (!string.IsNullOrWhiteSpace(item.{name})");
                checks.Add($"    && !System.Text.RegularExpressions.Regex.IsMatch(item.{name}!, {Quoted(format.RegexPattern!)}))");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", {Quoted($"{name} is not a valid {format.CustomRule ?? "value"}.")}));");
            }

            // Deliberately loose: these exist to match what [EmailAddress]/[Phone] already give the
            // console and WPF front-ends, not to be authoritative format validators.
            if (property.Attributes.Contains("EmailAddress"))
            {
                checks.Add($"if (!string.IsNullOrWhiteSpace(item.{name}))");
                checks.Add("{");
                checks.Add($"    var at = item.{name}!.IndexOf('@');");
                checks.Add($"    if (at <= 0 || at == item.{name}!.Length - 1)");
                checks.Add($"        errors.Add(new ValidationError(\"{name}\", \"{name} is not a valid email address.\"));");
                checks.Add("}");
            }

            if (property.Attributes.Contains("Phone"))
            {
                checks.Add($"if (!string.IsNullOrWhiteSpace(item.{name}))");
                checks.Add("{");
                checks.Add($"    foreach (var character in item.{name}!)");
                checks.Add("    {");
                checks.Add("        if (!char.IsDigit(character) && character != ' ' && character != '+'");
                checks.Add("            && character != '-' && character != '(' && character != ')')");
                checks.Add("        {");
                checks.Add($"            errors.Add(new ValidationError(\"{name}\", \"{name} is not a valid phone number.\"));");
                checks.Add("            break;");
                checks.Add("        }");
                checks.Add("    }");
                checks.Add("}");
            }
        }

        // Lifted comparisons: a null is neither below a minimum nor above a maximum.
        if (type is "int" or "decimal")
        {
            var min = Rule(property, MinValueRule)?.MinValue;

            if (min.HasValue)
            {
                checks.Add($"if (item.{name} < {Literal(min.Value, type)})");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", \"{name} must be {Shown(min.Value)} or more.\"));");
            }

            var max = Rule(property, MaxValueRule)?.MaxValue;

            if (max.HasValue)
            {
                checks.Add($"if (item.{name} > {Literal(max.Value, type)})");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", \"{name} must be {Shown(max.Value)} or less.\"));");
            }
        }

        if (type == "decimal" && Rule(property, ScaleRule)?.Scale is { } places)
        {
            checks.Add(nullable
                ? $"if (item.{name} is decimal scaled && decimal.Round(scaled, {places}) != scaled)"
                : $"if (decimal.Round(item.{name}, {places}) != item.{name})");
            // "0 decimal places or fewer" is what a decimal(18,0) column showed the user, and
            // there is no fewer than none. decimal(P,0) is a common declaration, so that
            // sentence would be the one such a column shows every time it refuses a value.
            checks.Add(places == 0
                ? $"    errors.Add(new ValidationError(\"{name}\", \"{name} must be a whole number.\"));"
                : $"    errors.Add(new ValidationError(\"{name}\", \"{name} must have {places} decimal places or fewer.\"));");
        }

        if (type == "DateTime")
        {
            // A NOT NULL date: blank, the non-nullable model holds 0001-01-01, which the column
            // would store as though it were a real date.
            if (IsRequired(property) && !nullable)
            {
                checks.Add($"if (item.{name} == default(DateTime))");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", \"{name} is required.\"));");
            }

            if (Rule(property, MinDateRule)?.MinDate is { } floor)
            {
                // The default(DateTime) guard is what makes an OPTIONAL date fillable. The
                // generated model types every date column as a non-nullable DateTime, so an
                // untouched field is indistinguishable from 0001-01-01 -- which is below this
                // floor, and would refuse every record the user saved while leaving the field
                // blank. A date the user actually typed and the column cannot store is still
                // refused, which is the rule's whole purpose; a genuine blank is left to the
                // database, which stores it as NULL.
                checks.Add($"if (item.{name} != default(DateTime) && item.{name} < DateTime.Parse(\"{floor}\", System.Globalization.CultureInfo.InvariantCulture))");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", \"{name} must be on or after {floor}.\"));");
            }

            if (Rule(property, DateOnlyRule) is not null)
            {
                checks.Add(nullable
                    ? $"if (item.{name} is DateTime dated && dated.TimeOfDay != TimeSpan.Zero)"
                    : $"if (item.{name}.TimeOfDay != TimeSpan.Zero)");
                checks.Add($"    errors.Add(new ValidationError(\"{name}\", \"{name} must be a date with no time of day.\"));");
            }
        }

        return checks;
    }

    private static PropertyRule? Rule(PropertyDefinition property, string ruleName)
        => property.Rules.FirstOrDefault(
            r => string.Equals(r.Name, ruleName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A decimal literal that compiles against the property's own type. Emitting a bare
    /// <c>255</c> against a decimal is fine, but <c>2.5</c> against one needs the <c>m</c>
    /// suffix or the generated file will not compile.
    /// </summary>
    /// <summary><paramref name="value"/> as the generated message shows it: the same on every machine.</summary>
    /// <remarks>Not the generating machine's culture: generated on a German machine, an English
    /// message read "Price must be 0,01 or more."</remarks>
    private static string Shown(decimal value)
        => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Literal(decimal value, string type)
        => type == "decimal"
            ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m"
            : ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// <paramref name="value"/> as a C# string literal.
    /// </summary>
    /// <remarks>
    /// These values come from the user's own rows and can hold anything — a quote, a backslash, a
    /// newline. An unescaped one is a generated app that does not compile, and the tool would
    /// have reported success writing it.
    /// </remarks>
    internal static string Quoted(string value)
        => "\"" + value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
        + "\"";
}
