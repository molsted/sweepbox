# Sweepbox manual

Sweepbox keeps your package managers up to date and tidy, on a schedule, from the menu bar (macOS) or the system tray (Windows):

| | macOS | Windows |
|---|---|---|
| **Homebrew** | update, upgrade formulae and casks, remove unused dependencies, clean up | – |
| **Chocolatey** | – | upgrade all packages, remove the download cache |
| **npm** | update global packages, verify or clear the cache | same |

Every cleanup step measures how much disk space it frees, so you can see what Sweepbox saves you.

- [Installing](#installing)
- [The menu bar and tray menu](#the-menu-bar-and-tray-menu)
- [Settings](#settings)
- [The status window](#the-status-window)
- [Space freed](#space-freed)
- [Command line](#command-line)
- [Files and folders](#files-and-folders)
- [Troubleshooting](#troubleshooting)
- [Uninstalling](#uninstalling)
- [License](#license)

---

## Installing

### macOS

1. Open `Sweepbox-<version>-macos-arm64.dmg` (Apple Silicon) or `…-x64.dmg` (Intel).
2. Drag **Sweepbox** onto **Applications**.
3. Start Sweepbox from Applications. It has no Dock icon; look for the parcel icon in the menu bar.

> **First launch of an unsigned build:** if macOS says the app "can't be opened", right-click it in Applications and choose **Open**, or run
> `xattr -dr com.apple.quarantine /Applications/Sweepbox.app` once.

### Windows

1. Run `Sweepbox-<version>-windows-x64-setup.exe` (or `arm64` for Windows on Arm).
2. The installer installs for the current user by default (no administrator needed) and can start Sweepbox when you sign in.
3. Sweepbox appears in the notification area. Windows may hide new tray icons behind the **˄** arrow; drag the icon onto the taskbar to keep it visible.

On first start Sweepbox opens **Settings** so you can review what it will do. Nothing runs until the start delay has passed (5 minutes by default) or you click **Run Now**.

---

## The menu bar and tray menu

<table>
<tr>
<th>macOS: click the parcel icon in the menu bar</th>
<th>Windows: right-click the tray icon (left-click opens the status window)</th>
</tr>
<tr>
<td>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/menu-macos-dark.png">
  <img src="images/menu-macos.png" alt="Sweepbox menu in the macOS menu bar" width="420">
</picture>
</td>
<td>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/menu-windows-dark.png">
  <img src="images/menu-windows.png" alt="Sweepbox menu from the Windows tray" width="420">
</picture>
</td>
</tr>
</table>

The top of the menu is a status summary:

| Line | Meaning |
|---|---|
| **Sweepbox – Idle / Running** | What Sweepbox is doing right now, including the current step while running |
| **Last run** | When the last run happened, its result and the space it freed |
| **Next run** | When the next scheduled run starts, or *paused* / *schedule off* |
| **Space freed** | Total space freed by cleanup across the remembered runs (only shown once cleanup has run) |

| Command | What it does |
|---|---|
| **Run Now** | Starts a full run with your settings |
| **Run Only ▸** | Runs a single package manager (even if it is disabled in Settings) |
| **Cancel Run** | Stops the current command and skips the rest |
| **Pause Schedule** | Temporarily stops scheduled runs (until you un-pause or restart Sweepbox) |
| **Status and Log…** | Opens the [status window](#the-status-window) |
| **Settings…** | Opens [Settings](#settings) |
| **Check for Updates…** | Looks for a newer release right away (see [Keeping Sweepbox up to date](#keeping-sweepbox-up-to-date)) |
| **Quit Sweepbox** | Quits; a running run is cancelled |

The icon shows the state at a glance:

| | Idle | Running | Last run failed |
|---|---|---|---|
| macOS | <img src="../src/Sweepbox.Desktop/Assets/tray-mac-idle.png" width="22"> | <img src="../src/Sweepbox.Desktop/Assets/tray-mac-running.png" width="22"> | <img src="../src/Sweepbox.Desktop/Assets/tray-mac-error.png" width="22"> |
| Windows | <img src="../src/Sweepbox.Desktop/Assets/tray-win-idle.png" width="22"> | <img src="../src/Sweepbox.Desktop/Assets/tray-win-running.png" width="22"> | <img src="../src/Sweepbox.Desktop/Assets/tray-win-error.png" width="22"> |

On macOS the icon automatically turns white on a dark menu bar.

---

## Settings

Settings only shows the package managers available on your platform. Changes take effect when you click **Save**.

<table>
<tr><th>macOS</th><th>Windows</th></tr>
<tr>
<td valign="top">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/settings-macos-dark.png">
  <img src="images/settings-macos.png" alt="Settings on macOS" width="420">
</picture>
</td>
<td valign="top">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/settings-windows-dark.png">
  <img src="images/settings-windows.png" alt="Settings on Windows" width="420">
</picture>
</td>
</tr>
</table>

### Schedule

- **Run automatically**: turn off to only run when you click *Run Now*.
- **Every … hours**: the interval between runs (1 hour to 30 days; 24 = once a day). The next run is due this long after the previous one *started*.
- **Start delay**: minutes to wait after Sweepbox starts (for example at login) before an overdue run may begin, so your computer isn't busy the moment you sign in.

Sweepbox checks once a minute whether a run is due, so if your computer was asleep at the scheduled time, the run starts shortly after it wakes.

### Homebrew (macOS)

| Option | Command |
|---|---|
| Update Homebrew and package lists | `brew update` |
| Upgrade formulae | `brew upgrade --formula` |
| Upgrade casks / apps | `brew upgrade --cask` |
| ↳ Include self-updating apps | adds `--greedy` (apps like browsers that normally update themselves) |
| Remove unused dependencies | `brew autoremove` |
| Remove old versions and downloads | `brew cleanup` |
| ↳ Clear the entire download cache | adds `--prune=all` |

To keep a formula at its current version, pin it in Terminal: `brew pin <name>`.

### Chocolatey (Windows)

| Option | Command |
|---|---|
| Upgrade all packages | `choco upgrade all --yes` |
| ↳ Except | comma-separated package ids to leave alone, e.g. `googlechrome, vscode` |
| Remove download cache | `choco cache remove` |
| Ask for administrator rights (UAC) | Chocolatey needs admin rights. With this on, Windows asks for permission for each Chocolatey command. With it off, start Sweepbox itself as administrator. |

### npm

| Option | Command |
|---|---|
| Update globally installed packages | `npm update --global` |
| Cache: *Verify* | `npm cache verify`: checks the cache and removes unused data (recommended) |
| Cache: *Clear completely* | `npm cache clean --force`: empties the cache; the next installs download everything again |

### General

- **Start Sweepbox when I log in**: adds a login item (macOS LaunchAgent / Windows *Run* entry).
- **Automatically check for app updates**: when on, Sweepbox looks for a newer release once a day and shows the update window when it finds one. Turn it off and nothing is checked or downloaded in the background.
- **Notify me when a run fails / succeeds**: system notifications with a summary, including space freed. They appear as Sweepbox, with its icon, in *System Settings → Notifications* on macOS and *Settings → System → Notifications* on Windows, where you can change how they are shown. On macOS, Sweepbox asks for permission once, the first time it starts.
- **Step timeout**: a command running longer than this is stopped and reported as failed.
- **Extra PATH directories**: only needed if Sweepbox reports a tool as *not found* although it is installed (see [Troubleshooting](#troubleshooting)).

---

## Keeping Sweepbox up to date

Sweepbox updates itself from this repository's releases; every download is verified with an Ed25519 signature before it is offered.

- **Automatically**: with *Automatically check for app updates* on (the default), Sweepbox checks once a day. When a new release is found, an update window shows the release notes with buttons to skip the version, remind later, or install.
- **On demand**: choose **Check for Updates…** in the menu bar / tray menu at any time — including with automatic checks off. It reports whether you are up to date, shows the update window, or says so if the check could not reach GitHub.
- **Installing**: on Windows the new installer runs after Sweepbox closes and relaunches the app. On macOS the new version replaces the app in place automatically and relaunches — no dragging, no Installer.

You can always see and download the latest release manually on the [releases page](https://github.com/molsted/sweepbox/releases).

---

## The status window

Open it from the menu (**Status and Log…**) or, on Windows, by left-clicking the tray icon.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/status-macos-dark.png">
  <img src="images/status-macos.png" alt="Status window: overview" width="760">
</picture>

- **Header**: the result of the last run, when it ran, how long it took and how much space it freed, plus the next scheduled run. **Run Now** starts a run; while running it becomes **Cancel**.
- **Space freed**: the total across the remembered runs.
- **Results of the last run**: one card per package manager with its steps, outcome and freed space. Failures show which step failed and why.
- **History**: the last 15 runs, with outcome, space freed and duration. **Log** opens that run's log file.

The **Live log** tab follows the current run line by line (or shows the last run's log when idle):

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/status-log-windows-dark.png">
  <img src="images/status-log-windows.png" alt="Status window: live log (Windows)" width="760">
</picture>

### Installed packages

The **Installed** tab lists what your package managers have installed, so you can remove things you no longer need, and find and install new ones, without opening a terminal.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/installed-macos-dark.png">
  <img src="images/installed-macos.png" alt="Status window: installed packages" width="760">
</picture>

On Windows the tab lists Chocolatey and npm packages:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/installed-windows-dark.png">
  <img src="images/installed-windows.png" alt="Status window: installed packages (Windows)" width="760">
</picture>

- **What is listed**: Homebrew apps (casks) and the command-line tools you installed yourself, Chocolatey packages, and npm global packages. Only managers that are installed on your computer appear, even if you turned them off in Settings.
- **What is not listed**: Homebrew formulae that were only installed as dependencies of something else, because removing those by hand can break the tools that need them. Packages that must stay are hidden too: `npm` and `corepack` for npm, and `chocolatey` and its `chocolatey-*.extension` packages for Chocolatey. For Chocolatey, `git.install` and `git.portable` style packages are hidden when `git` itself is installed.
- **Find and select**: type in **Search** to filter by name, and tick the packages you want to remove. Ticks stay when the filter hides a package, and the button counts them. **Refresh** reads the lists again.
- **Sizes**: each package shows how much disk space it takes, and each group header shows the total. A plain size such as *742 MB* is exact. A size with **≈** in front, such as *≈ 860 MB*, is an estimate, so the real figure may be higher or lower: for Homebrew apps Sweepbox could only account for part of what the app installed, and Chocolatey's figure comes from the software's vendor. A **–** means the size is unknown. A group total that includes an estimate starts with **≈** too, and packages without a size aren't counted in it.
  - **Exact**: Homebrew command-line tools (the size of the tool's own folder), npm global packages, and Homebrew apps that are only an app, such as `gimp`.
  - **≈ estimate**: Homebrew apps that also leave other files behind, such as an installer package or files the uninstaller removes, and Chocolatey packages. For Chocolatey, Sweepbox reads the size from Windows *Apps & features* and only uses it when the package name matches exactly one entry there.
  - **–**: things Sweepbox can't tie to a folder, such as Homebrew fonts, or a Chocolatey package that has no single matching entry in *Apps & features*.
  - **Dependencies**: the size of a Homebrew command-line tool doesn't include the formulae it depends on, so uninstalling it frees only that much. If **Remove unused dependencies** is on, Homebrew may remove more.
  - **A moment later**: the list appears first and the sizes follow while **Measuring sizes…** is shown, which usually takes a few seconds; with many apps installed it can take longer.
- **Sort**: the **Name** and **Size** buttons next to **Refresh** order the packages inside each group alphabetically or from largest to smallest. Packages without a size come last. The choice applies to every group, and the groups stay in place.
- **Confirm**: **Uninstall selected (n)** opens a dialog that names every package. Nothing is removed until you press **Uninstall**. **Cancel** is the default.
- **Homebrew dependencies**: if **Remove unused dependencies** is on in Settings, Homebrew also removes formulae that nothing else uses after the uninstall, and the dialog tells you so. If it is off, Sweepbox tells Homebrew to leave them.
- **Chocolatey**: Sweepbox needs Chocolatey 2 or later to list packages. If you have version 1, the group says so and lists nothing. Uninstalling a package such as `git` also uninstalls its hidden `git.install` or `git.portable` package, which holds the actual software. The dialog says so (for example *git (Chocolatey), also removes git.install*), and each one gets its own line in the log. If **Ask for administrator rights (UAC)** is on, you get one prompt per Chocolatey package, companions included.
- **No forcing**: Sweepbox never forces an uninstall. If a package is still needed by another one, the uninstall fails and the package stays installed.
- **Results**: the window switches to **Live log** while the uninstall runs. A failed package doesn't stop the others. The run appears in **History** as an Uninstall, with its own log file. It doesn't change the last-run result, the schedule or the space freed.

You can't start an uninstall while a run is in progress. The list refreshes by itself when it finishes.

### Searching for and installing packages

The **Search** box also finds packages you don't have yet. Type at least two letters and pause, or press **Return**: below your installed packages, an **Available to install** section lists matching packages from your package managers, with a short description where the manager gives one and where each package comes from.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/installed-search-macos-dark.png">
  <img src="images/installed-search-macos.png" alt="Status window: searching for packages to install" width="760">
</picture>

On Windows the search covers Chocolatey and npm:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/installed-search-windows-dark.png">
  <img src="images/installed-search-windows.png" alt="Status window: searching for packages to install (Windows)" width="760">
</picture>

- **What is searched**: Homebrew apps (casks) and command-line tools (formulae), Chocolatey packages from your configured sources, and the npm registry. Each manager shows at most 20 results. **Searching…** is shown while the managers answer; Homebrew answers at once from its local index, Chocolatey and npm ask their websites. If a manager can't be searched, the section says *Couldn't search* followed by its name.
- **Already installed**: packages you already have are not offered again; they're in their own group above.
- **Where it comes from**: each row says *Homebrew app*, *Homebrew tool* (with the tap's name for third-party taps), *Chocolatey community package*, or *npm* with who published it.
- **Install**: tick the packages you want and press **Install selected (n)**. A dialog lists every package and where it comes from. Nothing is installed until you press **Install**; **Cancel** is the default. Installing runs each package's own install scripts, so only install what you trust.
- **npm libraries**: most npm packages are code libraries for programmers, which add nothing useful when installed on their own. When you tick an npm package, the dialog checks it and marks it *library – adds no command* if it doesn't add a command.
- **Administrator password (macOS)**: some Homebrew apps use an installer package that needs your administrator password; their row says **asks for your password**. When the install gets there, Sweepbox shows its own window, *Sweepbox needs your administrator password*, naming the package. Your password goes straight to macOS and is never stored or written to a log. **Cancel**, or no answer within two minutes, fails just that package. The same window can appear when you uninstall such an app or press **Run Now** and an app upgrade needs it. Scheduled runs never ask: those steps fail and are reported, as before.
- **Administrator permission (Windows)**: if **Ask for administrator rights (UAC)** is on, Windows asks once per Chocolatey package, as when uninstalling.
- **Results**: the window switches to **Live log** while the install runs. A failed package doesn't stop the others. The run appears in **History** as an Install, with its own log file, and doesn't change the last-run result, the schedule or the space freed. Afterwards the list refreshes: what you installed moves into its group, with its size.

You can't start an install while a run is in progress, and searching pauses until it finishes.

---

## Space freed

When a cleanup step is enabled (Homebrew *autoremove* / *cleanup*, npm cache *verify* / *clear*, Chocolatey *remove download cache*), Sweepbox measures the size of the folders those steps clean, right before the first cleanup step and again after the last one:

| Manager | Measured folders |
|---|---|
| Homebrew | the download cache (`brew --cache`), `Cellar` and `Caskroom` |
| npm | the npm cache (`npm config get cache`) |
| Chocolatey | Chocolatey's folder in the user and system TEMP folders |

The difference is shown as **Freed …** in the status window, the menu, the notification and the log. Upgrades happen *before* the first measurement, so new versions don't reduce the number. When no cleanup step is enabled, no space figure is shown.

Sizes use decimal units on macOS (1 GB = 1000 MB, like Finder) and binary units on Windows (1 GB = 1024 MB, like Explorer).

---

## Command line

The same executable has a command-line mode:

```
Sweepbox --dry-run   # show which commands a run would execute and where each tool was found
Sweepbox --run       # run once without UI; exit code 0 = success (for your own cron job / task)
Sweepbox --help
```

On macOS the executable is `/Applications/Sweepbox.app/Contents/MacOS/Sweepbox`. `--run` refuses to start while the menu bar app is running.

---

## Files and folders

| | macOS | Windows |
|---|---|---|
| Settings and run history | `~/Library/Application Support/Sweepbox/` | `%APPDATA%\Sweepbox\` |
| Log of each run (last 60 kept) | `…/Sweepbox/logs/` | `…\Sweepbox\logs\` |
| Diagnostics log (`sweepbox.log`, about 1 MB plus one older copy) | `…/Sweepbox/logs/` | `…\Sweepbox\logs\` |
| Login item | `~/Library/LaunchAgents/dk.sweepbox.agent.plist` | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Sweepbox` |

`settings.json` is plain JSON and can be edited while Sweepbox is not running. Settings from the app's previous name (PkgCleaner) are moved over automatically.

---

## Troubleshooting

**"'brew' / 'npm' not found on PATH"**
On macOS Sweepbox reads your PATH from your login shell (`~/.zprofile`, `~/.zshrc`), which covers Homebrew, nvm, fnm and Volta. If a tool is still not found, run `which npm` in Terminal and add that folder under *Settings → Extra PATH directories*. `Sweepbox --dry-run` shows where each tool was found.

**A Homebrew cask fails with a password prompt**
Some casks need an administrator password to install, upgrade or remove. When you start the run yourself (Run Now, Install or Uninstall), Sweepbox asks for it in its own window. Scheduled runs never ask, so the step is reported as failed instead of waiting: press **Run Now** and enter the password when asked, or upgrade that cask once in Terminal (`brew upgrade --cask <name>`).

**Chocolatey fails: "not running from an elevated command shell"**
Turn on *Ask for administrator rights (UAC)* in Settings, or start Sweepbox as administrator. If you decline the UAC prompt, the run reports *Administrator permission was declined*.

**A step was stopped after 30 minutes**
Raise *Step timeout* in Settings, for example when large casks or packages download slowly.

**No notifications on macOS**
Notifications only work when Sweepbox runs from the **Applications** folder. macOS refuses them from anywhere else, for example straight from the disk image or the Downloads folder. Drag Sweepbox to Applications and start it from there. Then check that Sweepbox is allowed under *System Settings → Notifications*.

**Where can I see exactly what happened?**
*Status and Log… → History → Log*, or the logs folder (see [Files and folders](#files-and-folders)). For problems outside a run, such as missing notifications, an update that did not install or start at login not working, look in `sweepbox.log` in the same folder. Each start of Sweepbox and every problem it noticed is written there with a timestamp.

---

## Uninstalling

**macOS**: quit Sweepbox from its menu, then delete `/Applications/Sweepbox.app`. To remove all data, also delete `~/Library/Application Support/Sweepbox` and `~/Library/LaunchAgents/dk.sweepbox.agent.plist`.

**Windows**: *Settings → Apps → Installed apps → Sweepbox → Uninstall*. Logs are removed; your settings stay in `%APPDATA%\Sweepbox` in case you reinstall.

---

## License

Sweepbox is free and open source software, licensed under the [GNU General Public License v3.0](../LICENSE). The license is shown by the Windows installer, shipped with the app (*Status window → License*) and included in the repository.
