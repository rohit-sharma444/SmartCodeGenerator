# Improve round 6 — an add to an existing app without `dotnet new`

Date: 2026-12-18. Branch: `improve/round-6`. Follows round 5 (PR #213).

## How it was found

After round 5, one scaffold is about 4 s, and almost all of it is two `dotnet new` runs (the app
and its xUnit project). `IncrementalScaffolder.Add` ("add to an existing app") scaffolds the app
twice in a staging folder (`C:\cg-t\<id>\b`, then a copy in `a`) and compares the two. The
first of those generates starts from an empty folder, so it runs `dotnet new` twice, although
the app and its tests are already on disk.

A throwaway probe (scaffold `Customer`, `Order`, then time an add of `Supplier`, one test at a
time) and temporary timers per step and per file gave:

| Target | Add before | Where the time went |
|---|---|---|
| WPF | 3.8 s | two `dotnet new` |
| Web API | 4.0 s | two `dotnet new` |
| Blazor | 7.4 s | two `dotnet new`, and 1.5 s in `Copy` reading the template's `wwwroot/lib` |

In `Copy`, every staged file is read as text three times (staged, baseline, disk). A Blazor app
holds 8.7 MB of Bootstrap that no add changes. The first read of each fresh copy was slow
(276 ms for `bootstrap.bundle.js`, 250 KB) because Windows real-time protection, which is on,
scans it.

## Changes

1. **Seed the baseline from disk.** Before the first staging generate, copy the app folder and
   its `<App>.Tests` folder (without `bin`/`obj`, as `CopyFolder` already does) into the
   staging root. Their project files are there, so `AppScaffolder.Scaffold` reuses them and
   runs no `dotnet new`. If a folder is not on disk (the tests were deleted), nothing is copied
   and the generate creates it, as before.
   - Why the result is the same: both generates start from the same files, so the files that
     differ between them are still only what the new classes bring. `Scaffold` already runs
     over an existing project in the second generate. The `dotnet new` outputs
     (`launchSettings.json` and its random ports) are now the user's own in both, so they never
     differ.
   - `GeneratedProjectPath.TestFolder` / `TestProjectName` are the one definition of the test
     project's place; `AppScaffolder` uses `TestProjectName` too.
2. **Skip files the second generate did not touch.** The copy from the baseline to the staged
   root stamps both copies of each file with one fixed time (2000-01-01 UTC). In `Copy`, a file
   whose staged and baseline copies have the same size and both still have that time is left
   without being read: `IncrementalFiles.Decide` gives `Leave` for the same content in both
   generates in every case. A file with any other time is compared byte for byte first, and
   only a difference goes on to the text path. `*.Custom.cs` stubs always go the full way,
   because their `Leave` path reports an outdated hook.

### Decisions (made without asking, as he said)

- **A fixed stamp, not the copied time.** Windows file times can be as coarse as 15 ms, and the
  copy of a small app can be faster than that, so a rewrite could keep the old time. A write
  always sets "now", never 2000-01-01, and the generator never sets a time itself. The idea of
  a (size, time) stamp as proof of "unchanged" is already in `UndoJournal`.
- **The user's own files are copied into staging too.** Copying only the files we know
  `dotnet new` writes would need a list per template, and a missed file (for example the Web
  API `Program.cs` that the add merges lines into) would break the add quietly. The cost is a
  copy of the app's files without build output, measured above.
- **The first `build app:` still runs `dotnet new` twice.** That is the template's own cost
  and it gives the user a current, restored project.

## Tests

- All add tests pass unchanged: `IncrementalScaffolderTests`, `GenerateAddOnlyTests`,
  `OutdatedCustomStubTests`, `RenamedFieldsKeepTheirDataTests`, `BuildAppAddCommandTests`,
  `BuildAppWorkflowCommandTests` and every `GeneratedProjectBuildTests` case that adds a class
  and then runs a real `dotnet build` (127 tests).
- The probe wrote the same file list for every target before and after.
- New: `An_add_leaves_the_users_own_files_in_the_app_and_its_tests_alone`. The user's own class,
  test file and an edit to the test `.csproj` are now in both generates; none is written or
  reported, and the new class arrives. Note: it also passes on the old code and on a mutant that
  seeded only the second generate, because `Decide` never writes a file equal to the copy on
  disk. It documents that guarantee; it is not a RED test for the speed change.

## Measure after

| Target | Add before | Add after |
|---|---|---|
| WPF | 3.8 s | 0.44-0.55 s |
| Web API | 4.0 s | 0.21-0.31 s |
| Blazor | 7.4 s | 0.50-0.52 s |

Full solution: 7,268 tests, 0 failed; Release build with `-warnaserror`: 0 warnings.
`CodeGenerator.Tests`: 10 m 40 s wall (11 m 15 s after round 5), 4,409 s summed (4,655 s).
`IncrementalScaffolderTests` 470 -> 294 s. The suite gains little because most tests pay for
the first scaffold, which still runs `dotnet new`; the gain is for the user's add.

## Out of scope

- The two `dotnet new` runs of a first scaffold (about 4 s). Writing the project files without
  the templates would freeze package versions that the SDK now keeps current.
- Real `dotnet build` runs in `GeneratedProjectBuildTests` (1,991 s summed after round 5).
