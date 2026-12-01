# One command registry — design

Approved 2026-12-01. Status: Done (R1-R7).

## Problem

Adding one command touches 7–16 production files (81532ed: 16; bcf769f: 7). `list methods` alone lives in
8 places: the `IntentType` enum, a `CommandFront` guard (`MemberListRe`) and the hand-kept
`CommandFront.GuardedIntents` list, the `NlpCommandMapper` verb table, an `IntentRepository` default rule
holding the same verbs again, `CommandEntityExtractor`, the hand-kept `ClassTargetIntents` in
`CommandHandlingService`, the handler table, and `CommandDictionary` help. Hand-kept lists fail silently
when a new command is missed.

## Decisions (owner)

1. **Keep the `IntentType` enum.** Stores already save intents by name (PR #184).
2. **Help text lives in code**, next to its command.
3. **One verb list per command**: the `NlpCommandMapper` verb table and the `IntentRepository` default
   rules are generated from the same field. Rules only the AI uses carry an "AI only" marker.
4. **No plugins.** The command list is closed.

## Design

`CodeGenerationEngine/Commands/CommandDefinition` (one per intent):

- `Intent`; `Run` (`Func<CommandExecutionContext, CommandOutcome>`: the handler gives its outcome; its output
  goes to the active collector through `Output.*`, so `CommandHandlingService.Run` makes the `CommandResult`);
- `LiteralPhrases`; `VerbTargets(Verbs, Targets, Priority)` (+ AI-only marker); `Keywords`;
- `Help` (`IReadOnlyList<CommandInfo>`, so 1→n stays possible); `Preview` (`Func<ParsedCommand,string>?`);
- flags: `TargetsClass`, `VerbatimExtraction`, `RecognisedByGuard`, `Hidden`.

Definitions are declared in one file per group under `CodeGenerationEngine/Commands/` (Project, Class,
Property, Method, Validation, Enum, Analysis, Learning), with their handlers moved next to them;
`CommandHandlingService` becomes dispatch only. `CommandRegistry` exposes `All`, `Find`, `IsSupported`,
`HelpEntries` (definitions + a `HostCommands` list for undo, batch, build app…), `LiteralPhrases`,
`VerbTargetTable` and `DefaultIntentRules`. Every consumer reads it: the handler table, `IsSupported`,
`CommandDictionary.Commands` (a view; `GetMarkdownReference` unchanged), `LiteralCommandTable`,
`NlpCommandMapper`, `IntentRepository.GetDefaultRules`, `CorpusHarvester`, `ActionFormatter`,
`ClassTargetIntents`, the extractor's verbatim set and the gate tests.

The `CommandFront` guards stay code (regex + field filling, **order-sensitive**: first match wins). They
become an ordered `CommandGuards` list of `Guard(Produces, TryParse)` in the Bridge (the Bridge references
the engine, never the reverse); `GuardedIntents` is computed from `Produces`.

A test (the main gate) and startup validation (one clear error, not a crash) fail when a definition has
no `Run`, no help (unless `Hidden`), no recognition source, `RecognisedByGuard` without a guard, a
duplicate intent, or a reachable intent with no definition.

Afterwards a simple verb–noun command touches 3 files (enum, its group file, regenerated docs); one
needing a guard touches 5.

## Proof of no change

Docs: `UPDATE_COMMAND_DOCS=1 UPDATE_MANUAL_APPENDIX=1 dotnet test CodeGenerator.Tests`, then
`git diff --exit-code docs/commands.md docs/user-manual-source.html` (`CommandReferenceDocTests` and
`ManualAppendixDocTests` already fail on any byte difference). Behaviour: R1's snapshot tests of the
`NlpCommandMapper` table, `GetDefaultRules()`, the literal table and `CorpusHarvester.Harvest()` hashes
must stay identical through R2–R5 (a changed corpus hash rebuilds the AI index).

## PRs

| PR | Content | When |
|---|---|---|
| R1 | Snapshot tests (mapper table, default rules, literal table, corpus hashes) | beside command-results |
| R2 | Registry with data only; literal table, mapper, default rules, ClassTargetIntents, verbatim set read it; verb list merged | beside command-results |
| R3 | Help entries into definitions + `HostCommands`; `CommandDictionary.Commands` a view | beside command-results |
| R4 | `ActionFormatter`, `CorpusHarvester` read the registry; gate test on definitions; startup validation | beside command-results |
| R5 | Ordered `CommandGuards`; computed `GuardedIntents`; order tests for ambiguous phrases | beside command-results |
| R6 | Handlers into group files; `Run` returns `CommandResult`; handler table from registry | after command-results step 5 |
| R7 | Remove the bool adapter and `Execute(bool)`; handlers return `CommandOutcome` | after command-results step 6 |
