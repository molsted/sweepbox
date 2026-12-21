using Sweepbox.Core.Running;
using Sweepbox.Core.Settings;

namespace Sweepbox.Core.Managers;

public abstract class PackageManager
{
    /// <summary>Short id, e.g. "brew".</summary>
    public abstract string Id { get; }

    public abstract string DisplayName { get; }

    /// <summary>Name used in running text, e.g. "npm" rather than "npm (global)".</summary>
    public virtual string ShortName => DisplayName;

    /// <summary>Name of the executable to look up on PATH.</summary>
    public abstract string ExecutableName { get; }

    public abstract bool IsSupportedOnThisOS { get; }

    public abstract bool IsEnabled(AppSettings settings);

    /// <summary>The commands for one maintenance run, in order. Steps that free disk space have IsCleanup set.</summary>
    public abstract IReadOnlyList<CommandSpec> BuildSteps(AppSettings settings, string executable);

    /// <summary>
    /// Directories that cleanup steps shrink. Their total size is measured before the first and after the
    /// last cleanup step to report how much space was freed.
    /// </summary>
    public virtual Task<IReadOnlyList<string>> GetCleanupLocationsAsync(ICommandRunner runner, string executable, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>What this manager has installed. The default is an empty inventory.</summary>
    public virtual Task<ManagerInventory> ListInstalledAsync(ICommandRunner runner, string executable, CancellationToken cancellationToken) =>
        Task.FromResult(new ManagerInventory(Id, DisplayName, [], null));

    /// <summary>
    /// How much disk space each package occupies. Every input package is in the result, null when unknown.
    /// The default knows nothing.
    /// </summary>
    public virtual Task<IReadOnlyDictionary<PackageKey, PackageSize?>> MeasureAsync(ICommandRunner runner, string executable,
        IReadOnlyList<InstalledPackage> packages, CancellationToken cancellationToken) =>
        Task.FromResult(Unknown(packages));

    /// <summary>A result mapping every package to null.</summary>
    protected static IReadOnlyDictionary<PackageKey, PackageSize?> Unknown(IEnumerable<InstalledPackage> packages)
    {
        var result = new Dictionary<PackageKey, PackageSize?>();
        foreach (var p in packages)
            result[PackageKey.Of(p)] = null;
        return result;
    }

    /// <summary>
    /// Runs a query and returns the last line that is an absolute path (stderr may be mixed into the output),
    /// or null when the query fails or prints none.
    /// </summary>
    protected static async Task<string?> QueryRootAsync(ICommandRunner runner, string executable,
        IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken, params string[] args)
    {
        var output = await MeasureProbeAsync(runner, executable, environment, cancellationToken, args);
        if (!output.Succeeded)
            return null;
        return output.Lines.Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && Path.IsPathRooted(l));
    }

    /// <summary>The command that uninstalls one package.</summary>
    public virtual CommandSpec BuildUninstallStep(AppSettings settings, string executable, InstalledPackage package) =>
        throw new NotSupportedException($"{ShortName} can't uninstall packages.");

    /// <summary>True for packages that must not be offered for uninstall.</summary>
    public virtual bool IsProtected(string packageName) => false;

    /// <summary>How long a listing probe may take.</summary>
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(60);

    protected sealed record ProbeOutput(CommandResult Result, IReadOnlyList<string> Lines)
    {
        public int ExitCode => Result.ExitCode;
        public bool Succeeded => Result.Success;
    }

    /// <summary>Runs a quick query command and returns its result and output lines.</summary>
    protected static async Task<ProbeOutput> ProbeAsync(ICommandRunner runner, string executable,
        IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken, params string[] args) =>
        await ProbeAsync(runner, executable, environment, ListTimeout, cancellationToken, args);

    private static async Task<ProbeOutput> ProbeAsync(ICommandRunner runner, string executable,
        IReadOnlyDictionary<string, string> environment, TimeSpan timeout, CancellationToken cancellationToken, string[] args)
    {
        var lines = new List<string>();
        var spec = new CommandSpec("Query " + string.Join(' ', args), executable, args) { Environment = environment, IsProbe = true };
        var result = await runner.RunAsync(spec, chunk => lines.AddRange(chunk.Split('\n')), timeout, cancellationToken);
        return new ProbeOutput(result, lines);
    }

    /// <summary>
    /// <see cref="ProbeAsync(ICommandRunner, string, IReadOnlyDictionary{string, string}, CancellationToken, string[])"/>
    /// for measuring: the runner reports a cancelled command as a failed result, so throw
    /// <see cref="OperationCanceledException"/> instead, before and after, so cancellation never reads as "unknown".
    /// </summary>
    protected static async Task<ProbeOutput> MeasureProbeAsync(ICommandRunner runner, string executable,
        IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken, params string[] args)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var output = await ProbeAsync(runner, executable, environment, cancellationToken, args);
        cancellationToken.ThrowIfCancellationRequested();
        return output;
    }

    /// <summary>An inventory with the given packages (usually none) and an error saying why listing failed.</summary>
    protected ManagerInventory ListFailed(string command, ProbeOutput output, IReadOnlyList<InstalledPackage>? packages = null)
    {
        var reason = FailureReason(output, ListTimeout);
        System.Diagnostics.Trace.WriteLine(
            $"{ShortName} listing failed: {command}{reason}{Environment.NewLine}{string.Join(Environment.NewLine, output.Lines)}");
        return new(Id, DisplayName, packages ?? [], $"Couldn't list {ShortName} packages: \"{command}\" failed{reason}");
    }

    /// <summary>" (exit 1): last line." or " (timed out after 60 s)."</summary>
    private static string FailureReason(ProbeOutput output, TimeSpan timeout)
    {
        if (output.Result.TimedOut)
            return $" (timed out after {timeout.TotalSeconds:0} s).";
        var last = output.Lines.Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? output.Result.Error;
        return $" (exit {output.ExitCode})" + (last is null ? "" : ": " + last) + ".";
    }

    /// <summary>
    /// Packages matching <paramref name="term"/> (already cleaned by <see cref="SearchTerm.Clean"/>), at most
    /// <paramref name="limit"/> per kind. Throws <see cref="InvalidOperationException"/> when searching fails.
    /// The default finds nothing.
    /// </summary>
    public virtual Task<IReadOnlyList<AvailablePackage>> SearchAsync(ICommandRunner runner, string executable, string term, int limit,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AvailablePackage>>([]);

    /// <summary>The command that installs one package found by <see cref="SearchAsync"/>.</summary>
    public virtual CommandSpec BuildInstallStep(AppSettings settings, string executable, AvailablePackage package) =>
        throw new NotSupportedException($"{ShortName} can't install packages.");

    /// <summary>Throws unless the name is one Sweepbox may pass to a package manager.</summary>
    protected static void RequireSafeName(string name)
    {
        if (!PackageNames.IsSafe(name))
            throw new ArgumentException($"\"{name}\" isn't a package name Sweepbox will install.", nameof(name));
    }

    /// <summary>How long one search probe may take; registries can be slow, but typing shouldn't wait long.</summary>
    protected static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(20);

    /// <summary>A probe for searching: short timeout, and cancellation throws rather than reading as a failure.</summary>
    protected static async Task<ProbeOutput> SearchProbeAsync(ICommandRunner runner, string executable,
        IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken, params string[] args)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var output = await ProbeAsync(runner, executable, environment, SearchTimeout, cancellationToken, args);
        cancellationToken.ThrowIfCancellationRequested();
        return output;
    }

    /// <summary>The exception for a search command that failed, with its reason; also written to Trace.</summary>
    protected InvalidOperationException SearchFailed(string command, ProbeOutput output)
    {
        var reason = FailureReason(output, SearchTimeout);
        System.Diagnostics.Trace.WriteLine(
            $"{ShortName} search failed: {command}{reason}{Environment.NewLine}{string.Join(Environment.NewLine, output.Lines)}");
        return new InvalidOperationException($"\"{command}\" failed{reason}");
    }

    /// <summary>Runs a quick query command (e.g. <c>brew --cache</c>) and returns its last line if it is an absolute path.</summary>
    protected static async Task<string?> QueryPathAsync(ICommandRunner runner, string executable,
        IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken, params string[] args)
    {
        var output = await ProbeAsync(runner, executable, environment, TimeSpan.FromSeconds(30), cancellationToken, args);
        var last = output.Lines.Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return output.ExitCode == 0 && last is not null && Path.IsPathRooted(last) ? last : null;
    }

    public static IReadOnlyList<PackageManager> All { get; } = [new BrewManager(), new ChocoManager(), new NpmManager()];

    public static IReadOnlyList<PackageManager> ForThisOS => All.Where(m => m.IsSupportedOnThisOS).ToList();

    /// <summary>"Homebrew and npm" / "Chocolatey and npm" - for UI text that should match the platform.</summary>
    public static string JoinNames(IEnumerable<PackageManager> managers)
    {
        var names = managers.Select(m => m.ShortName).ToList();
        return names.Count switch
        {
            0 => "your package managers",
            1 => names[0],
            _ => string.Join(", ", names[..^1]) + " and " + names[^1],
        };
    }
}
