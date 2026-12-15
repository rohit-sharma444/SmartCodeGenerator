# Improve round 4: culture-safe code and numbers that cannot throw

Date: 2026-12-15. Status: design and record; decisions made by me as Rohit asked ("whatever is
logical and reasonable"). Branch: `improve/round-4`.

## How the improvements were found

Rounds 1-3 (PRs #209-#211) covered start time, regex compilation, dead code, the "did you mean"
budget and CSV import speed, so this round looked elsewhere:

1. **Analyzer sweep.** A temporary `.editorconfig` raised 31 globalization, reliability and
   performance rules (CA13xx, CA18xx, CA2016, ...) to warnings for one Release build. In product
   code (tests excluded) it reported 28 x CA1310 (culture-aware `StartsWith`/`EndsWith`),
   3 x CA1304 + 2 x CA1311 (`ToLower()`/`ToUpper()` with the current culture), 1 x CA1309,
   1 x CA2016 (a `CancellationToken` not passed on) and 72 x CA1305.
2. **Culture facts measured on this machine (.NET with ICU):** in `tr-TR`, `"INTJ".ToLower()` is
   `"ıntj"` and `'i'` upper-cases to `'İ'`; in `sv-SE` and `fi-FI` the negative sign is U+2212
   (`−`), not `-`; `fa-IR`, `ar-SA` and `th-TH` use non-Gregorian calendars (year 1405, 1448, 2569).
3. **Locale probes.** The method from PR #209 (a temporary `[ModuleInitializer]` in each test
   project that sets the culture from `PROBE_CULTURE`) was run with the full suite in `sv-SE`
   and `tr-TR`, in a separate worktree of unchanged `main`. Results: see "Probe results" below.
4. **Reading the CA1305 list** showed `int.Parse` on regex groups `(?<n>\d+)` in the validation
   rule parsers. `\d` matches any run of digits, including too many and non-ASCII ones.

## Defects and changes

### 1. Validation rule numbers can throw out of the parser (proved RED)

`Name must be at least 99999999999 characters` threw `OverflowException` out of
`ValidationRuleCatalog.ParseOne`; `Name must be exactly ٣ characters` threw `FormatException`
(`\d` matches Arabic-Indic digits, `int.Parse` refuses them). The same for the decimal rules
with a 32-digit number. 10 of 11 new test cases failed before the change.

A rule `Born must be at least 5000 years ago` parsed, and the generated `Validate()` then threw
`ArgumentOutOfRangeException` from `DateTime.Today.AddYears(-5000)` at run time.

**Change:** a small `RuleNumber.TryInt` / `TryDecimal` (invariant culture, ASCII only) used by
all seven parsers; a number that does not fit is "not understood", so the parser returns false
and the user gets the normal "could not understand" path. Relative dates are limited to
1,000 years and 365,000 days, values the generated code can always compute.

**Why not change `\d` to `[0-9]`:** `TryParse` covers both overflow and non-ASCII digits in one
place, and keeps the 100+ regexes unchanged.

### 2. Identifier case depends on the user's culture (proved RED)

- `ClassNameValidator` lower-cased with the current culture: in `tr-TR`, `Int` became `ınt`, so
  the keyword check accepted a name it refuses in English.
- `MethodValidator.NormalizeMethodName("item")` gave `İtem` in `tr-TR`: a non-ASCII method name
  in the user's code.
- `PosTagger.Map` lower-cased lexicon tags with the current culture (hardening only: the shipped
  tags are lower-case).

**Change:** `ToLowerInvariant` / `ToUpperInvariant`. Tests set `tr-TR` and assert English results.

### 3. Culture-aware prefix and suffix checks on code and words

28 `StartsWith("...")`/`EndsWith("...")` calls on type names, comment prefixes and English word
endings (the two stemmers, `PosTagger`, `CommandEntityExtractor`, `MethodBodyGenerator`,
`RoslynClassGenerator`) used culture-aware comparison. They mean an exact character match.

**Change:** `StringComparison.Ordinal`. Ordinal is also the faster comparison; the stemmers run
for each word of each sentence.

### 4. Small reliability items

- `IncrementalUpdater` read the download stream without the `CancellationToken` (CA2016), so a
  cancel waited for the stream; now passed on.
- `FixSession` named its backup folder with the current calendar (`fa-IR` gives year 1405);
  now invariant culture.
- `CommandLineEditor` history compare made explicitly ordinal (CA1309; behaviour unchanged).

### 5. Guard so the defects do not come back

`.editorconfig` raises CA1304, CA1309, CA1310, CA1311 and CA2016 to **warning** for product code.
CI builds with `-warnaserror`, so a new culture-aware call fails CI. Test projects set them to
`none`: tests use fixed English fixtures. Checked: a temporary `s.StartsWith("ab")` in
`CodeGenerationEngine` failed the `-warnaserror` build with CA1310.

**Not enforced: CA1305** (72 product sites). Most are `int` values in report text, where every
culture gives the same digits. Raising it would add `CultureInfo.InvariantCulture` to 72 lines for
little gain. Any CA1305 site that the probes show to be a real defect is fixed by hand instead.

## Probe results

(Filled in when the `sv-SE` and `tr-TR` probe runs finish.)

## Out of scope

- The other analyzer counts (CA1307 x 2,600, CA1861 x 445, CA1859, CA1822, ...) are style or
  micro-performance on cold paths; no measured gain.
- Faster tests (200 tests that run `dotnet build`, 94 % of CodeGenerator.Tests time): still a
  bigger design change, recorded in round 3, not started.
