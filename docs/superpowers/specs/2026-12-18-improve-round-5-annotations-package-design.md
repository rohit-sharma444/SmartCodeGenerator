# Improve round 5 — stop adding a package .NET 10 already has

Date: 2026-12-18. Branch: `improve/round-5`.

## How it was found

One timed run of `CodeGenerator.Tests` (Release, 5,309 tests, 19 min wall clock, 8,075 s of
summed test time). 223 tests that take more than 5 s are 96 % of that time. The slowest classes
are `GeneratedProjectBuildTests` (3,273 s), `IncrementalScaffolderTests` (1,052 s) and
`GenerateFixTests` (936 s).

`IncrementalScaffolderTests` runs no `dotnet build`, yet each test took about 60 s in the
parallel run and 18 s alone. A throwaway probe that timed every `ProcessRunner.Run` call showed
where one `AppScaffolder.Scaffold` of a two-class WPF app spends its 8.7 s:

| Process | Time |
|---|---|
| `dotnet new wpf` | 1.8 s |
| `dotnet add <app> package System.ComponentModel.Annotations` | 2.3 s |
| `dotnet new xunit` (the companion test project) | 1.9-2.2 s |
| `dotnet add <tests> package System.ComponentModel.Annotations` | 2.2-2.7 s |
| everything else (all generated files) | 0.4 s |

An add (`IncrementalScaffolder.Add`) scaffolds again in a temporary folder, so it pays the same.

## The defect

`DotNetProjectFactory.CreateProject` runs `dotnet add package System.ComponentModel.Annotations`
on every project it creates: `create project`, the app of `build app:` and its test project.

- On `net5.0` and later (and `netcoreapp3.x`), `System.ComponentModel.DataAnnotations` is part
  of the shared framework. The package (5.0.0, a .NET Standard shim) adds nothing. Checked: a
  `net10.0` WPF project and a `net10.0` xUnit project with no package reference compile
  `[Required]`, `[StringLength]`, `[Range]` and `Validator.TryValidateObject` with 0 warnings.
- `dotnet add package` without a version asks nuget.org for the latest version. It costs
  2.2-2.7 s each time, and with no network it fails and prints a warning on a project that
  needed nothing.
- The 2026-07-08 WPF scaffolding spec listed this call as "pre-existing, not touched", and the
  SDD progress notes called the test project's copy "unneeded". Nobody came back to it.

`ProjectFileUpdater.Update` (on `create class`, when the code has `[Required]`) has the same
rule: it writes a `PackageReference` to the package into the user's project file, whatever the
project's framework is. It starts no process, but the next restore downloads a package that a
`net10.0` project does not need.

## Change

1. **`TargetFrameworks.HasDataAnnotationsBuiltIn(string tfm)`** (new, `CodeGenerationEngine.Helper`).
   True for `netcoreapp3.0`/`3.1` and for `netN.M` with N >= 5, with or without a platform part
   (`net10.0-windows`). False for `netstandard*`, `netcoreapp1.x`/`2.x`, .NET Framework
   monikers (`net48`, `net472`: no dot) and anything it cannot read. Unknown means "add", which
   is the behaviour before this change.
2. **`DotNetProjectFactory.CreateProject`** runs `dotnet add package` only when the requested
   framework does not have the types built in. `create project X` with the default `net10.0`
   and every `build app:` project (app and tests) skip it.
3. **`ProjectFileUpdater.Update`** adds the reference only when the project file names its
   framework(s) in `<TargetFramework>` / `<TargetFrameworks>` and at least one of them lacks the
   types. A project file that names no framework (for example one set in
   `Directory.Build.props`) still gets the reference, as before.

### Decisions (made without asking, as he said)

- **Keep the package for old frameworks** instead of removing it everywhere. `create project X
  framework netstandard2.0` can still use `[Required]` with no extra step.
- **Do not add `--no-restore` to `dotnet new`.** Measured at 0.25-0.35 s per project, and it
  would leave `create project` output unrestored in an IDE. `--no-update-check` gave nothing
  (920 vs 940 ms).
- **Do not change existing projects.** A project that already has the reference keeps it: the
  change only stops new ones being written.
- **The test project stays registered** in the CLI project registry. That is a separate UX
  question, not a speed or correctness defect.

## Tests

- `TargetFrameworksTests`: a table of monikers and the expected answer.
- `ProjectFileUpdaterTests`: the "package is added" and "not added twice" tests move to a
  `netstandard2.0` project; new tests: a `net10.0` project and a `net10.0-windows` project with
  `[Required]` code get no reference; a project file with no framework still gets it;
  `TargetFrameworks` with one old framework gets it.
- `SourceFidelityEditTests` (tab-indented project): the "only that line is added" check moves to
  `netstandard2.0`; on `net10.0` the file stays byte-identical.
- `DotNetProjectFactory`: a test that a created `net10.0` console project has no
  `System.ComponentModel.Annotations` reference (real `dotnet new`, Integration category).
- All `GeneratedProjectBuildTests` still compile every target with validation, which proves the
  generated validators do not need the package.

## Measure after

The same probe (`ScaffoldTimingProbe`, deleted before the PR) and one full timed run of
`CodeGenerator.Tests`, compared with the 19 m 3 s above.

Results (2026-12-18, same machine):

| Measure | Before | After |
|---|---|---|
| One WPF scaffold (app + tests) | 8.7 s | 3.6-4.8 s |
| One incremental add | 9.5-11.2 s | 4.1 s |
| `CodeGenerator.Tests` wall clock | 19 m 3 s (alone) | 11 m 15 s (beside the other 4 test projects) |
| `CodeGenerator.Tests` summed test time | 8,075 s | 4,655 s |
| `GeneratedProjectBuildTests` | 3,273 s | 1,991 s |
| `IncrementalScaffolderTests` | 1,052 s | 470 s |

Full solution: 7,267 tests, 0 failed; Release build with `-warnaserror`: 0 warnings.

## Out of scope

- Fewer real `dotnet build` runs in `GeneratedProjectBuildTests` (shared generated apps): still
  the larger design change recorded in round 3.
