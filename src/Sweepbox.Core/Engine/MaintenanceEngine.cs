using System.Diagnostics;
using Sweepbox.Core.Managers;
using Sweepbox.Core.Running;
using Sweepbox.Core.Settings;

namespace Sweepbox.Core.Engine;

public sealed record EngineStatus(bool IsRunning, string? CurrentManager, string? CurrentStep, RunReport? LastRun);

/// <summary>Runs the enabled package managers one at a time and records what happened.</summary>
public sealed class MaintenanceEngine
{
    private readonly Func<AppSettings> _settings;
    private readonly Func<AppSettings, Task<ICommandRunner>> _runnerFactory;
    private readonly IReadOnlyList<PackageManager> _managers;
    private readonly RunHistoryStore _history;
    private readonly string _logDirectory;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _cts;

    public MaintenanceEngine(
        Func<AppSettings> settings,
        Func<AppSettings, Task<ICommandRunner>> runnerFactory,
        IReadOnlyList<PackageManager> managers,
        RunHistoryStore history,
        string logDirectory,
        TimeProvider? time = null)
    {
        _settings = settings;
        _runnerFactory = runnerFactory;
        _managers = managers;
        _history = history;
        _logDirectory = logDirectory;
        _time = time ?? TimeProvider.System;
        Status = new EngineStatus(false, null, null, history.LatestMaintenance);
    }

    public EngineStatus Status { get; private set; }

    public IReadOnlyList<PackageManager> Managers => _managers;

    /// <summary>Raised from a background thread.</summary>
    public event Action<EngineStatus>? StatusChanged;

    /// <summary>Every log line as it is written. Raised from a background thread.</summary>
    public event Action<string>? Output;

    public event Action<RunReport>? RunCompleted;

    public void Cancel() => _cts?.Cancel();

    /// <summary>
    /// Lets Homebrew steps in runs the user started (Run Now, install, uninstall) ask for the administrator password
    /// through Sweepbox. Scheduled runs never do. Off by default; the app turns it on, the command line doesn't.
    /// </summary>
    public bool PasswordPromptsAllowed { get; set; }

    private bool MayPrompt(RunTrigger trigger, PackageManager manager) =>
        PasswordPromptsAllowed && manager.Id == "brew" && trigger is RunTrigger.Manual or RunTrigger.Uninstall or RunTrigger.Install;

    /// <summary>True for maintenance runs; installs and uninstalls don't count for the schedule or "last run".</summary>
    public static bool IsMaintenance(RunTrigger trigger) => trigger is RunTrigger.Scheduled or RunTrigger.Manual;

    /// <summary>Runs maintenance. Returns null if a run is already in progress.</summary>
    /// <param name="onlyManagerIds">Restrict to these managers (they are run even if disabled in settings).</param>
    public Task<RunReport?> RunAsync(RunTrigger trigger, IReadOnlyCollection<string>? onlyManagerIds = null) =>
        ExecuteAsync(
            trigger,
            s => _managers.Where(m => m.IsSupportedOnThisOS &&
                (onlyManagerIds is null ? m.IsEnabled(s) : onlyManagerIds.Contains(m.Id))),
            (m, s, exe) => m.BuildSteps(s, exe));

    /// <summary>
    /// Uninstalls the given packages, one step each, through the same runner, log and report as maintenance.
    /// Each package's companions get their own step right after it. Protected packages are never run.
    /// Returns null if a run is already in progress.
    /// </summary>
    /// <param name="onStarted">
    /// Called once this run has been accepted, before its first log line; not called when another run is in progress.
    /// </param>
    public Task<RunReport?> UninstallAsync(IReadOnlyList<InstalledPackage> packages, Action? onStarted = null)
    {
        if (packages.Count == 0)
            throw new ArgumentException("Pick at least one package to uninstall.", nameof(packages));

        return ExecuteAsync(
            RunTrigger.Uninstall,
            _ => _managers.Where(m => m.IsSupportedOnThisOS && Removable(m).Any()),
            (m, s, exe) => Removable(m).Select(p => m.BuildUninstallStep(s, exe, p)).ToList(),
            onStarted);

        IEnumerable<InstalledPackage> Removable(PackageManager m) =>
            packages.Where(p => p.ManagerId == m.Id)
                .SelectMany(p => (IEnumerable<InstalledPackage>)
                    [p, .. (p.Companions ?? []).Select(c => new InstalledPackage(p.ManagerId, c, null, p.Kind))])
                .Where(p => !m.IsProtected(p.Name));
    }

    /// <summary>
    /// Installs the given packages, one step each, through the same runner, log and report as maintenance.
    /// Names that aren't safe to pass to a manager are skipped. Returns null if a run is already in progress.
    /// </summary>
    /// <param name="onStarted">
    /// Called once this run has been accepted, before its first log line; not called when another run is in progress.
    /// </param>
    public Task<RunReport?> InstallAsync(IReadOnlyList<AvailablePackage> packages, Action? onStarted = null)
    {
        if (packages.Count == 0)
            throw new ArgumentException("Pick at least one package to install.", nameof(packages));
        foreach (var unsafeName in packages.Where(p => !PackageNames.IsSafe(p.Name)))
            Trace.WriteLine($"Not installing \"{unsafeName.Name}\": not a package name Sweepbox passes to {unsafeName.ManagerId}.");
        return ExecuteAsync(
            RunTrigger.Install,
            _ => _managers.Where(m => m.IsSupportedOnThisOS && Installable(m).Any()),
            (m, s, exe) => Installable(m).Select(p => m.BuildInstallStep(s, exe, p)).ToList(),
            onStarted);

        IEnumerable<AvailablePackage> Installable(PackageManager m) =>
            packages.Where(p => p.ManagerId == m.Id && PackageNames.IsSafe(p.Name));
    }

    private async Task<RunReport?> ExecuteAsync(
        RunTrigger trigger,
        Func<AppSettings, IEnumerable<PackageManager>> selectManagers,
        Func<PackageManager, AppSettings, string, IReadOnlyList<CommandSpec>> buildSteps,
        Action? onStarted = null)
    {
        if (!await _gate.WaitAsync(0))
            return null;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var settings = _settings();
        var report = new RunReport { StartedAt = _time.GetLocalNow(), Trigger = trigger };
        StreamWriter? log = null;
        var logLock = new Lock();

        try
        {
            Directory.CreateDirectory(_logDirectory);
            report.LogFile = Path.Combine(_logDirectory, $"run-{report.StartedAt:yyyyMMdd-HHmmss}.log");
            log = new StreamWriter(report.LogFile, append: true) { AutoFlush = true };
            PruneLogs();

            void Write(string line)
            {
                var stamped = $"{_time.GetLocalNow():HH:mm:ss}  {line}";
                lock (logLock)
                {
                    // A child's last output can arrive after the run has closed the log; drop it then,
                    // and never let a log write failure escape into the process reader thread.
                    try { log?.WriteLine(stamped); }
                    catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
                }
                Output?.Invoke(stamped);
            }

            onStarted?.Invoke();
            SetStatus(true, null, "Preparing…");
            Write($"=== {trigger} run started {report.StartedAt:yyyy-MM-dd HH:mm:ss} ===");
            var runner = await _runnerFactory(settings);
            var timeout = TimeSpan.FromMinutes(settings.StepTimeoutMinutes);

            foreach (var manager in selectManagers(settings))
            {
                var managerReport = new ManagerReport { Id = manager.Id, DisplayName = manager.DisplayName };
                report.Managers.Add(managerReport);

                if (token.IsCancellationRequested)
                {
                    managerReport.Outcome = Outcome.Cancelled;
                    continue;
                }

                Write("");
                Write($"--- {manager.DisplayName} ---");
                var executable = runner.ResolveExecutable(manager.ExecutableName);
                if (executable is null)
                {
                    managerReport.Outcome = Outcome.Skipped;
                    managerReport.Message = $"'{manager.ExecutableName}' not found on PATH";
                    Write($"Skipped: {managerReport.Message}");
                    continue;
                }

                var steps = buildSteps(manager, settings, executable);
                if (MayPrompt(trigger, manager))
                    steps = [.. steps.Select(s => s with { AllowPasswordPrompt = true })];
                if (steps.Count == 0)
                {
                    managerReport.Outcome = Outcome.Skipped;
                    managerReport.Message = "No steps enabled";
                    Write("Skipped: no steps enabled");
                    continue;
                }

                // Measure the folders cleanup steps shrink, right before the first and after the last cleanup step,
                // so upgrades (which add new versions) don't distort the number.
                var firstCleanup = steps.ToList().FindIndex(s => s.IsCleanup);
                var lastCleanup = steps.ToList().FindLastIndex(s => s.IsCleanup);
                IReadOnlyList<string> cleanupLocations = [];
                long? sizeBefore = null;

                for (var i = 0; i < steps.Count; i++)
                {
                    var step = steps[i];
                    if (token.IsCancellationRequested)
                        break;

                    if (i == firstCleanup)
                    {
                        SetStatus(true, manager.DisplayName, "Measuring disk usage…");
                        try
                        {
                            cleanupLocations = await manager.GetCleanupLocationsAsync(runner, executable, token);
                            if (cleanupLocations.Count > 0)
                                sizeBefore = await DiskUsage.MeasureAsync(cleanupLocations, token);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            Write($"Could not measure disk usage: {ex.Message}");
                        }
                    }

                    SetStatus(true, manager.DisplayName, step.Description);
                    Write($"> {step.Description}: {step.CommandLine}");
                    var result = await runner.RunAsync(step, line => Write("  " + line), timeout, token);

                    var stepReport = new StepReport
                    {
                        Description = step.Description,
                        CommandLine = step.CommandLine,
                        ExitCode = result.ExitCode,
                        DurationSeconds = Math.Round(result.Duration.TotalSeconds, 1),
                        Outcome = result.Cancelled ? Outcome.Cancelled : result.Success ? Outcome.Succeeded : Outcome.Failed,
                        Message = result.Error ?? (result.TimedOut ? $"Timed out after {settings.StepTimeoutMinutes} min" : null),
                    };
                    managerReport.Steps.Add(stepReport);
                    Write($"{(result.Success ? "OK" : "FAILED")} ({stepReport.DurationSeconds}s, exit {result.ExitCode}){(stepReport.Message is null ? "" : " - " + stepReport.Message)}");

                    if (i == lastCleanup && sizeBefore is { } before && !token.IsCancellationRequested)
                    {
                        var after = await DiskUsage.MeasureAsync(cleanupLocations, CancellationToken.None);
                        managerReport.BytesFreed = Math.Max(0, before - after);
                        Write($"Space freed: {DiskUsage.Format(managerReport.BytesFreed.Value)}");
                    }
                }

                managerReport.Outcome =
                    token.IsCancellationRequested ? Outcome.Cancelled
                    : managerReport.Steps.Any(s => s.Outcome == Outcome.Failed) ? Outcome.Failed
                    : Outcome.Succeeded;
                if (managerReport.Outcome == Outcome.Failed)
                    managerReport.Message = string.Join("; ", managerReport.Steps
                        .Where(s => s.Outcome == Outcome.Failed)
                        .Select(s => s.Message is null ? s.Description : $"{s.Description}: {s.Message}"));
            }

            report.FinishedAt = _time.GetLocalNow();
            Write("");
            Write($"=== Finished: {report.Outcome} in {(report.FinishedAt - report.StartedAt).TotalMinutes:0.0} min ===");
        }
        catch (Exception ex)
        {
            report.FinishedAt = _time.GetLocalNow();
            report.Managers.Add(new ManagerReport { Id = "app", DisplayName = "Sweepbox", Outcome = Outcome.Failed, Message = ex.Message });
            lock (logLock)
            {
                try { log?.WriteLine($"Unexpected error: {ex}"); }
                catch (Exception logEx) when (logEx is IOException or ObjectDisposedException) { }
            }
        }
        finally
        {
            // Whatever fails while wrapping up, the run must end: otherwise the app stays "Running"
            // and no run (scheduled or manual) can ever start again until a restart.
            try
            {
                lock (logLock)
                {
                    log?.Dispose();
                    log = null;
                }
                _history.Add(report);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Could not finish recording the run: {ex.Message}");
            }
            finally
            {
                _cts.Dispose();
                _cts = null;
                Status = new EngineStatus(false, null, null, IsMaintenance(trigger) ? report : Status.LastRun);
                _gate.Release();
            }
        }

        StatusChanged?.Invoke(Status);
        RunCompleted?.Invoke(report);
        return report;
    }

    private void SetStatus(bool running, string? manager, string? step)
    {
        Status = new EngineStatus(running, manager, step, Status.LastRun);
        StatusChanged?.Invoke(Status);
    }

    private void PruneLogs(int keep = 60)
    {
        foreach (var old in new DirectoryInfo(_logDirectory).GetFiles("run-*.log")
                     .OrderByDescending(f => f.Name).Skip(keep))
        {
            try { old.Delete(); } catch (IOException) { }
        }
    }
}
