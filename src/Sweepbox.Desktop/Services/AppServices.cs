using Sweepbox.Core.Engine;
using Sweepbox.Core.Managers;
using Sweepbox.Core.Platform;
using Sweepbox.Core.Running;
using Sweepbox.Core.Settings;

namespace Sweepbox.Desktop.Services;

/// <summary>Wires the core pieces together; one instance for the app's lifetime.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices(
        AppPaths paths,
        IReadOnlyList<PackageManager>? managers = null,
        Func<AppSettings, Task<ICommandRunner>>? runnerFactory = null)
    {
        Paths = paths;
        Settings = new SettingsStore(paths.SettingsFile);
        History = new RunHistoryStore(paths.HistoryFile);
        managers ??= PackageManager.ForThisOS;
        runnerFactory ??= async settings =>
            new ProcessCommandRunner(await ShellEnvironment.ResolvePathAsync(settings.ExtraPath), paths.AskPassReasonFile);
        _runnerFactory = runnerFactory;
        Engine = new MaintenanceEngine(() => Settings.Current, runnerFactory, managers, History, paths.LogDirectory);
        Inventory = new PackageInventory(() => Settings.Current, runnerFactory, managers);
        Scheduler = new Scheduler(Engine, () => Settings.Current, History);

        Engine.RunCompleted += Notify;
        Settings.Changed += s => TryApplyLaunchAtLogin(s.LaunchAtLogin);
    }

    private readonly Func<AppSettings, Task<ICommandRunner>> _runnerFactory;

    public AppPaths Paths { get; }
    public SettingsStore Settings { get; }
    public RunHistoryStore History { get; }
    public MaintenanceEngine Engine { get; }
    public Scheduler Scheduler { get; }
    public PackageInventory Inventory { get; }

    public void Start()
    {
        // Keep the login item pointing at the current executable (it may have moved after an update).
        // Not when the settings file couldn't be read: the defaults would remove the user's login item.
        if (!Settings.LoadFailed)
            TryApplyLaunchAtLogin(Settings.Current.LaunchAtLogin);
        Scheduler.Start();
    }

    public Task RunNowAsync(params string[] onlyManagerIds) =>
        Engine.RunAsync(RunTrigger.Manual, onlyManagerIds.Length == 0 ? null : onlyManagerIds);

    /// <summary>Uninstalls the packages as one run; <c>null</c> when another run is in progress.</summary>
    /// <param name="onStarted">Called once the run is accepted, before its first log line.</param>
    public Task<RunReport?> UninstallAsync(IReadOnlyList<InstalledPackage> packages, Action? onStarted = null) =>
        Engine.UninstallAsync(packages, onStarted);

    /// <summary>Installs the packages as one run; <c>null</c> when another run is in progress.</summary>
    /// <param name="onStarted">Called once the run is accepted, before its first log line.</param>
    public Task<RunReport?> InstallAsync(IReadOnlyList<AvailablePackage> packages, Action? onStarted = null) =>
        Engine.InstallAsync(packages, onStarted);

    /// <summary>Whether installing an npm package adds a command; null when npm isn't found or couldn't tell.</summary>
    public async Task<bool?> NpmAddsCommandAsync(string name, CancellationToken cancellationToken)
    {
        if (Engine.Managers.OfType<NpmManager>().FirstOrDefault() is not { } npm)
            return null;
        var runner = await _runnerFactory(Settings.Current);
        return runner.ResolveExecutable(npm.ExecutableName) is { } executable
            ? await npm.AddsCommandAsync(runner, executable, name, cancellationToken)
            : null;
    }

    private void Notify(RunReport report)
    {
        var settings = Settings.Current;
        var failed = report.Outcome == Outcome.Failed;
        if (!((failed && settings.NotifyOnFailure) || (report.Outcome == Outcome.Succeeded && settings.NotifyOnSuccess)))
            return;
        var title = report.Trigger switch
        {
            RunTrigger.Uninstall => failed ? "Uninstall failed" : "Uninstall finished",
            RunTrigger.Install => failed ? "Install failed" : "Install finished",
            _ => failed ? "Maintenance failed" : "Maintenance finished",
        };
        Notifier.Show(title, MaintenanceEngine.IsMaintenance(report.Trigger) ? report.Summary : PackageRunBody(report));
    }

    /// <summary>The failed packages (each manager's failure message), or the summary when nothing failed.</summary>
    private static string PackageRunBody(RunReport report)
    {
        var failures = report.Managers
            .Where(m => m.Outcome == Outcome.Failed && !string.IsNullOrEmpty(m.Message))
            .Select(m => m.Message!)
            .ToList();
        return failures.Count > 0 ? string.Join("; ", failures) : report.Summary;
    }

    private static void TryApplyLaunchAtLogin(bool enabled)
    {
        try
        {
            LaunchAtLogin.Apply(enabled);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Could not update login item: {ex.Message}");
        }
    }

    public void Dispose()
    {
        Engine.Cancel();
        Scheduler.Dispose();
    }
}
