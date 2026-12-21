# Search and Install Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One search box on the Installed tab that also finds apps to install (Homebrew, Chocolatey, npm), installs ticked ones as a logged run, and on macOS asks for the admin password when an installer needs it.

**Architecture:**
- **Core:** each `PackageManager` gets `SearchAsync` and `BuildInstallStep`, built on pure parsers; `PackageInventory.SearchAsync` reports per manager; `MaintenanceEngine.InstallAsync` mirrors `UninstallAsync`.
- **Password prompt:** Homebrew's `SUDO_ASKPASS` support, with Sweepbox's own executable in an askpass mode as the helper.
- **Desktop:** the Installed tab gains a debounced online search, an "Available to install" section, and an Install button that shares the confirmation dialog.

**Tech Stack:** .NET 10 (SDK 10.0.301), Avalonia 12.2, CommunityToolkit.Mvvm, xUnit 2, System.Text.Json.

**Spec:** `docs/superpowers/specs/2026-12-21-search-and-install-design.md`. Read it in full, including "Administrator password prompt (macOS)" and "Calls made after the builder review", which are binding.

## Global Constraints

- **Results:** at most **20** per manager per search.
- **Online search** starts at **2** characters after **600 ms** without typing. A newer search, clearing the box, a reload or Dispose cancels it.
- **Search probe timeout:** **20 s**. Install steps use `StepTimeoutMinutes`.
- **Package names offered and installed** must pass `PackageNames.IsSafe`:
  - letters, digits and `. _ - + @`;
  - `/` only for Homebrew taps (`user/tap/name`, at most 2 slashes) and npm scopes (`@scope/name`, 1 slash);
  - not starting with `-`;
  - no `..` segment;
  - at most 214 characters.
- **Search term:** a leading `-` is stripped; `/x/` becomes `x`; over 100 characters or containing control characters, it isn't searched. npm gets `--` before the term.
- **Already installed** means the same manager, kind and name (case-insensitive for `choco`). For `choco`, `X.install`/`X.portable` count as installed when `X` is.
- **`RunTrigger.Install`** is excluded from `LatestMaintenance` and keeps `EngineStatus.LastRun`, exactly like `Uninstall`.
- **Password prompt (macOS):**
  - `SUDO_ASKPASS` = `Environment.ProcessPath`, plus `SWEEPBOX_ASKPASS=1` and `SWEEPBOX_ASKPASS_REASON=<step description>`.
  - Set only when `CommandSpec.AllowPasswordPrompt` is true, the OS is macOS and the step is a Homebrew step.
  - The engine sets that flag only when `MaintenanceEngine.PasswordPromptsAllowed` is true (the GUI sets it; `--run` and `--dry-run` don't) and the trigger is `Install`, `Uninstall` or `Manual`. Never for `Scheduled`.
- **Askpass window, exact text:**
  - title `Sweepbox needs your administrator password`;
  - line `To: <reason>`;
  - masked password box;
  - buttons **Cancel** (default, and Esc) and **OK**.
  - Times out after **2 minutes** (exit 1).
  - OK prints the password and `\n` to stdout and exits 0. It's never logged; no Trace call may include the input.
- **UI text, exact:**
  - section `Available to install`
  - progress `Searching…`
  - failure `Couldn't search <manager display name>`
  - row flag `asks for your password`
  - npm note `library – adds no command`
  - button `Install selected ({n})`
  - dialog title `Install these packages?`
  - dialog note `Installing runs each package's own install scripts. Only install what you trust.`
  - Chocolatey UAC note, as uninstall's
  - notifications `Install failed` / `Install finished`
- **Sources shown per line:**
  - `Homebrew app`, `Homebrew tool`, or `Homebrew tool from <tap>` for a tap-qualified name;
  - `npm · published by <username>`, or just `npm` when there's no publisher;
  - `Chocolatey community package`.
- **Repo rules (AGENTS.md):**
  - `TreatWarningsAsErrors`; 0 warnings on both Desktop targets.
  - Core starts processes only via `ICommandRunner`.
  - Tests never start a real package manager.
  - Never run `--run` or install anything on the machine.

## Review Focus

1. **Typing quickly** must not pile up searches or show stale results for an old term. Task 7 uses a generation guard and cancellation; Task 5 tests that cancellation propagates.
2. **A search term like `--help`, `-rf` or `/.*/`** must never reach a manager as an option or regex. Tested in Task 1 (`SearchTerm.Clean`) and Task 2 (the probe arguments use the cleaned term).
3. **One unknown name in the batched `brew info`** must not drop all descriptions. Task 2 retries without the named unknown.
4. **A cask that's already installed by the user** (`zoom`) must not appear under Available. The matching lives in `AvailableFilter.Exclude` (Core, Task 1, tested there) and Task 7 applies it to every result batch.
5. **A scheduled run or `--run`** must never show a password window. Tested in Task 6 (the engine flag rules).

---

### Task 1: Core primitives: AvailablePackage, safe names, search terms, RunTrigger.Install, filtering

**Files:**
- Create: `src/Sweepbox.Core/Managers/AvailablePackage.cs`, holding `AvailablePackage`, `PackageNames`, `SearchTerm` and `AvailableFilter`.
- Modify: `src/Sweepbox.Core/Engine/RunReport.cs` (`RunTrigger.Install`, appended last), `RunHistoryStore.cs` (`LatestMaintenance` excludes `Install`), `MaintenanceEngine.cs` (the `LastRun` rule covers `Install` as well as `Uninstall`, through a helper `static bool IsMaintenance(RunTrigger t)`).
- Test: create `tests/Sweepbox.Tests/SearchTests.cs`; extend `EngineTests.cs`.

**Interfaces (produced):**
- `public sealed record AvailablePackage(string ManagerId, string Name, string? Description, PackageKind Kind, bool MayNeedPassword = false, string? Publisher = null);`
- `public static class PackageNames { public static bool IsSafe(string name); }`
- `public static class SearchTerm { public static string? Clean(string? raw); }`. It returns null when the term must not be searched.
- `public static class AvailableFilter { public static IReadOnlyList<AvailablePackage> Exclude(IReadOnlyList<AvailablePackage> found, IReadOnlyList<InstalledPackage> installed); }`

- [ ] **Step 1: Write the failing tests:**
  - `IsSafe`:
    - accepts `zoom`, `visual-studio-code`, `@angular/cli`, `homebrew/cask-fonts/font-x`, `c++` and `7zip.install`;
    - rejects `-rf`, `a b`, `../x`, `x/../y`, `a\u0007`, `/abs`, a 215-character name and `a/b/c/d`.
  - `Clean`:
    - `"  zoom "` → `"zoom"`
    - `"--help"` → `"help"`
    - `"/zo+m/"` → `"zo+m"`
    - `"z"` → `"z"` (the length rule lives in the UI)
    - a 101-character term → null
    - `"a\nb"` → null
    - `""` → null
  - `Exclude`:
    - the installed brew cask `zoom` removes an available cask `zoom`, but not a formula `zoom`;
    - installed choco `Git` removes available `git` and `git.install`;
    - npm `@angular/cli` matches exactly.
  - `EngineTests`:
    - an `Install` run, like the existing uninstall test, doesn't replace `LastRun` or move `NextRunAt`;
    - `LatestMaintenance` skips it.
- [ ] **Step 2: Run** `dotnet test Sweepbox.slnx --filter "FullyQualifiedName~SearchTests|FullyQualifiedName~EngineTests"`. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the full suite** with `dotnet test Sweepbox.slnx -c Release -p:RestoreLockedMode=true`. Expected: pass, 0 warnings.
- [ ] **Step 5: Commit:** "Add search and install primitives and the Install run trigger".

### Task 2: Homebrew search and install step

**Files:** modify `src/Sweepbox.Core/Managers/BrewManager.cs`; create `src/Sweepbox.Core/Managers/BrewSearch.cs` (the parsers). Test: `SearchTests.cs`.

**Interfaces:**
- Consumes: Task 1, plus the existing `ProbeAsync`/`MeasureProbeAsync`, `Env` and `PackageManager`.
- Produces:
  - `public virtual Task<IReadOnlyList<AvailablePackage>> SearchAsync(ICommandRunner runner, string executable, string term, int limit, CancellationToken ct)` on `PackageManager`, with an empty default.
  - `public virtual CommandSpec BuildInstallStep(AppSettings settings, string executable, AvailablePackage package)` on `PackageManager`, throwing `NotSupportedException` by default.
  - `internal static IReadOnlyList<string> BrewSearch.ParseNames(IEnumerable<string> lines, int limit)`, which keeps only safe names and skips blank and `==>` lines.
  - `internal static IReadOnlyDictionary<string, (string? Desc, bool MayNeedPassword)> BrewSearch.ParseInfo(string json)`, which reads `casks[]` and `formulae[]`. `MayNeedPassword` is true for a cask whose `artifacts` list has an entry with a `pkg` or `installer` key.
  - `internal static string? BrewSearch.UnknownName(IEnumerable<string> lines)`. It parses `No available formula with the name "x"`, `No available cask with the name "x"` and `Cask 'x' is unavailable`.
- **`SearchAsync`:**
  1. Probe `search --cask <term>` and `search --formula <term>` (20 s, `Env`).
  2. Take up to `limit` names from each.
  3. Run one `info --json=v2 --cask <names>` and one `--formula <names>` call. If one fails and `UnknownName` names a requested name, drop that name and retry once; if it still fails, return no descriptions.
  4. Kinds are `Cask` / `Formula`; `ManagerId` is `"brew"`.
  5. A failed search probe throws `InvalidOperationException` with the probe's message. The inventory turns it into a per-manager error.
- **`BuildInstallStep`:** `install --cask <name>` / `install --formula <name>`, with `Env`, described as `Install <name>`. It throws `ArgumentException` when `!PackageNames.IsSafe(name)`.

- [ ] **Step 1: Write the failing tests:**
  - `ParseNames` with a header line, a blank line and an unsafe name.
  - `ParseInfo` from fixtures shaped like `brew info --json=v2` for:
    - zoom: `artifacts` `[{"uninstall":[…]},{"pkg":["x.pkg"]}]`, `desc` "Video communication…" → `MayNeedPassword` true;
    - visual-studio-code: `app`/`binary` → false;
    - formula wget: `desc` "Internet file retriever".
  - `UnknownName` for all three message shapes.
  - `SearchAsync` with `FakeRunner.ProbeAnswers`:
    - casks and formulae are merged and descriptions applied;
    - the cleaned term is passed through;
    - the info retry drops an unknown name: the first info call has `ProbeExitCodes` 1 and output naming `stale`.
  - Install arguments for a cask and a formula; an unsafe name throws.
- [ ] **Step 2: Run** `dotnet test Sweepbox.slnx --filter "FullyQualifiedName~SearchTests"`. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the full suite.** Expected: pass.
- [ ] **Step 5: Commit:** "Search Homebrew and build its install steps".

### Task 3: npm search, install step, and library check

**Files:** modify `src/Sweepbox.Core/Managers/NpmManager.cs`. Test: `SearchTests.cs`.

**Interfaces:**
- Produces:
  - `internal static IReadOnlyList<AvailablePackage>? NpmManager.ParseSearch(string text, int limit)`.
    - It finds the first `[` and reads one balanced JSON array from there with `Utf8JsonReader` (or `JsonDocument` on a substring found by bracket matching that respects strings).
    - It returns null when there's no valid array.
    - Fields: `name`, `description` (optional), `publisher.username` (optional, into `Publisher`).
    - It keeps only safe names and skips protected names (`npm`, `corepack`).
  - `public Task<bool?> NpmManager.AddsCommandAsync(ICommandRunner runner, string executable, string name, CancellationToken ct)`. It probes `view <name> bin --json`: an object or string with content means true, `{}`, empty or `undefined` means false, and a probe failure means null.
- **`SearchAsync`:** probe `search --json --searchlimit=<limit> -- <term>` (20 s, `Env`); null from the parser throws `InvalidOperationException`.
- **`BuildInstallStep`:** `install --global <name>`, `Env`, `Install <name>`, with the safe-name check.

- [ ] **Step 1: Write the failing tests:**
  - `ParseSearch` with:
    - leading blank lines;
    - an array of 2 objects, one without a description;
    - a trailing `npm warn something [x]` line;
    - a `[]` result.
  - Protected and unsafe names dropped.
  - `AddsCommandAsync` with `{"eslint":"bin/eslint.js"}` → true, `{}` → false, exit code 1 → null.
  - Install arguments.
- [ ] **Step 2: Run** the SearchTests filter. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the full suite.** Expected: pass.
- [ ] **Step 5: Commit:** "Search npm, check for commands, and build its install steps".

### Task 4: Chocolatey search and install step

**Files:** modify `src/Sweepbox.Core/Managers/ChocoManager.cs`. Test: `SearchTests.cs`.

**Interfaces:**
- Produces `internal static IReadOnlyList<AvailablePackage> ChocoManager.ParseSearch(IEnumerable<string> lines, int limit)`.
  - Lines are `id|version`.
  - It drops protected names via the existing `IsProtectedName`, and `X.install`/`X.portable` when `X` is also present.
  - It keeps only safe names, up to `limit`.
- **`SearchAsync`:** probe `search <term> --limit-output --by-id-only --page-size=<limit>` (20 s). Kind is `PackageKind.Package`, as for npm.
- **`BuildInstallStep`:** `install <name> --yes --no-progress --limit-output`, with `Elevate = settings.Choco.ElevateWithUac`, `Install <name>` and the safe-name check.

- [ ] **Step 1: Write the failing tests:** `ParseSearch` with `git|2.47`, `git.install|2.47`, `chocolatey|2.4`, `chocolatey-core.extension|1`, `7zip.portable|24` and a junk line → `git`, `7zip.portable`. Also the install arguments and elevation.
- [ ] **Step 2: Run** the SearchTests filter. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the full suite.** Expected: pass.
- [ ] **Step 5: Commit:** "Search Chocolatey and build its install steps".

### Task 5: Inventory search, engine install, AppServices

**Files:** modify `PackageInventory.cs`, `MaintenanceEngine.cs` and `src/Sweepbox.Desktop/Services/AppServices.cs`. Test: `InventoryTests.cs`, `EngineTests.cs`.

**Interfaces:**
- Produces `public Task PackageInventory.SearchAsync(string term, Action<string, IReadOnlyList<AvailablePackage>, string?> onManagerResults, CancellationToken ct)`. Its arguments are the manager id, the results and the error message or null.
  - It resolves the runner once, then walks every supported manager whose executable resolves, enabled or not, in order.
  - It cleans the term with `SearchTerm.Clean`, and does nothing if that returns null.
  - It uses `limit` 20, reports per manager, and turns a non-cancellation exception into an empty result plus the exception message. Cancellation propagates.
- Produces `public Task<RunReport?> MaintenanceEngine.InstallAsync(IReadOnlyList<AvailablePackage> packages, Action? onStarted = null)`.
  - It mirrors `UninstallAsync`: `RunTrigger.Install`, one step per package via `BuildInstallStep`, skipping and tracing unsafe names, `ArgumentException` on an empty list, and null when busy.
- Produces `public Task<RunReport?> AppServices.InstallAsync(IReadOnlyList<AvailablePackage> packages, Action? onStarted = null)`. `Notify` maps `Install` to `Install failed` / `Install finished`, with a body naming the failed packages, like uninstall.

- [ ] **Step 1: Write the failing tests:**
  - `Search_reports_each_manager_and_isolates_failures`: two managers, one throwing.
  - `Search_skips_an_unsearchable_term`: `"\n"` makes no probes.
  - `Search_propagates_cancellation`.
  - `Install_runs_one_step_per_package_and_continues_after_a_failure`.
  - `Install_returns_null_while_another_run_is_in_progress`.
  - `Install_skips_unsafe_names`.
- [ ] **Step 2: Run** the InventoryTests and EngineTests filters. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the full suite and build.** Expected: pass, 0 warnings.
- [ ] **Step 5: Commit:** "Search across managers and run installs through the engine".

### Task 6: Administrator password prompt (macOS)

**Files:**
- Modify: `src/Sweepbox.Core/Running/CommandSpec.cs` (`public bool AllowPasswordPrompt { get; init; }`), `ProcessCommandRunner.cs`, `MaintenanceEngine.cs` (`public bool PasswordPromptsAllowed { get; set; }`, and the flag rule applied to Homebrew steps).
- Modify: `src/Sweepbox.Desktop/Program.cs` (askpass mode before anything else), `App.axaml.cs` or `AppServices` (set `PasswordPromptsAllowed = true` in the GUI only).
- Create: `src/Sweepbox.Desktop/Views/PasswordWindow.axaml(.cs)` and `src/Sweepbox.Desktop/Services/AskPass.cs` (the mode's entry point).
- Test: `EngineTests.cs`; new `tests/Sweepbox.Tests/RunnerEnvironmentTests.cs` for the pure helper below.

**Interfaces:**
- Produces `internal static IReadOnlyDictionary<string, string> ProcessCommandRunner.PasswordPromptEnvironment(CommandSpec spec, string? processPath, bool isMacOS)`. It returns the three variables when `spec.AllowPasswordPrompt && isMacOS && processPath is not null`, otherwise empty. `RunAsync` merges them into the non-elevated start.
- **Engine rule:** when building steps for a manager whose `Id == "brew"`, set `AllowPasswordPrompt = PasswordPromptsAllowed && trigger is Install or Uninstall or Manual`. Use `spec with { AllowPasswordPrompt = … }`.
- **`AskPass.Run(string[] args) → int`:**
  - Entered from `Program.Main` when `Environment.GetEnvironmentVariable("SWEEPBOX_ASKPASS") == "1"`. It takes no instance lock and installs no Trace listener.
  - It refuses (returns 1) unless `SUDO_ASKPASS` equals `Environment.ProcessPath`.
  - It starts Avalonia headful with `ShutdownMode.OnMainWindowClose`, shows `PasswordWindow` with the reason from `SWEEPBOX_ASKPASS_REASON` (falling back to `args[0]`), waits up to 2 minutes, then writes the password and `\n` to stdout and returns 0. Otherwise it returns 1.
  - The password's string isn't kept in fields after writing.

- [ ] **Step 0: Throwaway check, required before Step 3, results into the report.**
  - Create a tiny script in the scratchpad that writes `env` and `$@` to a file, then `exit 1`.
  - Run `SUDO_ASKPASS=<script> SWEEPBOX_ASKPASS=1 SWEEPBOX_ASKPASS_REASON=test sudo -A -k true`.
  - Confirm that the script saw `SWEEPBOX_ASKPASS*` and what `$1` was. Exiting 1 means sudo fails, so nothing runs as root.
  - If the variables aren't passed through, stop and report NEEDS_CONTEXT. The spec's fallback then applies.
- [ ] **Step 1: Write the failing tests:**
  - engine: `PasswordPromptsAllowed=true` + `Manual` → brew steps have the flag; npm steps don't; `Scheduled` → never; `PasswordPromptsAllowed=false` + `Install` → never;
  - `PasswordPromptEnvironment` cases: on, off, not macOS, null path.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement** the Core pieces, then the askpass mode and the window. Follow the existing dialog styling (`UninstallConfirmDialog`), with `x:DataType` and Cancel as the default.
- [ ] **Step 4: Build and run the full suite.** Expected: pass, 0 warnings. Don't trigger a real password prompt; the controller does the hands-on check with the user.
- [ ] **Step 5: Commit:** "Ask for the administrator password when a Homebrew installer needs it".

### Task 7: Installed tab: online search, Available section, Install

**Files:** modify `src/Sweepbox.Desktop/ViewModels/InstalledViewModel.cs`, `src/Sweepbox.Desktop/Views/StatusWindow.axaml`, `UninstallConfirmDialog.axaml(.cs)` (generalize it: title, button label, notes and lines come from its view model), `StatusWindow.axaml.cs` (the confirm callbacks).

**Interfaces:**
- Consumes: `PackageInventory.SearchAsync`, `AppServices.InstallAsync`, `AvailableFilter.Exclude`, `NpmManager.AddsCommandAsync` (through `AppServices`, which resolves the runner; add `AppServices.NpmAddsCommandAsync(string name, CancellationToken ct)`), and the Chocolatey UAC note text. `UninstallNotes.For` takes `InstalledPackage`, so add `UninstallNotes.ForInstall(AppSettings settings, IReadOnlyCollection<AvailablePackage> packages)` in Core, which returns the same UAC line when any package is `choco` and elevation is on, with a test in `SearchTests.cs`.
- **Behaviour (per the spec's Desktop section and Global Constraints):**
  - **Debounce:** a `DispatcherTimer` of 600 ms restarted on each `SearchText` change. On tick, if the trimmed text is at least 2 characters and nothing is busy, start a search with its own CTS and generation number.
  - **Results:** apply results per manager on the UI thread, if the generation is still current, after `AvailableFilter.Exclude` against the current inventory. A failure adds the `Couldn't search …` line.
  - **Rows:** an `AvailableItem` has `Package`, `IsChecked`, `SourceText` (per Global Constraints) and `FlagText` (`asks for your password` when `MayNeedPassword`).
  - **The section** is visible while there's a term with results or a search in progress. `Searching…` shows while it runs.
  - **Install selected (n):**
    1. Collect the ticked available packages.
    2. For the npm ones, `await NpmAddsCommandAsync` with a 10 s total budget; a false result adds `library – adds no command` to that line.
    3. Show the confirmation (title, lines `name (source)` plus flags, the trust note, the UAC note when there are Chocolatey items, the button `Install`).
    4. Cancel any measuring and searching, clear the log, show Live log, and `await services.InstallAsync`.
    5. Null means busy: show the busy text.
  - **After an `Install` run completes:** reload the list (ticks cleared) and rerun the search for the current term.
  - **Ticks** on available rows survive term changes for rows that are still in the results.
  - **While busy:** Install is disabled and no new search starts.
  - **`Dispose`** cancels the search and stops the timer.

- [ ] **Step 1: Implement.**
- [ ] **Step 2: Build.** Expected: 0 warnings, both targets.
- [ ] **Step 3: Smoke test:** `dotnet run --project src/Sweepbox.Desktop -f net10.0 -- --dry-run` exits 0. Don't install anything; the controller runs the hands-on check.
- [ ] **Step 4: Commit:** "Search for and install apps from the Installed tab".

### Task 8: Screenshots and documentation

**Files:** modify `tools/Screenshots/Program.cs` (the `SampleManager` gets fixed `SearchAsync` results, and the Installed shot types a sample term, waits for the search, and ticks one available row), `user-docs/MANUAL.md`, `README.md` and `docs/architecture.md`. Regenerate `user-docs/images/installed-*.png`.

- [ ] **Step 1: Screenshot tool.** Sample search results:
  - macOS: two Homebrew apps, one of them flagged, and one npm package;
  - Windows: two Chocolatey packages and one npm package.
- [ ] **Step 2: Regenerate the images** with `dotnet run --project tools/Screenshots -c Release -- user-docs/images/raw`, then `frame_screenshots.py` with the scratchpad venv. Read one `installed-*.png` to check it. Commit only `installed-*` (and settings/status images only if they changed intentionally).
- [ ] **Step 3: Docs.**
  - **MANUAL**, Installed section: searching, the Available section, installing, the password window (macOS, only for runs you start, never stored), UAC (Windows), the trust note, and npm libraries.
  - **README:** the feature list.
  - **architecture.md:** search per manager, `InstallAsync`, `RunTrigger.Install`, and the askpass mechanism.
- [ ] **Step 4: Verify.** The site builds; full build and tests with `RestoreLockedMode` give 0 warnings and pass.
- [ ] **Step 5: Commit:** "Document searching and installing, and refresh the Installed screenshots".
