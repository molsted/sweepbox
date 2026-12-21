# Design: Search for apps and install them from the Installed tab

Date: 2026-12-21 · Status: draft for approval

## Intent

Sweepbox should be **one place to manage everything** the user gets from Homebrew, Chocolatey and npm. Today the Installed tab lists what is installed (with sizes) and removes what the user ticks, but anything new still has to be found and installed in a terminal. This adds finding and installing apps to the same tab, through the same search box.

Success: type part of a name, see the matching apps you have and the ones you could install (each with a one-line description), tick some, confirm, and they are installed as a logged run.

## Goals

- **The search box searches two places.**
  - It filters installed packages instantly, as today.
  - After a short pause it also asks each available package manager for matches that are **not** installed, shown in an **Available to install** section below the installed groups.
- **Each available row** shows the name, a one-line description (where the manager gives one) and the source (`Homebrew app`, `Homebrew tool`, `Chocolatey`, `npm`).
- **Ticking available rows enables Install selected (n).** It confirms, then installs them as one run through `MaintenanceEngine`:
  - it never overlaps another run;
  - its output appears in Live log;
  - it is recorded in history as `Install`;
  - the list refreshes afterwards, and installed apps move into their groups and get sizes.
- **Casks that need an administrator password are marked, and Sweepbox asks for it.** A cask whose artifacts include `pkg` or `installer` gets `asks for your password` on its row and in the confirmation. When it installs, Sweepbox shows its own password window instead of the step failing (see "Administrator password prompt (macOS)").
- **On Windows,** the confirmation says Chocolatey installs ask for administrator permission once per package. Same rule as uninstall.

## Non-goals

- Browsing or categories without a search term; recommendations; popularity rankings.
- Choosing versions, taps, install options or post-install configuration.
- Adding Homebrew taps or other npm registries / Chocolatey sources than the user's configured ones.
- Installing anything not offered by the three managers.
- Linux UI.

## Anti-goals

- **Installing anything the user didn't explicitly tick and confirm.** The confirmation lists exactly what will be installed and from where. Cancel is the default button.
- **A password window that appears without the user having started something,** or a password that ends up stored or in a log.
- **Running an install with a name that could be read as an option or a path.** Package names that start with `-` or contain whitespace, path separators other than a Homebrew tap's `/`, or control characters are never offered.
- **Slowing down the instant filter of installed packages.** Online search is debounced and cancellable, and never blocks typing, Refresh or Uninstall.
- **Hammering the package registries.** At most one search per manager per pause in typing; at most ~20 results per manager.
- **Disturbing the schedule or the Overview.** Install runs are excluded from "last maintenance run", exactly like uninstall runs.

## Constraints from the existing code

- **Runs:** `MaintenanceEngine` allows one run at a time. `UninstallAsync` is the pattern to mirror for installs: per-package steps, protected-name filtering and the `RunTrigger` handling. `RunHistoryStore.LatestMaintenance` currently excludes only `Uninstall`.
- **Commands never get input.** Probes go through `ICommandRunner`, with timeouts.
- **Chocolatey runs elevated** only as the machine-wide `choco.exe`, via `ElevatedScript` (1.3.4).
- **The Installed tab** (`InstalledViewModel`) already has groups, ticks keyed by `(ManagerId, Name, Kind)`, the search filter, size measuring with a generation guard, Uninstall with a confirmation dialog, and busy handling.

## Approaches considered

| | Approach | Trade-off |
|---|---|---|
| **A (chosen)** | One search box on the Installed tab finds installed apps and apps to install | Truly one place: find, install, see sizes, remove. More UI logic on one tab |
| B | A separate "Discover" tab | Cleaner to build, but you switch tabs to see whether you already have something |
| C | An "Install by name" field | Cheapest, but you must already know exact package names; no descriptions or browsing |

The user picked **A**, so that everything is managed in one place.

## Design

### Core: searching

- **New `AvailablePackage` record:** `(string ManagerId, string Name, string? Description, PackageKind Kind, bool MayNeedPassword)`. Its key for ticks is `PackageKey(ManagerId, Name, Kind)`.
- **`PackageManager` gets two virtual methods:**
  - `virtual Task<IReadOnlyList<AvailablePackage>> SearchAsync(ICommandRunner runner, string executable, string term, int limit, CancellationToken ct)`. The default returns empty.
  - `virtual CommandSpec BuildInstallStep(AppSettings settings, string executable, AvailablePackage package)`.
- **Per manager:**

| Manager | Search | Descriptions / flags | Install step |
|---|---|---|---|
| Homebrew | `brew search --cask <term>` and `brew search --formula <term>` (names, one per line; skip header lines like `==> Casks`), first `limit` of each | One `brew info --json=v2 --cask <names…>` and one `--formula` call for those names. `desc` gives the description; a cask with a `pkg` or `installer` artifact is `MayNeedPassword`. If the info call fails, show names without descriptions | `brew install --cask <name>` / `brew install --formula <name>`, with the existing `Env` (`HOMEBREW_NO_AUTO_UPDATE=1`, `NONINTERACTIVE=1`) |
| npm | `npm search --json --searchlimit=<limit> <term>` (JSON cut from the first `[` to the last `]`) | `description` from the JSON | `npm install --global <name>` |
| Chocolatey | `choco search <term> --limit-output --page-size=<limit>` (`name\|version` lines; v2 only, as listing requires) | None from this command (left empty) | `choco install <name> --yes --no-progress --limit-output`, elevated like other Chocolatey steps |

- **Name validation:** a shared `IsSafePackageName(string name, bool allowTap)` accepts only letters, digits and `. _ - + @`, plus `/` for Homebrew taps (`user/tap/name`) and npm scopes (`@scope/name`). The first character can't be `-`, and the name is at most 214 characters. Results that fail this are dropped, and installs re-check it.
- **Already installed:** results whose `PackageKey`, or bare name for the same manager, is installed are removed by the view model, using the current inventory.
- **New `PackageInventory.SearchAsync(string term, Action<string managerId, IReadOnlyList<AvailablePackage>> onManagerResults, CancellationToken ct)`.** It mirrors `MeasureAsync`: managers are searched one after another (registries are slow but this avoids bursts), results are reported per manager, and a manager's failure is reported as an empty list plus an error message.

### Core: installing

- Add `RunTrigger.Install`. `RunHistoryStore.LatestMaintenance` excludes both `Uninstall` and `Install`, and `EngineStatus.LastRun` keeps the previous maintenance run after an install, as it does after an uninstall.
- Add `MaintenanceEngine.InstallAsync(IReadOnlyList<AvailablePackage> packages, Action? onStarted = null)`. It returns `null` when busy and throws `ArgumentException` when the list is empty, mirroring `UninstallAsync`. It has one step per package, named `Install <name>`. A failed package doesn't stop the next one. There's no size measuring, and unsafe names are skipped and traced.
- `AppServices.InstallAsync` passes through. Notifications say `Install failed` / `Install finished`, and failures name the packages that failed.

### Desktop: the Installed tab

```
 Search: [ zoom          ]  Searching…      Sort: Name | Size   [Refresh]
 ▾ Homebrew – apps (casks)   1   ≈ 860 MB
   ☐ zoom             6.2.11                      ≈ 860 MB
 ▾ Available to install      3
   ☐ zoom-rooms       Zoom Rooms client           Homebrew app · asks for your password
   ☐ zoomit           Screen zoom tool            Chocolatey
   ☐ zoom-cli         Command line for Zoom       npm
                    [ Install selected (1) ]   [ Uninstall selected (1) ]
```

- **Online search:**
  - It starts when the search text has at least **2** characters and hasn't changed for **600 ms**.
  - A newer search or clearing the box cancels the previous one, which has its own CTS and a generation guard like measuring.
  - `Searching…` shows while it runs. Results arrive per manager.
- **The Available to install section:**
  - It appears only while there's a search term with at least one result, or while searching.
  - Rows are sorted by manager order (Homebrew apps, Homebrew tools, Chocolatey, npm), then by the manager's own result order.
  - A manager that failed adds one muted line, `Couldn't search <manager>`.
  - Available rows have no size column.
- **Ticks:**
  - Available ticks drive `Install selected (n)`; installed ticks still drive `Uninstall selected (n)`.
  - Both buttons are shown, each enabled when it has ticks and nothing is busy.
  - Ticks on available rows are kept while the search term changes, for rows that remain in the results. They're cleared after an install run or Refresh.
- **The confirmation dialog** reuses the uninstall dialog with an install title:
  - title `Install these packages?`;
  - one line per package, `name (source)`;
  - an `asks for your password` suffix where flagged;
  - the Windows UAC note when there are Chocolatey items;
  - buttons **Install** and **Cancel** (default).
- **After confirming:** switch to Live log and run `InstallAsync`. When it completes, the list reloads (installed apps move into their groups and get sizes) and the online search reruns for the current term.
- **While busy** (any run), online search pauses and Install is disabled, as Uninstall already is.

### Docs and tests

- **Tests (Core):**
  - the Homebrew search parser (names, header lines, unsafe names dropped);
  - the `brew info` descriptions and `MayNeedPassword` (pkg, installer, app);
  - the npm search JSON (with warnings around it);
  - Chocolatey search lines;
  - `IsSafePackageName` (tap, scope, a leading `-`, spaces, `..`, control characters);
  - install step arguments per manager, including Chocolatey elevation following the setting;
  - `InstallAsync`: per-package reports, continuing after a failure, busy returns null, recorded as `Install`;
  - `LatestMaintenance` ignoring installs;
  - `PackageInventory.SearchAsync`: per manager, failure isolation, cancellation.
- **Manual:** a section on searching and installing in the Installed tab, covering the password and UAC notes. Regenerate the Installed screenshots with sample search results.
- **README:** the feature list. **docs/architecture.md:** search and install.

## Administrator password prompt (macOS)

Asked for by the user: Sweepbox should be able to prompt for the admin password, so installers that need one work from Sweepbox.

**Mechanism (verified in Homebrew's source):** when `SUDO_ASKPASS` is set, Homebrew runs `sudo -A` (`Library/Homebrew/system_command.rb`). `sudo` then runs the program named by `SUDO_ASKPASS`, with its prompt text as the first argument, and reads the password from that program's standard output.

- **Sweepbox is its own askpass program.**
  - For a step that may prompt, `ProcessCommandRunner` sets `SUDO_ASKPASS` to the running Sweepbox executable (`Environment.ProcessPath`). It also sets `SWEEPBOX_ASKPASS=1` and `SWEEPBOX_ASKPASS_REASON=<step description>`, for example `Install zoom`.
  - No helper script is written to disk, so there is nothing a program running as the user could swap.
- **`Program.Main`, run with `SWEEPBOX_ASKPASS=1`, enters askpass mode instead of the app.**
  - **No instance lock:** the main app holds it.
  - **No diagnostics log of the input.** The mode starts Avalonia and shows one small, modal, always-on-top Sweepbox window:
    - title `Sweepbox needs your administrator password`;
    - the reason (`To: Install zoom`);
    - a password box (masked);
    - **Cancel** (default) and **OK**.
  - **OK:** write the password plus a newline to stdout, clear the buffer, and exit 0.
  - **Cancel, closing the window, or 2 minutes with no answer:** exit 1, and `sudo` then fails that step.
  - **Not started by a run:** if `SWEEPBOX_ASKPASS` is set but the parent isn't a Sweepbox-started run (no `SUDO_ASKPASS` pointing at this executable), it exits 1 without showing anything.
- **Which steps may prompt:** only Homebrew steps (casks and formulae), and only in runs the user starts: `Install`, `Uninstall` and `Manual` (Run Now / Run Only). Scheduled runs don't set `SUDO_ASKPASS`, so a password window never appears out of nowhere, and such steps keep failing and being reported as today. The flag travels as a new `CommandSpec.AllowPasswordPrompt`, set by the engine from the run's trigger.
- **The password is never stored or logged.**
  - It exists only inside the askpass process and the pipe to `sudo`.
  - Sweepbox's run log only gets `sudo`'s own messages, never the input.
  - Nothing is cached: each step that needs it asks again. macOS `sudo` keeps its own timestamp per terminal session, and Sweepbox steps have none.
- **Timeouts:** the time the window is open counts towards the step timeout. The window's own 2-minute limit means it never holds a run for longer than that.
- **Windows** is unchanged: Chocolatey steps already show the standard administrator prompt (UAC).
- **Tests and checks:**
  - Core: the engine sets `AllowPasswordPrompt` for `Install`, `Uninstall` and `Manual` runs on Homebrew steps, and never for `Scheduled`.
  - The runner sets the three environment variables only when the flag is on and the OS is macOS.
  - The askpass mode is checked by hand, with a pkg cask such as `zoom` (or a harmless formula that needs `sudo`): OK installs it, Cancel fails the step with `sudo`'s message, and nothing appears during a scheduled run.

## Calls made after the builder review (controller's calls)

- **The search term is validated too.**
  - A leading `-` is removed, and a term of the form `/…/` (Homebrew reads it as a regex) is searched as plain text without the slashes.
  - `--` goes before the term for npm.
  - Terms over 100 characters or with control characters aren't searched.
- **Homebrew:**
  - `brew search --cask` / `--formula` print no `==>` headers with a single flag, so there are none to skip.
  - Search gets `BrewManager.Env`. It reads the local index, so it doesn't hit the network per search.
  - If the batched `brew info` fails because a name is unknown, drop that name (the error names it) and retry once, as the size measuring already does.
  - `MayNeedPassword` walks the `artifacts` list for a `pkg` or `installer` key. It's a heuristic: a cask whose own script calls `sudo` can't be detected.
- **npm:**
  - The JSON is parsed from the first `[` with a reader that stops at the balanced end, not by cutting at the last `]`. A missing or null `description` is fine.
  - Most npm search hits are libraries, which add no command when installed globally. Results are shown as they are. For each *ticked* npm package, `npm view <name> bin --json` runs once when the confirmation opens, and a package with no `bin` gets the note `library – adds no command`.
- **Chocolatey:**
  - Search uses `--by-id-only`, which is less noisy, and needs no version check (searching works on 1.x and 2.x).
  - Protected names (`chocolatey`, `chocolatey-*.extension`) and `.install`/`.portable` variants are hidden when the base id is also in the results.
- **"Already installed" is matched by manager, kind and name,** case-insensitively for Chocolatey, and an available `X.install`/`X.portable` counts as installed when `X` is. A formula installed only as a dependency shows as available; installing it is legitimate (it becomes "installed on request").
- **The confirmation shows where each package comes from and what installing means:**
  - the source on each line (`Homebrew app`, `Homebrew tool from user/tap`, `npm · published by <username>` from the search JSON, `Chocolatey community package`);
  - a note: `Installing runs each package's own install scripts. Only install what you trust.`
- **No `brew update` before installing.** Installs use the same local index search used, so search and install agree. If an install fails because a name is unknown, the log suggests running maintenance first, which updates the index.
- **Timeouts:** install steps use the existing step timeout (`StepTimeoutMinutes`), and search probes use 20 s.
- **Errors are reported, not solved:** npm `EACCES` (prefix not writable) and brew's "already an App at /Applications/…" are shown as the step's failure message.
- **Consistency with uninstall:** search covers managers whose maintenance is disabled but whose tool is installed, and `InstallAsync` ignores `IsEnabled`, as listing and uninstall do. Every `RunTrigger` check (history display, notifications, `LatestMaintenance`, `LastRun`) is updated for `Install`.

## Left to the builder

- Check early, with a throwaway `sudo -A -k true` and `SUDO_ASKPASS` pointing at a test script, that the askpass program gets `SWEEPBOX_ASKPASS` / `SWEEPBOX_ASKPASS_REASON` from the environment, and what argv[1] holds. If `sudo` drops them, pass the reason another way, for example a per-run file in the private temp folder whose path goes in the one variable `sudo` keeps.

- Exact styling of the Available section and the two buttons, following the existing tab.
- Whether the confirmation dialog is generalized or a second small dialog. Prefer one dialog with a title and button-label parameter.
- Debounce mechanics (a `DispatcherTimer` or a delayed task), as long as the 600 ms / 2-character / cancel rules hold.
