# Rename property / method: update the references

Date: 2026-12-02. Status: design; decisions made by me as Rohit asked ("whatever is logical and reasonable").

## Intent

`rename property <Old> to <New> in <Class>` and `rename method <Old> to <New> in <Class>` change only the
declaration today (`ClassPropertyRenameService.RenameProperty`, `ClassMethodEditService.RenameMethod`). The
message says "References elsewhere were not updated", and the handlers then warn about users, stale
validation rules and interface implementers. After almost every real rename the project no longer
compiles, and the user must fix each use by hand.

`rename class` already does this properly (`ClassRenameService`): it compiles the class's project and the
projects that reference it, renames every identifier that *binds* to the type, writes all files as one
all-or-nothing change, and warns about what it cannot bind. This feature gives property and method
rename the same behaviour.

This is item 1 of group 2 in the core command-path review. The product is to be sold, so a rename must
leave a project that compiles, or refuse and change nothing.

## Goals

1. Rename every C# reference that binds to the renamed member, in the member's project and in every
   project whose `.csproj` has a `ProjectReference` to it (its tests), as `rename class` does.
   This includes member access (`order.Total`), object initialisers (`new Order { Total = 1 }`),
   `nameof(Total)`, method calls, method groups, and the generated `<Class>.Validation.cs` partial.
2. **Rename the whole family** (Rohit's choice, 2026-12-02, option A):
   - an interface member and every implementation of it (implicit `public int Area` and explicit
     `int IShape.Area`) in the covered projects;
   - a virtual/abstract member, its overrides, and the base member it overrides, up the chain;
   - starting from any member of the family gives the same result: renaming `Circle.Area` also renames
     `IShape.Area` and `Square.Area`.
   - every overload of a method shares the one name and is renamed together (as today).
3. **Validation rules follow a renamed property.** A rule is saved as the text it was parsed from
   (`ValidationRegistry`, `.codegen/validation-rules.json`). For each rule of the class that names the old
   property, replace the property name in its text (whole word, exact case as stored) and parse the text
   again; store the new rule in the old one's place. The current warning
   ("N validation rule(s) still name ...") is then needed only for a rule whose text does not parse again.
   The generated validator is refreshed afterwards, as the handler already does (`RefreshValidators`).
4. **All or nothing.** Every check runs and every file is read before the first write; a write failure
   puts every file back (`ClassRenameService.Apply` already does this). Undo restores every file changed.
5. **Warn, do not edit**, what cannot be bound, as `rename class` does: a `.razor`, `.cshtml` or `.xaml`
   file, a `.cs` file outside the compiled projects, and a string literal equal to the old name. Also warn
   when a saved JSON data file in the workspace has the old property name as a key: the running app will
   not read that value any more.
6. The success message names what changed:
   `Property 'Total' renamed to 'Amount' in 'Order'. Also renamed in: Invoice (implements ITotal.Total).
   References updated in 3 other files: OrderService.cs, OrderTests.cs, Order.Validation.cs.`
   followed by the warnings of goal 5.

## Non-goals

- Editing `.razor`/`.xaml` markup, strings or data files (warned only; same rule as `rename class`).
- Renaming a positional record's parameter property (`record Rec(int A)`): `rename property` does not find
  it today and still will not. Not a regression; a later item.
- Fields, constants, enum values, events, local variables, parameters: not part of this command.
- A new Roslyn package. Use only `Microsoft.CodeAnalysis.CSharp` 5.3.0, as today.

## Anti-goals (a failure even if it "works")

- A rename that reports success and leaves the project not compiling because a family member or a
  reference was missed in a covered project.
- A partial write: some files renamed, others not, after a refusal or an I/O error.
- Renaming something that only has the same name: a local variable `Total`, another class's `Total`, a
  member of an unrelated interface with the same name.
- Reformatting user files. Change only the identifier spans (`ToFullString`/`TextChange`, never
  `NormalizeWhitespace`).

## Constraints

- Bind, never match text, to decide what to rename (same reason as `ClassRenameService`'s remarks).
- Messages follow the existing style: name members as declared ("item" finds `Item`).
- Existing checks stay: `MemberNames.NotAnIdentifier`, "already exists in", `MemberNames.Taken` — but they
  now run for **every class/interface in the family**, not only the named one. A clash in any of them
  refuses the whole rename, naming the class.
- Refuse when the family reaches a member that is not in the workspace's source, e.g. an override of
  `object.ToString` or an implementation of `IDisposable.Dispose` / `IComparable<T>.CompareTo`:
  "'Dispose' implements IDisposable.Dispose from the framework, so it cannot be renamed." Nothing written.
- The same new name in a different case (`total` -> `Total`) is a valid rename, as today.

## Approaches

1. **Generalise the `rename class` engine** (chosen; Rohit left the how to me). Extract from
   `ClassRenameService` the parts that are not about types — compile the project and its referencing
   projects (`Compile`, `ReferencingProjects`), collect `TextChange`s per file for identifiers that bind
   to a *set of symbols*, apply all-or-nothing (`Apply`), and the "not covered / strings" warnings — into
   a shared internal engine. `rename class` keeps its type-specific parts (constructors, destructors,
   aliases, file moves, `ValidationRegistry.RenameClass`). The member rename builds its symbol set (the
   family) with Roslyn's symbol API (`ExplicitOrImplicitInterfaceImplementations`,
   `FindImplementationForInterfaceMember`, `OverriddenMethod`/`OverriddenProperty`) across the
   compilations, and passes it to the engine.
   *Why:* the code is already tested and handles partial files, test projects, unreadable files and
   put-back on failure; both renames then behave and warn the same way.
2. **Roslyn `Renamer` (Microsoft.CodeAnalysis.Workspaces).** Handles families itself, but adds a package
   and a workspace model, and `rename class` and `rename member` would then work two different ways.
   Rejected.
3. **Text replacement.** Cannot tell `order.Total` from a local `Total`. Rejected.

## Decided

- Family rename (option A) — Rohit.
- Approach 1 — my call, as Rohit handed over the how.
- Rules are renamed by rewriting their stored text and parsing again — my call (rules are stored as text
  already; a rule that fails to parse again is kept unchanged and warned about, never dropped).
- JSON data warning — my call: only a warning, as data migration is outside this command.

## Builder-check answers (my calls, 2026-12-02; Rohit asked me to decide)

1. **Identifiers that do not bind.** In a covered file, an identifier with the old name that has no
   symbol, or binds only to an error type or a candidate (for example `o.Total` in an EF query when the
   EF package is not referenced), is **left unchanged and listed in a warning with file and line**:
   "These uses of 'Total' could not be checked and were not renamed: OrderQueries.cs:14, ...". Refusing
   would block most renames in generated EF or Blazor apps; renaming blind could rename the wrong member.
   An identifier that binds to a *different* symbol is skipped silently, as today. NuGet packages are not
   resolved (non-goal).
2. **Project graph.** Compile **every project in the workspace** (each `.csproj` not under `bin`/`obj`),
   in dependency order, each against the compilations of its `ProjectReference`s (as metadata
   references) plus the framework references. This replaces "one project plus the projects that
   reference it" for member renames, so a base type or interface in another workspace project binds, and
   the family is found across projects. Symbols from different compilations are matched by
   `GetDocumentationCommentId` (with the containing assembly name ignored). A `.cs` file in no project is
   warned about, as today. `rename class` keeps its current scope (not changed by this work).
3. **Overloads.** The symbol set starts with every overload of the name in the named class (the user
   names a method by name, not signature), then adds the real family links of each (interface member,
   implementations, overridden and overriding members), closed transitively. An overload of the same
   name in another class that is not linked is **not** renamed, and is named in a warning ("Save(int) in
   D was not renamed: it is not part of the family"). So the result is the same from any member for a
   property and for a method with one overload; with overloads it can depend on the named class.
4. **Validation rules.**
   (a) The rules of **every class in the family** whose property is renamed follow it, and each of those
   classes' validators is refreshed. The property service returns the list of classes changed, and the
   handler loops over them.
   (b) The property name is matched in the stored rule text **case-insensitively, as a whole word**, but a
   replacement is kept only when the parser reads it as the property: replace one occurrence at a time and
   keep it only if the re-parsed rule's `Properties` then has the new name in that place. At the end the
   re-parsed `Properties` must equal the old list with the old name changed to the new one; otherwise the
   old rule is kept unchanged and named in a warning. A word that only looks like the name (an allowed
   value) is therefore not changed.

## Left to the builder

- The exact shape of the shared engine (names, whether it lives in a new file), as long as `rename class`
  keeps its behaviour and its tests pass unchanged.
- How the family is found across the class's project and the referencing projects (symbols from different
  compilations are matched by `GetDocumentationCommentId`, as `ClassRenameService` matches the type).
- How the JSON data warning finds data files (skip `bin`, `obj`, `.codegen`).
- The order and wording of warnings, within the existing message style.

## Tests the builder must include

Compile-tested (Roslyn), not substring-only, per the project's rule for emitted code:
- property and method rename update uses in another class and in a referencing test project; the result
  compiles;
- interface member renamed from the interface and from an implementer (implicit and explicit
  implementation); abstract/virtual + override chain renamed from the base and from the override;
- a clash in another family member refuses everything, files byte-identical;
- an override of a framework member is refused;
- a local variable and an unrelated class's member of the same name are not touched;
- `nameof`, object initialiser and method group are renamed; a string literal is warned, not changed;
- a validation rule follows the property, and the refreshed validator compiles;
- undo puts every changed file back.
