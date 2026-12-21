using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Sweepbox.Core.Diagnostics;
using Sweepbox.Core.Engine;
using Sweepbox.Core.Running;
using Sweepbox.Core.Settings;
using Sweepbox.Desktop.Services;

namespace Sweepbox.Desktop;

internal static partial class Program
{
    private static string Usage => $"""
        Sweepbox - keeps {Core.Managers.PackageManager.JoinNames(Core.Managers.PackageManager.ForThisOS)} up to date and tidy.

        Usage:
          Sweepbox              Start the menu bar / tray app
          Sweepbox --dry-run    Show which commands a run would execute, then exit
          Sweepbox --run        Run maintenance once without UI, then exit (exit code 0 = success)
          Sweepbox --help       Show this help
        """;

    [STAThread]
    public static int Main(string[] args)
    {
        // sudo runs Sweepbox as the password helper of a Homebrew step: no log, no lock, just the window.
        if (AskPass.IsRequested())
            return AskPass.Run(args);

        var paths = AppPaths.Default();
        StartDiagnosticsLog(paths, args.Length > 0 ? args[0] : "app");

        if (args.Length > 0 && args[0] is "--help" or "-h" or "--dry-run" or "--run")
        {
            AttachParentConsole();
            return args[0] switch
            {
                "--dry-run" => DryRun(paths),
                "--run" => WithInstanceLock(paths, () => HeadlessRun(paths)),
                _ => Help(),
            };
        }

        return WithInstanceLock(paths, () =>
        {
            App.Paths = paths;
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
            return 0;
        });
    }

    // Also used by the XAML previewer.
    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(showInDock: false);

    /// <param name="showInDock">
    /// macOS: run as a regular app. The password helper needs it, so its window becomes the key window and typing
    /// goes into it rather than into the app that was in front.
    /// </param>
    public static AppBuilder BuildAvaloniaApp(bool showInDock)
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = showInDock })
            .WithInterFont()
            .LogToTrace();

    /// <summary>
    /// Single instance: hold an exclusive lock on a file for the lifetime of the process.
    /// A second instance retries for a few seconds first: after an in-place update the new
    /// instance can reach the lock while the old one is still shutting down.
    /// </summary>
    private static int WithInstanceLock(AppPaths paths, Func<int> body)
    {
        // Only opening the lock is retried. An IOException from the body itself must not run it again.
        FileStream? instanceLock = null;
        for (var attempt = 0; instanceLock is null; attempt++)
        {
            try
            {
                instanceLock = new FileStream(paths.LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                if (attempt >= 20) // 20 x 250 ms = 5 s
                {
                    Console.Error.WriteLine("Sweepbox is already running.");
                    return 2;
                }
                Thread.Sleep(250);
            }
        }

        using (instanceLock)
            return body();
    }

    /// <summary>
    /// Sends Trace output (notification, update and login-item diagnostics) to logs/sweepbox.log, which
    /// otherwise only reaches an attached debugger. Unhandled exceptions are recorded there as well.
    /// </summary>
    private static void StartDiagnosticsLog(AppPaths paths, string mode)
    {
        Trace.Listeners.Add(new FileTraceListener(Path.Combine(paths.LogDirectory, "sweepbox.log")));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Trace.WriteLine($"Unhandled exception: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Trace.WriteLine($"Unobserved task exception: {e.Exception}");
            e.SetObserved();
        };
        var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?";
        Trace.WriteLine($"Sweepbox {version} started ({mode}, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture})");
    }

    private static int Help()
    {
        Console.WriteLine(Usage);
        return 0;
    }

    private static int DryRun(AppPaths paths)
    {
        var settings = new SettingsStore(paths.SettingsFile).Current;
        var runner = new ProcessCommandRunner(ShellEnvironment.ResolvePathAsync(settings.ExtraPath).GetAwaiter().GetResult());
        Console.WriteLine($"Settings: {paths.SettingsFile}");
        Console.WriteLine($"Schedule: {(settings.ScheduleEnabled ? $"every {settings.IntervalHours} h" : "off")}");
        foreach (var manager in Core.Managers.PackageManager.ForThisOS)
        {
            Console.WriteLine();
            var exe = runner.ResolveExecutable(manager.ExecutableName);
            var state = !manager.IsEnabled(settings) ? "disabled" : exe is null ? "not installed" : exe;
            Console.WriteLine($"{manager.DisplayName}: {state}");
            if (exe is null || !manager.IsEnabled(settings))
                continue;
            foreach (var step in manager.BuildSteps(settings, exe))
                Console.WriteLine($"  {step.Description,-36} {step.CommandLine}{(step.Elevate ? "   (elevated)" : "")}");
        }
        return 0;
    }

    private static int HeadlessRun(AppPaths paths)
    {
        if (OperatingSystem.IsWindows())
            WindowsNotifications.Register();
        else if (OperatingSystem.IsMacOS())
            MacNotifications.Initialize(requestPermission: false); // --run never prompts for permission
        var services = new AppServices(paths);
        services.Engine.Output += Console.WriteLine;
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            services.Engine.Cancel();
        };
        var report = services.Engine.RunAsync(RunTrigger.Manual).GetAwaiter().GetResult();
        // Posting is asynchronous on macOS: give the run's notification up to 5 s to reach the system.
        // A completion callback arriving after the timeout is accepted: the process simply exits without it.
        Notifier.FlushAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        return report?.Outcome is Outcome.Succeeded or Outcome.Skipped ? 0 : 1;
    }

    /// <summary>The Windows build is a GUI exe; attach to the calling terminal so CLI output is visible.</summary>
    private static void AttachParentConsole()
    {
        if (OperatingSystem.IsWindows())
            AttachConsole(-1);
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);
}
