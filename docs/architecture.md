# Architecture

Smart Code Generator turns plain-English commands into .NET code. The
[`CodeGenerator`](../CodeGenerator/README.md) CLI is the executable you run; the
other projects are class libraries it composes, apart from executables that
look after the local Wikipedia store —
[`WikipediaDumpImporter`](../WikipediaDumpImporter/README.md), which builds it,
and `WikipediaUpdateService`, a Windows service that keeps it up to date.
`NaturalLanguageEngine` is also built as an `Exe`, but the CLI and
`DomainDiscovery` use it as a library. Twelve projects hold the product and five
test projects cover it; the solution is `SmartCodeGenerator/SmartCodeGenerator.slnx`.

Beneath the command path sits an **AI layer** (`CodeIntelligence`, on by
default): a line the rules do not recognize is embedded by a local ONNX model
(`CodeIntelligence.Onnx`), its nearest known phrasings are found in a SQLite
index, and the command they point to is offered as a suggestion that runs only
once confirmed (a piped run never asks, so never uses it). `NaturalLanguageBridge` sees it only through the contracts in
`CodeIntelligence.Abstractions`, so a model that cannot load means no
suggestion, not a failure.

There are **three paths** through the system:

- **Command path** — most commands (`create class …`, `add validation …`) are
  parsed by the NaturalLanguageBridge (literal phrases, then ordered pattern
  guards, then the NaturalLanguageEngine) and run by the CodeGenerationEngine,
  which returns a `CommandResult` that the CLI or the chat page draws. Every
  command is declared once, in the command registry.
- **Discovery path** — `build app: <description>` runs DomainDiscovery to propose
  a domain model, then an interactive review loop.
- **Data path** — `build app` with a data source runs DataIngestion, which reads
  the model out of that data's schema instead of guessing at Wikipedia, and carries
  the rows through as the generated app's seed data.

The last two converge: both produce the same `CandidateDomainModel`, so the review
loop and the scaffolder are shared and know nothing about which path built it.

Both of them wear one of two front ends. An interactive `build app` opens a
workflow page in the browser — ten stages ending in one that starts the
generated application, and the stages are also the navigation: a panel offers
its forward step through a `StageNavigation` the diagram draws inside the box
being answered, which is why no panel has a Next button. A step with a name of
its own (`Generate`) is never taken by clicking the stage ahead, and
`BuildSession.HoldsAnAnswer` decides whether a node the user merely passed
through is recorded as done — without it the diagram would claim a project was
generated when nothing was written. Blazor Server hosted
in-process by the CLI itself
(`CodeGenerator/Web`, which is why that project builds under the Web SDK) — and the
console prints the address and waits for the page to finish. Redirected or piped
input, and `CG_NO_WEB=1`, keep the console wizard and the typed review loop
unchanged. The two long stages report progress rather than going quiet:
discovery and the scaffolder are named steps with the seconds counting up, and
the compiler's output arrives line by line through
`ProcessRunner.RunStreaming` — added alongside `Run`, which reads both streams
to the end and therefore cannot report anything until it is over. The page calls the same services the console path calls; there is no
second pipeline behind it.

> **Note:** the SVGs below are drawn by hand and match the solution as it stands:
> twelve source projects, five data-source formats, the AI layer and the
> browser pages. The Mermaid in each `<details>` block is the same picture as
> text, for reading in a diff. If an image and its Mermaid ever disagree, fix
> the one that is wrong; do not trust either blindly.

## End-to-end flow

One trip through the CLI: read a command, branch on whether it's `build app:`,
and either discover a domain model or analyze-and-generate code — then return to
the prompt.

![End-to-end flow](diagrams/end-to-end-flow.svg)

<details>
<summary>Mermaid source</summary>

```mermaid
flowchart TD
    start([Start: CodeGenerator]) --> read["Read command at prompt"]
    read --> exit{"input = exit?"}
    exit -- yes --> quit([Save history &amp; quit])
    exit -- no --> isbuild{"is a<br/>build app line?"}

    %% Front step: does the user already have data?
    isbuild -- yes --> src{"inline<br/>from &lt;format&gt; &lt;loc&gt;?<br/>(csv, txt, json, excel, sql)"}
    src -- yes --> readdata["DataIngestion:<br/>reader → TabularTable[]"]
    src -- no --> piped{"stdin<br/>redirected?"}
    piped -- yes --> desc
    piped -- no --> ask{"Do you have<br/>existing data?"}
    ask -- "n / blank" --> desc
    ask -- cancel --> cancelled
    ask -- y --> interview["Format → location<br/>(re-asks on a bad path)"]
    interview --> readdata

    %% Data path
    readdata --> norm["NormalizationAnalyzer:<br/>4 detections"]
    norm --> choose{"n / n &lt;ids&gt; / k / d &lt;n&gt;"}
    choose -- "d &lt;n&gt;" --> detail["Print that finding's rows"] --> choose
    choose -- "n / n &lt;ids&gt;" --> apply["NormalizationPlan.Apply"] --> build2
    choose -- k --> build2["DataModelBuilder.Build<br/>+ TabularImport"]
    build2 --> review

    %% Discovery path
    desc{"description<br/>empty?"}
    desc -- yes --> usage["Print usage"] --> read
    desc -- no --> discover["DomainModelSourceFactory:<br/>first source that finds classes"]
    discover --> ollama{"Ollama answers<br/>with classes?"}
    ollama -- yes --> review
    ollama -- no --> store{"Wikipedia store<br/>installed?"}
    store -- yes --> local["Local store,<br/>then built-in domains"]
    store -- no --> bundled["Built-in domains,<br/>then online Wikipedia"]
    local --> review["Review loop:<br/>print model"]
    bundled --> review
    review --> action{"user action"}
    action -- "add / remove / rename" --> edit["ModelEditor<br/>updates model"] --> review
    action -- "approve &lt;target&gt; [sqlite]" --> scaffold["AppScaffolder: app + .Tests + Data/Seed"] --> built["Compile; offer to run<br/>(interactive only)"] --> read
    action -- "cancel / EOF" --> cancelled([Cancelled —<br/>nothing generated]) --> read

    %% Command path
    isbuild -- no --> handle["NaturalLanguagePipeline.Handle"]
    handle --> nle2["CommandFront.Parse: literal phrases,<br/>guards, then NLE + NlpCommandMapper"]
    nle2 --> known{"rules recognize<br/>the line?"}
    known -- "no, interactive" --> ai["AI layer suggests a command<br/>(runs only after you confirm)"] --> process
    known -- yes --> process["CommandHandlingService.Run<br/>(the registry's handler) → CommandResult"]
    process --> dispatch{"intent?"}
    dispatch -- "create class / interface" --> genclass["Roslyn generate<br/>+ compile check"]
    dispatch -- "create project" --> genproj["Scaffold .csproj"]
    dispatch -- "add / show validation" --> val["Update ValidationRegistry"]
    dispatch -- "analyze / list /<br/>rename / delete …" --> other["Run handler"]
    genclass --> save["Save to workspace"]
    genproj --> save
    val --> record["Record outcome<br/>(learning)"]
    other --> record
    save --> record
    record --> read

    style discover fill:#238636,stroke:#0f5323,color:#fff
    style handle fill:#1f6feb,stroke:#0b3d91,color:#fff
    style readdata fill:#8957e5,stroke:#4c2889,color:#fff
```

</details>

## Component & dependency overview

![Component and dependency overview](diagrams/component-overview.svg)

<details>
<summary>Mermaid source</summary>

```mermaid
flowchart TD
    user([User])

    subgraph cli["CodeGenerator (executable)"]
        starter["CodeGeneratorStarter<br/>(interactive loop / RunOnce)"]
        editor["CommandLineEditor<br/>(history, suggestions)"]
        buildapp["BuildAppCommand<br/>(build app: …)"]
        web["Web: workflow page, chat page,<br/>relationships page (Blazor Server)"]
        scripts["Scripts: save session / run<br/>(ScriptBuildApp child process)"]
    end

    subgraph bridge["NaturalLanguageBridge"]
        pipeline["NaturalLanguagePipeline"]
        provider["CommandFront + CommandGuards<br/>(+ NlpActionProvider)"]
    end

    subgraph cge["CodeGenerationEngine"]
        registry["CommandRegistry<br/>(one CommandDefinition per command)"]
        handling["CommandHandlingService<br/>(dispatch → CommandResult)"]
        gen["Roslyn generators<br/>(classes, projects, validators)"]
        learn["Learning + validation<br/>(LearnedIntentStore, PhraseCandidates,<br/>ValidationRegistry)"]
        undo["UndoJournal<br/>(undo / redo)"]
    end

    subgraph ci["CodeIntelligence (AI layer)"]
        ailayer["AiLayer"]
        resolver["RetrievalIntentResolver"]
        onnx["OnnxEmbeddingProvider<br/>(CodeIntelligence.Onnx)"]
        vectors["SqliteVectorStore<br/>(ai-index.db)"]
    end

    subgraph nle["NaturalLanguageEngine"]
        engine["EngineBuilder →<br/>7-stage pipeline (orders 5 to 50)"]
    end

    subgraph dd["DomainDiscovery"]
        factory["DomainModelSourceFactory<br/>(chooses, falls back)"]
        ollamasrc["OllamaDomainModelSource"]
        bundledsrc["BundledDomainSource<br/>(25 built-in domains)"]
        ddp["DomainDiscoveryPipeline"]
        seed["SeedEntityExtractor<br/>(+ TransactionVerbs)"]
        topic["WikipediaTopicRecognizer"]
        enrich["DomainEnricher / EntityHarvester"]
        editor2["ModelEditor<br/>(review edits)"]
        dump["DumpWikipediaClient<br/>+ WikipediaStore"]
        wiki["HttpWikipediaClient<br/>+ WikipediaCache"]
    end

    subgraph di["DataIngestion"]
        inline["InlineDataSource /<br/>DataSourceInterview"]
        readers["IDataSourceReader<br/>(Csv / DelimitedText / JsonTable /<br/>Excel / SqlServer)"]
        analyzer["NormalizationAnalyzer<br/>+ Plan + Prompt"]
        dmb["DataModelBuilder /<br/>TabularImport"]
    end

    subgraph asc["AppScaffolding"]
        mapper["DomainModelMapper"]
        scaffolder["AppScaffolder<br/>+ ITargetScaffolder targets<br/>(JSON or SQLite store)"]
        seedwriter["SeedFileWriter<br/>+ ImportedData"]
    end

    fs[("Workspace files<br/>generated code, .dd-cache,<br/>.codegen, history")]
    wikipedia([Wikipedia API])
    ollama([Ollama, local])
    storedb[("Wikipedia store<br/>%ProgramData%")]

    user --> starter
    starter --> editor
    starter -->|"build app:"| buildapp
    starter -->|"all other commands"| pipeline

    pipeline --> provider
    provider --> engine
    pipeline -->|"Run"| handling
    provider -.->|"literal phrases,<br/>verb table"| registry
    handling --> registry
    handling --> gen
    handling --> learn
    pipeline -.->|"unrecognized line"| resolver
    starter --> ailayer
    ailayer --> resolver
    resolver --> onnx
    resolver --> vectors
    starter --> undo

    buildapp -->|"no data"| factory
    factory --> ollamasrc
    factory --> ddp
    factory --> bundledsrc
    ollamasrc --> ollama
    ddp --> seed
    ddp --> topic
    ddp --> enrich
    ddp --> engine
    topic --> wiki
    enrich --> wiki
    topic -.->|"store installed"| dump
    enrich -.-> dump
    dump --> storedb
    buildapp --> editor2
    wiki --> wikipedia

    buildapp --> web
    buildapp --> scripts
    buildapp -->|"has data"| inline
    inline --> readers
    readers --> analyzer
    analyzer --> dmb
    readers -.->|"reads the file / database"| fs

    buildapp -->|approve| scaffolder
    dmb -->|"ImportedData"| seedwriter
    scaffolder --> mapper
    scaffolder --> seedwriter
    scaffolder --> fs

    gen --> fs
    learn --> fs
    wiki --> fs

    classDef ext fill:#6e40c9,stroke:#3f228f,color:#fff
    class wikipedia,fs,ollama,storedb ext

    style cli fill:#1f6feb,stroke:#0b3d91,color:#fff
    style bridge fill:#238636,stroke:#0f5323,color:#fff
    style cge fill:#238636,stroke:#0f5323,color:#fff
    style ci fill:#238636,stroke:#0f5323,color:#fff
    style nle fill:#238636,stroke:#0f5323,color:#fff
    style dd fill:#238636,stroke:#0f5323,color:#fff
    style di fill:#8957e5,stroke:#4c2889,color:#fff
    style asc fill:#238636,stroke:#0f5323,color:#fff
```

</details>

**Project references** (compile-time dependencies). The five test projects
(`CodeGenerator.Tests`, `NaturalLanguageEngine.Tests`, `DomainDiscovery.Tests`,
`DataIngestion.Tests`, `CodeIntelligence.Tests`) each reference what they test and are left
off the picture:

![Project references](diagrams/project-references.svg)

<details>
<summary>Mermaid source</summary>

```mermaid
flowchart LR
    CodeGenerator --> CodeGenerationEngine
    CodeGenerator --> NaturalLanguageBridge
    CodeGenerator --> DomainDiscovery
    CodeGenerator --> AppScaffolding
    CodeGenerator --> DataIngestion
    CodeGenerator --> CodeIntelligence
    NaturalLanguageBridge --> CodeGenerationEngine
    NaturalLanguageBridge --> NaturalLanguageEngine
    NaturalLanguageBridge --> CodeIntelligence.Abstractions
    CodeIntelligence --> CodeIntelligence.Abstractions
    CodeIntelligence --> CodeIntelligence.Onnx
    CodeIntelligence --> CodeGenerationEngine
    CodeIntelligence --> NaturalLanguageBridge
    CodeIntelligence.Onnx --> CodeIntelligence.Abstractions
    CodeIntelligence.Abstractions --> CodeGenerationEngine
    DomainDiscovery --> NaturalLanguageEngine
    DomainDiscovery --> CodeGenerationEngine
    WikipediaDumpImporter --> DomainDiscovery
    WikipediaUpdateService --> DomainDiscovery
    AppScaffolding --> DomainDiscovery
    AppScaffolding --> CodeGenerationEngine
    DataIngestion --> DomainDiscovery
    DataIngestion --> AppScaffolding
    CodeGenerationEngine --> Roslyn["Roslyn<br/>(Microsoft.CodeAnalysis)"]
    CodeIntelligence.Onnx --> OnnxRuntime["ONNX Runtime +<br/>ML.Tokenizers"]
    CodeIntelligence --> Sqlite["Microsoft.Data.Sqlite"]
    DataIngestion --> SqlClient["Microsoft.Data.SqlClient"]
    NaturalLanguageEngine --> selfcontained["(self-contained,<br/>no NLP deps)"]

    classDef ext fill:#6e40c9,stroke:#3f228f,color:#fff
    class Roslyn,OnnxRuntime,Sqlite,SqlClient,selfcontained ext
```

</details>

## Runtime flow — command path

A normal command is parsed in the bridge, run by the code engine, and drawn by
the host from the blocks it captured.

1. The host opens a capture scope. The CLI does it in `CommandColour.Run` (only
   when colour is on); the chat does it in `ChatSession`.
2. `NaturalLanguagePipeline.Handle` calls `CommandFront.RunDetailed`. A line that
   holds two commands is refused whole. Otherwise `CommandFront.Parse` tries, in
   order: `KeywordCorrector`, the literal phrases (`LiteralCommandTable`), the
   ordered `CommandGuards` list (first match wins), and last the NLE analysis
   mapped by `NlpCommandMapper` plus `CommandEntityExtractor`. The literal phrases
   and the mapper's verb table both come from the command registry.
3. When the rules give `Unknown` and the session is interactive, the AI layer may
   offer an intent; it runs only after the user confirms.
4. `CommandHandlingService.Run` dispatches the `ParsedCommand` to its handler,
   maps the handler's answer to a `CommandOutcome` (`Succeeded`, `NothingFound`,
   `Failed`), records it for learning, and returns a `CommandResult`. A failure
   puts back the parse state (current class) that parsing moved.
5. The host draws the captured blocks: `ConsoleRenderer` in the CLI, the
   transcript card in the chat.

![Command-path sequence](diagrams/command-path-sequence.svg)

<details>
<summary>Mermaid source</summary>

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant CLI as CodeGeneratorStarter / CommandColour
    participant Front as NaturalLanguagePipeline / CommandFront
    participant NLE as NaturalLanguageEngine
    participant CHS as CommandHandlingService
    participant H as Handler (Roslyn generators)
    participant FS as Workspace

    User->>CLI: "create class Customer with properties Name string"
    CLI->>CLI: CommandOutput.Capture (colour on)
    CLI->>Front: Handle(input, project, rules, workspace)
    Front->>Front: literal phrases, then CommandGuards in order
    opt no literal phrase or guard matched
        Front->>NLE: Analyze(input)
        NLE-->>Front: SemanticResult → NlpCommandMapper → intent
    end
    Front->>CHS: Run(ParsedCommand)
    CHS->>H: the intent's handler (CreateClass)
    H->>FS: save, then compile check
    H-->>CHS: Output.* blocks into the active collector
    CHS->>CHS: outcome → learning
    CHS-->>Front: CommandResult (Succeeded / NothingFound / Failed)
    Front-->>CLI: PipelineOutcome
    CLI-->>User: ConsoleRenderer: blocks in the verdict colour
    Note over Front,CHS: A line no rule recognizes goes to the AI layer instead:<br/>it may suggest a command, which runs only after you confirm.
```

</details>

## Command results

A command does not write to the console. It writes through `Output` (`Line`,
`Success`, `Error`, `Warning`, `Detail`, `Code`, `Table`, `List`), and its outcome
comes back as a `CommandResult(CommandOutcome Outcome, IReadOnlyList<OutputBlock>
Blocks)`. The types are in `CodeGenerationEngine/Output/` (namespace
`CodeGenerationEngine.Results`); the design is
`docs/superpowers/specs/2026-12-01-command-results-design.md`.

- **Capture scope.** `using (CommandOutput.Capture(out var output)) { … }` makes
  every `Output.*` call on that async flow add a block to `output` (an
  `AsyncLocal`; scopes nest). With no scope open, `Output.*` prints to the console
  exactly as before, so piped and colour-off runs keep their bytes. A closed
  collector refuses blocks, so work that outlives its command prints to the
  console instead of vanishing.
- **Blocks.** `MessageBlock(OutputRole, Text)` for a role line, `TextBlock`,
  `CodeBlock` (`show class`), `TableBlock` (`list properties`, `show [business]
  validation`) and `ListBlock` (`list classes`, `list projects`, `list methods`,
  `list deleted classes`, learned commands). `ListBlock.Layout` keeps each
  command's console heading and rule. The web project adds `RelationshipsBlock`.
- **Outcomes.** A handler returns `CommandOutcome.NothingFound` for an empty but
  valid answer, and `Run` puts it in the `CommandResult`. A missing or ambiguous
  class or project is still `Failed`. `CommandResult.Ok` is true for both
  `Succeeded` and `NothingFound`.

| Reader | Succeeded | NothingFound | Failed |
| --- | --- | --- | --- |
| Batch, `run <file>`, RunOnce exit code | continue | continue (exit 0) | roll back / exit 1 |
| Learning (`LearningCoordinator`) | reinforce | no change | weaken |
| Parse state (`CommandFront`) | keep | keep | restore |
| Undo, `save session` | keep the line | keep the line | drop |
| CLI verdict colour | green | amber | red |
| Chat badge | Succeeded | Nothing found (grey) | Failed |

- **CLI.** `CommandColour.Run` opens the scope, runs the command, and in a
  `finally` renders the blocks with `ConsoleRenderer.Render(blocks, role)`: a
  warning or error line keeps its own colour, and every other line and block takes
  the verdict's. A question asked mid-command goes through `CommandPrompts.Ask`,
  which first prints what was captured so far. `build app`, `batch` and `demo` are
  not captured, because they show progress as they go.
- **Chat.** `ChatSession` opens the scope around each command (and each script
  step) and builds the turn from the blocks: `OutputBlocks.From` joins runs of
  plain lines into one `TextBlock`, message blocks are coloured by role, code,
  table and list blocks draw as code, tables and lists, and a long list collapses.
  Nothing swaps `Console.Out` any more. The old `OutputCapture` and the chat's
  text parser (`OutputBlocks.Parse`) were deleted in step 6 (#199).

## Command registry

Every command is declared once, as a `CommandDefinition` in
`CodeGenerationEngine/Commands/`, one group file per area (`ClassCommands`,
`PropertyCommands`, `MethodCommands`, `ProjectCommands`, `ValidationCommands`,
`TypeCommands`, `AnalysisCommands`, `DocumentationCommands`, `LearningCommands`,
`GeneralCommands`). `HostCommands.Help` holds the help of commands the CLI runs
itself (undo, batch, run, build app, ai …). The design is
`docs/superpowers/specs/2026-12-01-command-registry-design.md`.

A definition holds, for one `IntentType`:

| Field | Read by |
| --- | --- |
| `LiteralPhrases` | `LiteralCommandTable` (exact, trimmed, any case). |
| `VerbTargets(Verbs, Targets, Priority)` | `NlpCommandMapper` (every verb × target is a row) and `IntentRepository` default rules (the AI corpus). `AiOnly` / `AiOnlyTargets` keep a pair out of the mapper. |
| `Keywords` | The default rule only. |
| `Help` | `CommandDictionary.Commands` (a view of `CommandRegistry.HelpEntries`, ordered by `HelpOrder`): `help`, tab completion, the chat catalog, `docs/commands.md`, the manual appendix, the AI corpus. |
| `Preview` | `ActionFormatter` (the batch review line). |
| `TargetsClass`, `VerbatimExtraction`, `RecognisedByGuard`, `Hidden` | The "Using the current class" note, `CommandEntityExtractor`, the registry check, help. |

`CommandRegistry` exposes `All`, `Find`, `IsSupported`, `HelpEntries`,
`LiteralPhrases`, `VerbTargetTable`, `DefaultIntentRules`, `ClassTargetIntents`
and `VerbatimIntents`. The pattern guards stay code: `NaturalLanguageBridge/CommandGuards.cs`
is one ordered list of `CommandGuard(Name, Produces, TryParse)`, first match wins,
and `CommandFront.GuardedIntents` is computed from `Produces`.

`CommandRegistry.Validate(guardedIntents)` checks: no duplicate or `Unknown`
definition, a handler for every definition, help and a recognition source for every
shown definition, and `RecognisedByGuard` equal to the guarded intents both ways. A
test gates on it, and `Program.cs` runs `CommandRegistryCheck.Report(Console.Error)`
at startup: one `Command registry error: …` line per problem on stderr, then the tool
continues. Snapshot tests (`CodeGenerator.Tests/Snapshots/`, regenerate with
`UPDATE_COMMAND_SNAPSHOTS=1`) pin the mapper table, default rules, literal table,
help order, guard order and the AI corpus hash.

Each handler lives in its group file next to its definition and is the
definition's `Run`: `CommandOutcome Handle…(CommandExecutionContext ctx)`,
returning `Succeeded`, `NothingFound` or `Failed`. Its output goes to the active
collector through `Output.*`, so it returns only the outcome. Helpers that several
groups share are in `HandlerHelpers`. `CommandHandlingService` is dispatch only: it
builds the handler table from `CommandRegistry.All`, creates the context, and
`Run(...)` returns the `CommandResult` (#200, #201).

### How to add a command

1. Add a value to `IntentType` (`CodeGenerationEngine/Models/IntentType.cs`).
   Stores save intents by name, so the position does not matter.
2. Add one `CommandDefinition` to the right group file: `LiteralPhrases` and/or
   `VerbTargets`, `Help` with a unique `HelpOrder`, `Preview` if the batch review
   should name something, and the flags that apply.
3. Add the handler in the same group file and set it as the definition's `Run`.
   Return `CommandOutcome.NothingFound` for an empty but valid answer, `Failed` when
   the command could not be done, otherwise `Succeeded`; write output only through
   `Output.*`.
4. If the phrase needs a pattern guard, add a `CommandGuard` at the right place in
   `CommandGuards.cs` and an extractor case, and set `RecognisedByGuard = true`.
5. Regenerate the docs and the snapshots:
   `UPDATE_COMMAND_DOCS=1 UPDATE_MANUAL_APPENDIX=1 UPDATE_COMMAND_SNAPSHOTS=1 dotnet test CodeGenerator.Tests`
   (and `UPDATE_COMMAND_SNAPSHOTS=1 dotnet test CodeIntelligence.Tests` for the corpus),
   then check the diff. A changed corpus hash rebuilds every user's AI index once.

A simple verb–noun command touches three files (the enum, its group file, the
regenerated docs); one that needs a guard touches five.

## Runtime flow — discovery path (`build app:`)

![Discovery-path sequence](diagrams/discovery-path-sequence.svg)

<details>
<summary>Mermaid source</summary>

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant CLI as BuildAppCommand
    participant Src as DomainModelSourceFactory
    participant Oll as Ollama (local LLM)
    participant DDP as DomainDiscoveryPipeline
    participant NLE as NaturalLanguageEngine
    participant Seed as SeedEntityExtractor
    participant Topic as WikipediaTopicRecognizer
    participant Enrich as DomainEnricher
    participant Wiki as Wikipedia (store, or online API)
    participant Bun as Built-in domains

    User->>CLI: "build app: a library that lends books to members"
    CLI->>Src: Create(config, store installed?)
    CLI->>Src: Discover(description)
    Src->>Oll: probe /api/tags, then /api/chat
    alt Ollama answered with classes
        Oll-->>Src: candidate model
    else Ollama down, or it found nothing
    Note over Src,Bun: Store installed: the store, then the built-in domains.<br/>No store: the built-in domains, then online Wikipedia.
    Src->>DDP: Discover(description)
    DDP->>NLE: Analyze(description)
    NLE-->>DDP: SemanticResult
    DDP->>Seed: Extract seed entities (nouns, transaction verbs)
    DDP->>Topic: Recognize(seed names)
    Topic->>Wiki: fetch / cache lookup
    Wiki-->>Topic: article (or miss → not recognized)
    alt topic recognized
        DDP->>Enrich: harvest more entities/fields
        Enrich->>Wiki: fetch article content
    end
    DDP-->>Src: DiscoveryResult (topic + candidate model)
    Src->>Bun: Discover(description), when the source before it found nothing
    end
    Src-->>CLI: DiscoveryOutcome (source label, model, why it fell back)
    loop review
        CLI-->>User: print model
        User->>CLI: approve / add / remove / rename / field / why / cancel
    end
```

</details>

## Runtime flow — data path (`build app` with a source)

![Data-path sequence](diagrams/data-path-sequence.svg)

<details>
<summary>Mermaid source</summary>

```mermaid
sequenceDiagram
    actor User
    participant CLI as BuildAppCommand
    participant Inline as InlineDataSource / DataSourceInterview
    participant Reader as IDataSourceReader
    participant Norm as NormalizationAnalyzer / Plan
    participant Build as DataModelBuilder / TabularImport
    participant Scaf as AppScaffolder / SeedFileWriter

    User->>CLI: build app [: description] [from csv|txt|json|excel|sql &lt;loc&gt;]
    CLI->>Inline: parse the tail; if interactive and no inline source, ask
    Inline-->>CLI: DataSourceSpec (or NoData / Cancelled)
    Note over CLI: NoData → unchanged discovery path.<br/>Cancelled → generate nothing.

    CLI->>Reader: Read(spec)
    Reader-->>CLI: TabularTable[] (raw strings, columns typed from values)

    CLI->>Norm: Analyze each table, findings in one numbered list
    Norm-->>User: findings + [n] / n &lt;ids&gt; / [k] / [d] &lt;n&gt;
    User->>CLI: choice (piped runs apply nothing unless `normalize`)
    CLI->>Norm: Apply(chosen)
    Norm-->>CLI: rewritten tables + extracted child/parent entities

    CLI->>Build: Build(tables, chosen) + ToImportedData(tables)
    Build-->>CLI: CandidateDomainModel [Data] + ImportedData
    Note over Build: One DecisionRecord per applied split,<br/>so `why OrderItem` can answer for it.

    loop review
        CLI-->>User: print model
        User->>CLI: approve / add / remove / rename / field / why / cancel
    end

    User->>CLI: approve &lt;target&gt;
    CLI->>Scaf: Scaffold(model, …, importedData)
    Scaf-->>User: project path + Data/Seed/&lt;Class&gt;.json per seeded entity
```

</details>

The data path makes **no Wikipedia call**, so it is fast and works offline. Note
the ordering: seed files are written *after* the review loop, and `SeedFileWriter`
projects through each class's final property list — which is what makes every
review-loop edit absorbed automatically rather than needing its own handling.

## Inside the NaturalLanguageEngine

The engine runs seven ordered stages over a shared `AnalysisContext`; assembly
lives in [`EngineBuilder`](../NaturalLanguageEngine/Core/EngineBuilder.cs).

![NaturalLanguageEngine pipeline](diagrams/nle-pipeline.svg)

<details>
<summary>Mermaid source</summary>

```mermaid
flowchart LR
    text([English text]) --> n["1. Normalization<br/>(5)"]
    n --> t["2. Tokenization<br/>(10)"]
    t --> m["3. Morphology<br/>(20)"]
    m --> p["4. POS Tagging<br/>(30)"]
    p --> ph["5. Phrase Detection<br/>(40)"]
    ph --> dep["6. Dependency Parsing<br/>(45)"]
    dep --> sem["7. Semantic Analysis<br/>(50)"]
    sem --> result([SemanticResult:<br/>entities, relationships,<br/>intent, diagnostics])
```

</details>

## The browser pages and session scripts

Three pages are served from the CLI process itself, each by a host built on
`LoopbackHost` (Kestrel on a loopback port, a one-off token in the address, alive for
exactly one command): the **workflow page** (`BuildAppWebHost`, ten stages), the
**chat page** (`ChatWebHost`) and the **relationships page**. `CodeGenerator` therefore
builds under the Web SDK.

The chat page is one `ChatSession` per host, so two tabs see one conversation. It runs
commands one at a time, because the engine keeps static state (`ProjectManager`'s current
project, the session's current class). Each command runs inside a `CommandOutput`
capture scope, and the turn is built from its blocks (see *Command results*). Its tree
(`ProjectTree`) draws the registered projects, and Undo and Redo sit beside Send. A tab
closed and not replaced ends the session, so the console never waits on a page nobody
has open.

**Themes.** All the pages share one saved theme: `WorkflowThemeStore` reads and writes
`.codegen/workflow-theme.json` in the workspace (light, dark, high contrast, warm;
`WorkflowThemes.All`). The workflow page and the chat header (`ContextStrip.razor`) each
have a Theme drop-down that saves to it; the chat, validation and relationships pages put
`data-theme` on their root, and `chat.css` holds one token set per theme. After `load`
moves the workspace, the chat page reads the new workspace's theme. A change does not
repaint other open tabs until they reload. Text sizes come from a named scale
(`--fs-*` in `workflow.css`, rem steps in `chat.css`), every control has a visible 2px
focus outline, faint text is at least 4.5:1 in every theme, and the chat transcript is an
`aria-live` log. `AccessibilityStylesTests` and `FontSizeScaleTests` pin these rules.

**Session scripts** record and replay a session. `save session <file>` writes the commands
that worked and changed something to a `.cgs` file; `run <file>` replays it and puts the
workspace back if a line fails. A `build app` block cannot run in-process, since the
command reads its input in many places, so `ScriptBuildApp` starts a **child copy of the
tool** with the block's lines piped in, `PROJECTPATH` set and `CODEGEN_SCRIPT_STEP=1` in its
environment. A piped CLI exits 0 whatever happens, so success is read from the line it
prints (`Generated project at`), never from the exit code.

## The AI layer and phrase learning

`AiLayer` loads the ONNX model and opens `ai-index.db`. It builds the index itself at
startup, and again when the content hash of the phrase corpus it ships differs from what
was indexed; `ai reindex` forces it, and `ai status` says `REINDEX REQUIRED` when one is
due. Every reading is written to a decision log, which `ai why` explains. `ai mode` names
how unrecognized input is read; only `retrieval` works today. `ai disable` turns the layer
off, and the next start prints `AI: off (disabled - run 'ai enable')`. The corpus is
harvested from the command registry (`CorpusHarvester`: literal phrases, help entries,
default rules) and keeps only intents `CommandRegistry.IsSupported` accepts, so the AI
never offers an intent with no handler (`CreateService`, `CreateRepository`,
`CreateController` and `CreateApi` stay in the enum but are not commands).

The CLI also learns commands from use. When a line is not understood and the next line
works, `PhraseCandidates` records the pair in `.codegen/phrase-candidates.jsonl`; `show
learning` groups them for review. Nothing there changes what the tool understands. A phrase
ships only after a person copies it into `CodeIntelligence/Corpus/learned-phrases.tsv`
(embedded in the build) and the golden-set test still passes.

## Tests and CI

CI (`.github/workflows/ci.yml`) restores, builds and tests `SmartCodeGenerator.slnx` in
Release on `windows-latest`, with Git LFS checkout (the ONNX weights are in LFS) and
`-warnaserror`. Some tests compare a committed file with one generated from the code, and the
environment variables below regenerate them:

| Variable | Rewrites |
| --- | --- |
| `UPDATE_COMMAND_DOCS=1` | `docs/commands.md`, from `CommandRegistry.HelpEntries` (through `CommandDictionary`). |
| `UPDATE_MANUAL_APPENDIX=1` | The command appendix of the user manual, from the same entries. |
| `UPDATE_COMMAND_SNAPSHOTS=1` | The recognition snapshots in `CodeGenerator.Tests/Snapshots/` (mapper table, default rules, literal table, help order, guard order, batch previews) and `CodeIntelligence.Tests/Snapshots/corpus.txt`. |

Run them as `UPDATE_COMMAND_DOCS=1 dotnet test CodeGenerator.Tests`. The same help entries
feed the in-tool `help`, so the reference, the manual and the prompt cannot drift apart.

## Where things are written

| Location | Written by | Contents |
| --- | --- | --- |
| `<workspace>/<Project>/…` | CodeGenerationEngine | Generated `.csproj`, classes, validators. |
| `<workspace>/<Project>/DeletedClasses/` | CodeGenerationEngine | Classes moved there by `delete class`, timestamped, for `restore class`. |
| `<workspace>/deleted-classes.json` | CodeGenerationEngine | Which deleted class came from where (`DeletedClassRegistry`). |
| `<workspace>/<AppName><suffix>/…` | AppScaffolding | A runnable generated app: model classes, store, repositories, validators, and the target's front end. |
| `<workspace>/<AppName><suffix>/.codegen/generated-files.txt` | AppScaffolding | The files a generation wrote, with hashes (`GeneratedFilesManifest`), so a regeneration can remove what a renamed or removed class left behind without touching files you edited. |
| `<workspace>/<AppName><suffix>.Tests/` | AppScaffolding | The xUnit project written beside every generated app (`dotnet test` runs it). |
| `<workspace>/<AppName><suffix>/Data/Seed/` | AppScaffolding | `<Class>.json` per entity when the app was built from the user's own data — registered as copied-to-output content and loaded by the generated seeder on first run. |
| `<workspace>/.codegen/validation-rules.json` | CodeGenerationEngine | The validation rules, rewritten by `ValidationRuleFile` after each add or remove. |
| The path you give after `from` | none | A data source (a CSV, text, JSON or Excel file, or a SQL Server connection) is **read in place**; nothing is copied or changed, and only the seed rows reach the generated app. |
| `<workspace>/.dd-cache/` | DomainDiscovery | Cached Wikipedia article content, when discovery reads the online API. |
| `<workspace>/.codegen/learned.json` | CodeGenerationEngine | Learned command signatures and how often each worked (`LearnedIntentStore`; `show learning`, `reset learning`). Intents are stored by name (`IntentJson`); rows from older versions that hold numbers are dropped. |
| `<workspace>/.codegen/phrase-candidates.jsonl` | CodeGenerationEngine | Each line that was not understood, paired with the next command that worked (`PhraseCandidates`). |
| `<workspace>/.codegen/phrase-candidates.tsv` | CodeGenerationEngine | The same pairs grouped for review, written by `show learning`. |
| `<workspace>/.codegen/app-profile.json` | CodeGenerator | The customization answers an interactive `build app` offers back next time (`CustomizationDefaults`). |
| `<workspace>/.codegen/build-in-progress.json` | CodeGenerator | The unfinished workflow-page build, saved after every change so the next `build app` can resume it (`BuildSnapshotStore`). |
| `<workspace>/.codegen/workflow-theme.json` | CodeGenerator | The theme chosen on the workflow page or in the chat header; the chat, validation and relationships pages use it too (`WorkflowThemeStore`). |
| `<workspace>/<name>.cgs` | CodeGenerator | A script written by `save session` and read by `run`; the name is resolved against the workspace (`ScriptPath`). |
| `<workspace>/.codegen_history` | CodeGenerator | Command history, one command per line. |
| `%TEMP%\codegen_undo_*` | CodeGenerationEngine | The shadow copy `UndoJournal` keeps of what a command changed, for `undo` and `redo`, for the session. |
| `%TEMP%\codegen_snapshot_*` | CodeGenerationEngine | The pre-`batch` snapshot `WorkspaceSnapshot` restores when a batch fails. |
| `%ProgramData%\SmartCodeGenerator\Wikipedia\enwiki-full.db` | WikipediaDumpImporter, WikipediaUpdateService | The local Wikipedia store, with `update-status.json` beside it. A `StorePath` in `discovery.json` — the program's own, or the shared `%ProgramData%\SmartCodeGenerator\discovery.json` — moves it. |
| Beside the executable | CodeGenerator, CodeIntelligence | `ProjectManager.dat` (the project registry), `intents.json`, `ai.json` (AI settings) and `ai-index.db` (the AI phrase index and its decision log). `intents.json` stores intents by name; a file from an older version that holds numbers is rebuilt from the registry's default rules, with the old file kept as `intents.json.bak` and a one-time warning. |

The workspace root defaults to the current directory and can be overridden with
the `PROJECTPATH` environment variable — see the [root README](../README.md).
