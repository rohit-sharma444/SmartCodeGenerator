# Command results instead of console text — design

Approved 2026-12-01. Status: Done (all six steps merged).

## Problem

Command handlers write their output to the console: 89 `Console.Write*` calls in 9 CodeGenerationEngine
files (51 in `Service/CommandHandlingService.cs`, 18 in `Core/ProjectManager.cs`) and 75 `Output.*` calls
(`Helper/Output.cs`, five roles: Plain, Success, Error, Warning, Detail). Handlers return `bool`.

Two places swap the process-wide `Console.Out` to get that text back:

- the CLI, `CodeGenerator/App/CommandColour.cs`, which re-prints the whole output in one colour chosen by
  the verdict;
- the chat, `CodeGenerationEngine/Helper/OutputCapture.cs` (used by `ChatSession.Run` / `StepTurn`), which
  then guesses structure back with `CodeGenerator/Web/Chat/OutputBlocks.Parse` — it knows three text
  shapes (`----- Name -----` code, `Properties in X:` table, `Classes in …` list); everything else is a
  `TextBlock`, so a warning line in a chat card has no colour.

About 36 test files assert on captured console text.

## Decisions (owner)

1. **"Nothing found" is its own outcome, now.** `No properties found`, `No methods found`, an empty
   project list and the like are neither success nor failure.
2. **Console list layouts stay byte-for-byte as they are.** Unifying them is a later, separate change.
3. **The CLI colours each line by its role.** A warning or error line inside a command's output keeps
   its own colour; other lines take the verdict colour as today.
4. Commands still run one at a time (process-wide state such as `ProjectManager.CurrentProject` remains).

## Types (CodeGenerationEngine/Output/)

- `enum CommandOutcome { Succeeded, NothingFound, Failed }`
- `abstract record OutputBlock` (open, so the web project can keep `RelationshipsBlock`), with
  `TextBlock` (pre-formatted text), `CodeBlock(Title, Code)`, `TableBlock`, `ListBlock` — moved from
  `OutputBlocks.cs` — and new `MessageBlock(OutputRole Role, string Text)`.
- `sealed record CommandResult(CommandOutcome Outcome, IReadOnlyList<OutputBlock> Blocks)` with
  `bool Ok => Outcome != CommandOutcome.Failed`. `CommandReport` becomes a factory for it.
- `CommandOutput`: a block collector with `Success/Error/Warning/Detail/Line/Code/Table/List` and a
  `BlockAdded` event (for streaming long commands). Reached through `CommandExecutionContext.Out`.
- `ConsoleRenderer`: blocks → console, reproducing today's text exactly; MessageBlocks in their role
  colour (decision 3).

## Outcome rules

| Reader | Succeeded | NothingFound | Failed |
|---|---|---|---|
| Batch (`BatchCommand`) | continue | continue (no rollback) | roll back |
| Learning (`LearningCoordinator`) | reinforce | no change | weaken |
| Parse-state restore (`CommandFront`) | keep | keep | restore |
| Undo / `save session` | keep the entry | keep the entry | drop |
| CLI verdict colour | success | warning | error |
| Chat verdict badge | Succeeded | "Nothing found" (new, neutral) | Failed |

## Steps (each its own PR; all tests green after each)

1. Types, `ConsoleRenderer`, and an `AsyncLocal<CommandOutput>` that `Output.*` writes to when set
   (console as today when not). Route every engine `Console.Write*` (and `CommandFront`'s refusal)
   through `Output.*`. Byte-identical console output, proven by tests.
2. `CommandHandlingService.Run` returns `CommandResult`; `PipelineOutcome` carries it; the outcome rules
   above; the nothing-found handlers return `NothingFound`. `Execute(bool)` stays as a wrapper.
3. The CLI prints the result with `ConsoleRenderer` (decision 3) instead of the `CommandColour` swap.
4. The chat draws `Result.Blocks` instead of `OutputCapture` + `OutputBlocks.Parse` (parser kept only
   for plain lines until step 5); MessageBlocks coloured by role; the "Nothing found" badge. The chat's
   script runner and save session test `turn.Verdict == ChatVerdict.Succeeded` (ChatSession.cs ~:411,
   ~:434): change them to `!= Failed` (or read the outcome), or a script stops at an empty list.
   Step 2 already gives the CLI its amber verdict (`CommandColour.Verdict(recognized, outcome)`).
5. Handlers build `CodeBlock`/`TableBlock`/`ListBlock` directly, in groups (show/list/analyze first,
   then class edits, then members and validation); their tests move from `Console.SetOut` to the result.
   Handlers must add their blocks to the active collector (`CommandOutput.Current`, which the CLI and
   the chat open around each command) - the chat builds turns from that collector, not from
   `PipelineOutcome.Result.Blocks`. `ConsoleRenderer` must print each new block exactly as the plain
   lines it replaces (console layouts are unchanged - decision 2).
   First group done: `Output.Code/Table/List`; `show class` (code), `list properties` and
   `show [business] validation` (table), `list classes [in project]`, `list projects`,
   `list methods`, `list deleted classes` and `show learning` (list). Each list command keeps its
   console layout through `ListBlock.Layout`. None of `Parse`'s three shapes reaches it from these
   commands now. Left as text: `analyze class/project` and the document generators (one
   pre-built report), `show learning`'s "Phrasings to review" part, `current project` (one line).
6. Delete `OutputCapture`, `OutputBlocks.Parse` and the CLI console swap.
   Done: `OutputCapture` and its colour suppression (`Output.TransportFor`) are gone - a
   `CommandOutput` scope holds blocks, so colour is never applied to captured output. `OutputBlocks.From`
   turns each run of plain lines into one `TextBlock`; nothing reads a shape back out of text. No
   production code swaps `Console.Out` for commands.

The vscode-extension reads only the `CodeGenerator >>` prompt and question endings from stdout; prompts
must not change.

The command registry (a later item) maps an intent to `Func<CommandExecutionContext, CommandResult>`.
