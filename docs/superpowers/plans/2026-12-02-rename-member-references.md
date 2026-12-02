# Rename Member References Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `rename property` / `rename method` rename every C# reference and the whole member family (interface member, implementations, override chain) across the workspace's projects, all-or-nothing, and validation rules follow a renamed property.

**Architecture:** A new shared engine (`SymbolRename`) compiles every workspace project in dependency order, collects identifier `TextChange`s for a set of symbol ids, and applies them all-or-nothing (the `Apply` moved out of `ClassRenameService`). `MemberFamily` turns "member X of class C" into that symbol set. The two existing rename services use both; the handlers loop the validator refresh and the rule rename over every class the family touched.

**Tech Stack:** C# / .NET 10, Microsoft.CodeAnalysis.CSharp 5.3.0 (no new package), MSTest in `CodeGenerator.Tests`.

**Spec:** `docs/superpowers/specs/2026-12-02-rename-member-references-design.md` (read it with this plan; its "Builder-check answers" section is binding).

## Global Constraints

- No new NuGet package; only `Microsoft.CodeAnalysis.CSharp` 5.3.0.
- Decide what to rename by binding, never by text. Change only identifier spans (`TextChange`), never `NormalizeWhitespace`.
- All checks and all reads before the first write; on a write failure put every file back (`Apply`).
- Name members and classes as declared in messages ("item" finds `Item`).
- `rename class` behaviour and its tests stay unchanged.
- Generated/edited code is proven by Roslyn compile (`Compiler.CompileSources`), not substring only.
- Per-task gate: `dotnet build` + the focused test filter. Full suite only at the end of the branch (CI runs it too).
- Never `taskkill` by image name; never `git stash`.

## Review Focus

1. A member used inside a lambda over an unresolved type (EF-style `db.Orders.Where(o => o.Total > 0)` with no EF reference) — left unchanged and listed with file:line in a warning, never renamed blind, never silently skipped. Test in Task 1.
2. Two classes with the same member name, one unrelated (`Invoice.Total` beside `Order.Total`, no shared interface) — the unrelated one and its uses are untouched. Test in Task 3.
3. A rename whose new name clashes in a *family* class other than the named one — refused, every file byte-identical. Test in Task 3.
4. The workspace has no `.csproj` at all (classes in `Generated/` with no project, the CLI's no-project mode) — the rename still works on the workspace root as one compilation. Test in Task 1.
5. A rule whose text names the property in lower case (`number should not be blank`) and a rule with an allowed value equal to the name — the first follows, the second's value is not changed. Test in Task 5.

---

### Task 1: Shared engine `SymbolRename` (compile the workspace graph, collect, apply)

**Files:**
- Create: `CodeGenerationEngine/Core/SymbolRename.cs`
- Modify: `CodeGenerationEngine/Core/ClassRenameService.cs` (move `Apply` out; call `SymbolRename.Apply`; nothing else changes)
- Test: `CodeGenerator.Tests/Core/SymbolRenameTests.cs`

**Interfaces:**
- Produces:
  - `internal sealed record ProjectCompilation(string Folder, CSharpCompilation Compilation, IReadOnlyList<SyntaxTree> Trees);`
  - `internal sealed record WorkspaceCompilations(IReadOnlyList<ProjectCompilation> Projects, IReadOnlySet<string> CoveredFiles);`
  - `internal static WorkspaceCompilations SymbolRename.CompileWorkspace(string workspaceRoot)` — every `.csproj` under the root (skip `bin`/`obj`), topologically ordered by `ProjectReference`, each compiled with `ClassRenameService.Compile(...)` plus metadata references to its referenced projects' compilations (`ToMetadataReference()`). No `.csproj` at all: one compilation of the workspace root (`csprojFolder: null`). A cycle: compile the remaining projects without the cyclic references.
  - `internal sealed record CollectedEdits(List<(string Path, string Text)> Edits, List<string> Unbound, List<string> StringUses);` — `Unbound` entries are `"<relative path>:<line>"`.
  - `internal static CollectedEdits SymbolRename.Collect(WorkspaceCompilations ws, IReadOnlySet<string> symbolIds, string oldName, string newName, string workspaceRoot)` — rename a `SimpleNameSyntax`/declaration identifier equal to `oldName` when its symbol's `OriginalDefinition` id (`GetDocumentationCommentId()`) is in `symbolIds`; for a member, ids are matched as produced by `MemberFamily` (Task 2). An identifier `oldName` with no symbol and no candidate, or whose receiver type is an error type, goes to `Unbound`. A string literal equal to `oldName` goes to `StringUses` (file name). One edit per file.
  - `internal static bool SymbolRename.Apply(List<(string Path, string Text)> edits, List<(string From, string To)> moves, string oldName, out string message)` — moved verbatim from `ClassRenameService.Apply`.

- [ ] **Step 1: Write the failing tests** in `SymbolRenameTests` (temp workspace per test, as `ClassRenameServiceTests` does):
  - `CompileWorkspace_orders_projects_so_a_referenced_type_binds`: `Core/Core.csproj` with `public interface IShape { int Area { get; } }`, `App/App.csproj` with `<ProjectReference Include="..\Core\Core.csproj" />` and `class Circle : IShape { public int Area => 1; }`. Assert `ws.Projects.Count == 2`, `Core` first, and App's compilation has no `CS0246` diagnostic.
  - `CompileWorkspace_without_a_csproj_compiles_the_root`: only `Generated/Order.cs`; assert one project whose trees contain `Order.cs`.
  - `Collect_lists_a_use_it_cannot_bind_instead_of_renaming_it` (Review Focus 1): `Order { public int Total {get;set;} }` and `class Q { int F(Missing.Db db) => db.Orders[0].Total; }` (`Missing.Db` is declared nowhere). Collect with Order.Total's id; assert `Unbound` contains `"Q.cs:1"` (the line of the use) and there is no edit for Q.cs.
- [ ] **Step 2: Run** `dotnet test CodeGenerator.Tests --filter FullyQualifiedName~SymbolRenameTests` — expect compile failure (types missing).
- [ ] **Step 3: Implement** `SymbolRename.cs`; move `Apply`; `ClassRenameService` calls `SymbolRename.Apply`.
- [ ] **Step 4: Run** the filter `FullyQualifiedName~SymbolRenameTests|FullyQualifiedName~ClassRename|FullyQualifiedName~RenameClass` — all pass (class rename unchanged).
- [ ] **Step 5: Commit** `git commit -m "Add the shared rename engine: workspace project graph, collect, apply"`

### Task 2: `MemberFamily` — the symbol set for "member X of class C"

**Files:**
- Create: `CodeGenerationEngine/Core/MemberFamily.cs`
- Test: `CodeGenerator.Tests/Core/MemberFamilyTests.cs`

**Interfaces:**
- Consumes: `WorkspaceCompilations` (Task 1).
- Produces:
  - `internal enum MemberKind { Property, Method }`
  - `internal sealed record FamilyMember(string ClassName, string File, string Signature);` (`Signature` e.g. `Save(int)`, for messages)
  - `internal sealed record MemberFamilyResult(IReadOnlySet<string> SymbolIds, IReadOnlyList<FamilyMember> Members, IReadOnlyList<FamilyMember> UnlinkedOverloads, string? Refusal);`
  - `internal static MemberFamilyResult MemberFamily.Find(WorkspaceCompilations ws, string className, string memberName, MemberKind kind)` — start: the named type's members of that name and kind (exact case first, else one case-insensitive match, as `ClassMethodEditService.Named`); method: every overload. Close transitively over: `ExplicitOrImplicitInterfaceImplementations()`, for each interface member `FindImplementationForInterfaceMember` on every named type in every compilation, `OverriddenProperty`/`OverriddenMethod`, and members overriding any set member. Match symbols across compilations by `GetDocumentationCommentId()`. A set member whose declaration is not in source (`Locations` all metadata) sets `Refusal = "'<name>' <implements|overrides> <Type>.<name> from the framework, so it cannot be renamed."`. An overload with the same name in a reached class that is not linked goes to `UnlinkedOverloads`.

- [ ] **Step 1: Write the failing tests** (`MemberFamilyTests`), each building a two-project workspace (Core with the interface/base, App with implementers):
  - `From_the_interface_reaches_every_implementation`: `IShape.Area`, `Circle.Area` (implicit), `Square` with `int IShape.Area` (explicit). From `IShape`: `Members` classes = {IShape, Circle, Square}.
  - `From_an_implementer_gives_the_same_family`: same, from `Circle` → same three.
  - `Override_chain_from_the_override`: `abstract class Shape { public abstract int Size(); }`, `class Box : Shape { public override int Size() => 1; }`, `class BigBox : Box { public override int Size() => 2; }`; from `BigBox` → {Shape, Box, BigBox}.
  - `A_framework_member_is_refused`: `class Item { public override string ToString() => ""; }` from Item `ToString` → `Refusal` contains "from the framework".
  - `An_unlinked_overload_is_reported`: `interface I { void Save(string s); }`, `class C : I { public void Save(string s){} public void Save(int i){} }`, `class D : I { public void Save(string s){} public void Save(int i){} }`; from C → C's two + I + D's `Save(string)`; `UnlinkedOverloads` = {D `Save(int)`}.
- [ ] **Step 2: Run** filter `FullyQualifiedName~MemberFamilyTests` — fails (missing types).
- [ ] **Step 3: Implement** `MemberFamily.Find`.
- [ ] **Step 4: Run** the filter — pass.
- [ ] **Step 5: Commit** `git commit -m "Find a member's family across the workspace's projects"`

### Task 3: `rename property` renames references and the family

**Files:**
- Modify: `CodeGenerationEngine/Core/ClassPropertyRenameService.cs`
- Test: `CodeGenerator.Tests/Core/MemberRenameReferencesTests.cs`

**Interfaces:**
- Consumes: `SymbolRename.CompileWorkspace/Collect/Apply`, `MemberFamily.Find`.
- Produces:
  - `public sealed record MemberRenameResult(bool Ok, string Message, IReadOnlyList<string> Warnings, IReadOnlyList<string> RenamedClasses);`  (in `ClassPropertyRenameService.cs`; `RenamedClasses` = declared names of every class/interface whose member was renamed, the named class first)
  - `public static MemberRenameResult ClassPropertyRenameService.Rename(string workspaceRoot, string className, string oldName, string newName)`; the existing `RenameProperty(..., out string message)` stays as a wrapper (`message = result.Message`, returns `result.Ok`).
- Behaviour: existing checks (`NotAnIdentifier`, "already exists in", `MemberNames.Taken`) run for **every** family class (refusal names the class); `Refusal` from the family refuses; `RelationshipWriter.Unreadable` before writing; `Apply`. Message: `Property '<Old>' renamed to '<New>' in '<Class>'.` + ` Also renamed in: <A>, <B>.` when the family has more + ` References updated in N other file(s): <names>.` (use `MaxShown = 5` as `ClassRenameService.Shown`). Warnings: unbound uses (`These uses of '<Old>' could not be checked and were not renamed: ...`), string uses, files not covered (`.razor/.cshtml/.xaml` and `.cs` outside projects containing the old name as a word — reuse the logic of `ClassRenameService.Warnings`, made `internal`), and JSON data: any `*.json` under the root, not in `bin`/`obj`/`.codegen`, containing `"<Old>"` followed by optional spaces and `:` → `Saved data in <files> still has '<Old>'; the app will not read that value under '<New>'.`

- [ ] **Step 1: Write the failing tests** (compile the result with `Compiler.CompileSources` over every `.cs` in the workspace; assert `Success`):
  - `A_property_use_in_another_class_and_in_a_test_project_is_renamed`: App/Order.cs `Total`, App/OrderService.cs `order.Total += 1; var n = nameof(Order.Total); var o = new Order { Total = 2 };`, Tests project referencing App with `Assert(order.Total == 0)`-style code (plain C#, no test framework). After rename to `Amount`: no `Total` identifier left in those files, compiles, `RenamedClasses == ["Order"]`.
  - `An_interface_property_renamed_from_an_implementer_renames_the_family` (Core: `ITotal { decimal Total {get;} }`; App: `Order : ITotal`, `Invoice : ITotal`): from `Order` → `RenamedClasses` = {Order, ITotal, Invoice}, message contains `Also renamed in:`, compiles.
  - `An_unrelated_property_of_the_same_name_is_untouched` (Review Focus 2): `Invoice.Total` with no shared interface and a local `var Total = 1;` in OrderService: Invoice.cs byte-identical; the local unchanged.
  - `A_clash_in_another_family_class_refuses_and_changes_nothing` (Review Focus 3): Invoice already has `Amount`; all files byte-identical; message names `Invoice`.
  - `A_string_and_a_razor_page_are_warned_not_changed`: `"Total"` literal in OrderService and `Pages/Order.razor` containing `@order.Total`; both unchanged, warnings name both files.
  - `Saved_json_data_is_warned`: `data/orders.json` = `[{"Total": 5}]`; warning names `orders.json`.
- [ ] **Step 2: Run** filter `FullyQualifiedName~MemberRenameReferencesTests` — fails.
- [ ] **Step 3: Implement** `ClassPropertyRenameService.Rename`.
- [ ] **Step 4: Run** filter `FullyQualifiedName~MemberRenameReferencesTests|FullyQualifiedName~PropertyRename|FullyQualifiedName~MemberEditGaps|FullyQualifiedName~SourceFidelity` — pass. Update an existing test only where it asserted "References elsewhere were not updated" (the new message replaces it).
- [ ] **Step 5: Commit** `git commit -m "rename property renames its references and its family"`

### Task 4: `rename method` renames references and the family

**Files:**
- Modify: `CodeGenerationEngine/Core/ClassMethodEditService.cs` (`RenameMethod`)
- Test: `CodeGenerator.Tests/Core/MemberRenameReferencesTests.cs`

**Interfaces:**
- Consumes: Task 1, Task 2, `MemberRenameResult` (Task 3).
- Produces: `public static MemberRenameResult ClassMethodEditService.Rename(string workspaceRoot, string className, string oldName, string newName)`; `RenameMethod(..., out string message)` stays as a wrapper.
- Behaviour as Task 3 with `MemberKind.Method`; the `(N overloads)` note kept; unlinked overloads warned: `<Sig> in <Class> was not renamed: it is not part of the family.` No JSON-data warning for methods.

- [ ] **Step 1: Write the failing tests**:
  - `A_method_call_and_method_group_in_another_class_are_renamed`: `Order.Ship()`, `OrderService` with `order.Ship(); Action a = order.Ship;`; rename to `Dispatch`; compiles, no `Ship` identifier left.
  - `An_override_chain_renamed_from_the_base_renames_every_override` (Shape/Box/BigBox from Task 2); compiles.
  - `An_unlinked_overload_is_warned_and_kept` (C/D/I from Task 2): D's `Save(int)` still named `Save`; warning names `Save(int) in D`; compiles.
  - `Overriding_a_framework_method_is_refused`: `ToString` in Item; files byte-identical.
- [ ] **Step 2: Run** filter — fails.
- [ ] **Step 3: Implement** `ClassMethodEditService.Rename`.
- [ ] **Step 4: Run** filter `FullyQualifiedName~MemberRenameReferencesTests|FullyQualifiedName~MethodEdit|FullyQualifiedName~MemberEditGaps|FullyQualifiedName~SourceFidelity` — pass.
- [ ] **Step 5: Commit** `git commit -m "rename method renames its references and its family"`

### Task 5: Validation rules follow a renamed property

**Files:**
- Create: `CodeGenerationEngine/Core/Validation/ValidationRuleRename.cs`
- Modify: `CodeGenerationEngine/Core/ValidationRegistry.cs` (add `Replace`)
- Test: `CodeGenerator.Tests/Core/ValidationRuleRenameTests.cs`

**Interfaces:**
- Produces:
  - `public static void ValidationRegistry.Replace(string className, IValidationRule old, IValidationRule replacement, string source)` — same position in the class's list; source stored; saved.
  - `internal static IReadOnlyList<string> ValidationRuleRename.Rename(string className, string oldProperty, string newProperty)` — returns the texts of rules that name `oldProperty` (OrdinalIgnoreCase on `rule.Properties`) but could not be renamed. Algorithm (spec answer 4b): for each such rule with a source (`ValidationRegistry.SourceOf`), find case-insensitive whole-word occurrences of `oldProperty` in the text; replace them one at a time, keeping a replacement only when `ValidationRuleCatalog.Default.ParseOne(text, rule.Category, new ValidationParseContext { Fragment = text, ClassName = className })` gives exactly one rule whose `Properties` contains `newProperty` at an index where the previous parse had `oldProperty`; at the end the re-parsed `Properties` must equal the old list with `oldProperty` → `newProperty` (OrdinalIgnoreCase), else the rule is left and its text returned. A rule with no source is returned as not renamed.

- [ ] **Step 1: Write the failing tests** (`ValidationRegistry.Clear()` in setup/cleanup; add rules through the same parser the CLI uses: `ValidationRuleCatalog.Default.ParseOne`):
  - `A_rule_follows_the_property`: `Number must not be empty` on `Order`; rename `Number`→`Code`; `ValidationRegistry.Get("Order").Single().Properties` = `["Code"]`; returned list empty.
  - `A_lower_case_rule_text_follows` (Review Focus 5): `number should not be blank` → Properties `["Code"]`.
  - `An_allowed_value_equal_to_the_name_is_not_changed` (Review Focus 5): a rule restricting `Status` to values including `Number` (use the allowed-values phrasing the catalog parses, e.g. `Status must be one of Draft, Number, Paid`), rename property `Number`→`Code`: that rule's source text unchanged.
  - `A_rule_that_does_not_parse_again_is_kept_and_returned`: register a rule with a source whose rewrite cannot parse (craft by adding a rule with source text not containing the name while `Properties` has it); returned list contains it, rule unchanged.
- [ ] **Step 2: Run** filter `FullyQualifiedName~ValidationRuleRenameTests` — fails.
- [ ] **Step 3: Implement** `Replace` and `ValidationRuleRename.Rename`.
- [ ] **Step 4: Run** filter `FullyQualifiedName~ValidationRuleRenameTests|FullyQualifiedName~ValidationRegistry` — pass.
- [ ] **Step 5: Commit** `git commit -m "Validation rules follow a renamed property"`

### Task 6: Handlers, end-to-end through the CLI path, and docs

**Files:**
- Modify: `CodeGenerationEngine/Commands/PropertyCommands.cs` (`HandleRenameProperty`, `RefreshValidators` takes a class name)
- Modify: `CodeGenerationEngine/Commands/MethodCommands.cs` (`HandleRenameMethod`)
- Modify: `docs/commands.md` and the user manual only if they say rename does not update references (they are generated from the command registry — regenerate with the existing tool, do not hand-edit; check `tools/build-user-manual.ps1`)
- Test: `CodeGenerator.Tests/Core/MemberRenameCommandTests.cs`

**Interfaces:**
- Consumes: `ClassPropertyRenameService.Rename`, `ClassMethodEditService.Rename`, `ValidationRuleRename.Rename`.
- Behaviour: print `result.Message`, then each warning with `Output.Warning`. Property: for each class in `RenamedClasses`, `ValidationRuleRename.Rename(cls, old, new)`; warn per returned rule: `Validation rule "<text>" on <Class> still names <Old>; remove it and add it again for <New>.`; then `RefreshValidators` for each class. Remove the `WarnOfUsers`/`WarnOfImplementers` calls from both rename handlers (the rename now covers them). Undo: no change needed (the journal captures changed files) — prove it in a test.

- [ ] **Step 1: Write the failing tests** (run through `CommandFront.Run`, as `MemberEditGapsTests` does, with a `.csproj` in the workspace and `ProjectManager.CurrentProject` set):
  - `Rename_property_in_the_cli_renames_uses_and_rules`: Order with `Number`, OrderService using it, rule `Number must not be empty`; run `rename property Number to Code in Order`; OrderService uses `Code`; rule Properties `["Code"]`; output has no "References elsewhere were not updated"; workspace compiles.
  - `Rename_method_in_the_cli_renames_calls`: `rename method Ship to Dispatch in Order`; caller renamed; compiles.
  - `Undo_puts_every_renamed_file_back`: after the property rename, run `undo`; every file byte-identical to before.
- [ ] **Step 2: Run** filter `FullyQualifiedName~MemberRenameCommandTests` — fails.
- [ ] **Step 3: Implement** the handler changes.
- [ ] **Step 4: Run** filter `FullyQualifiedName~MemberRename|FullyQualifiedName~PropertyCommand|FullyQualifiedName~MethodCommand|FullyQualifiedName~Undo|FullyQualifiedName~Snapshot|FullyQualifiedName~MemberEditGaps|FullyQualifiedName~ClassRename` — pass. Then `dotnet build SmartCodeGenerator/SmartCodeGenerator.slnx -c Release -warnaserror --no-incremental` — 0 warnings.
- [ ] **Step 5: Commit** `git commit -m "rename handlers report family, references and rules; drop the old warnings"`
