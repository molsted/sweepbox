using System.Text.Json;
using Sweepbox.Core.Running;
using Sweepbox.Core.Settings;

namespace Sweepbox.Core.Managers;

public sealed class NpmManager : PackageManager
{
    private static readonly Dictionary<string, string> Env = new()
    {
        ["npm_config_update_notifier"] = "false",
        ["npm_config_fund"] = "false",
        ["npm_config_audit"] = "false",
        ["npm_config_color"] = "false",
        ["npm_config_progress"] = "false",
    };

    public override string Id => "npm";
    public override string DisplayName => "npm (global)";
    public override string ShortName => "npm";
    public override string ExecutableName => "npm";
    public override bool IsSupportedOnThisOS => true;
    public override bool IsEnabled(AppSettings settings) => settings.Npm.Enabled;

    public override IReadOnlyList<CommandSpec> BuildSteps(AppSettings settings, string executable)
    {
        var s = settings.Npm;
        var steps = new List<CommandSpec>();
        void Add(string description, params string[] args) =>
            steps.Add(new CommandSpec(description, executable, args) { Environment = Env });

        if (s.UpdateGlobals) Add("Update global packages", "update", "--global");
        switch (s.CacheMode)
        {
            case NpmCacheMode.Verify: Clean("Verify and garbage-collect cache", "cache", "verify"); break;
            case NpmCacheMode.Clean: Clean("Clear cache", "cache", "clean", "--force"); break;
        }
        return steps;

        void Clean(string description, params string[] args) =>
            steps.Add(new CommandSpec(description, executable, args) { Environment = Env, IsCleanup = true });
    }

    public override async Task<IReadOnlyList<string>> GetCleanupLocationsAsync(ICommandRunner runner, string executable, CancellationToken cancellationToken) =>
        await QueryPathAsync(runner, executable, Env, cancellationToken, "config", "get", "cache") is { } cache ? [cache] : [];

    public override async Task<ManagerInventory> ListInstalledAsync(ICommandRunner runner, string executable, CancellationToken cancellationToken)
    {
        var output = await ProbeAsync(runner, executable, Env, cancellationToken, "ls", "--global", "--depth=0", "--json");
        // npm exits non-zero for harmless problems such as extraneous packages, so trust the JSON, not the exit code.
        // stdout and stderr share one stream, so npm warnings can surround the JSON: keep only the outermost braces.
        var text = string.Join('\n', output.Lines);
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
            text = text[start..(end + 1)];
        var packages = ParseGlobals(text);
        return packages is null
            ? ListFailed("npm ls --global --depth=0 --json", output)
            : new ManagerInventory(Id, DisplayName, packages, null);
    }

    /// <summary>Each package is its folder under the global root; scoped names are nested folders. Linked ones are unknown.</summary>
    public override async Task<IReadOnlyDictionary<PackageKey, PackageSize?>> MeasureAsync(ICommandRunner runner, string executable,
        IReadOnlyList<InstalledPackage> packages, CancellationToken cancellationToken)
    {
        var result = Unknown(packages).ToDictionary();
        if (packages.Count == 0 || await QueryRootAsync(runner, executable, Env, cancellationToken, "root", "-g") is not { } root)
            return result;

        return await Task.Run(() =>
        {
            foreach (var p in packages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var folder = Path.Combine([root, .. p.Name.Split('/')]);
                // A linked package (`npm link`) is someone's checkout elsewhere, not space this install takes.
                if (Directory.Exists(folder) && !File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                    result[PackageKey.Of(p)] = new PackageSize(DiskUsage.Measure([folder], cancellationToken), false);
            }
            return (IReadOnlyDictionary<PackageKey, PackageSize?>)result;
        }, cancellationToken);
    }

    /// <summary>
    /// <c>npm search --json</c>, read from the registry. The term goes after <c>--</c> so it can never be an option.
    /// </summary>
    public override async Task<IReadOnlyList<AvailablePackage>> SearchAsync(ICommandRunner runner, string executable, string term,
        int limit, CancellationToken cancellationToken)
    {
        var output = await SearchProbeAsync(runner, executable, Env, cancellationToken,
            "search", "--json", $"--searchlimit={limit}", "--", term);
        if (!output.Succeeded)
            throw SearchFailed($"npm search {term}", output);
        return ParseSearch(string.Join('\n', output.Lines), limit) ?? throw SearchFailed($"npm search {term}", output);
    }

    /// <summary>
    /// Parses <c>npm search --json</c>: the first complete JSON array in the output (warnings may come before or
    /// after it). Keeps safe, unprotected names. Null when there is no array.
    /// </summary>
    internal static IReadOnlyList<AvailablePackage>? ParseSearch(string text, int limit)
    {
        using var doc = FirstJson(text, '[');
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array)
            return null;
        return
        [
            .. doc.RootElement.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.Object)
                .Select(e => (Name: Text(e, "name"), Description: Text(e, "description"),
                    Publisher: e.TryGetProperty("publisher", out var pub) && pub.ValueKind == JsonValueKind.Object ? Text(pub, "username") : null))
                .Where(e => e.Name is not null && PackageNames.IsSafe(e.Name) && !IsProtectedName(e.Name))
                .Select(e => new AvailablePackage("npm", e.Name!, e.Description, PackageKind.Package, Publisher: e.Publisher))
                .Take(limit),
        ];

        static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    /// <summary>
    /// Whether installing the package adds a command (<c>npm view &lt;name&gt; bin --json</c> lists one). Most npm
    /// packages are libraries, which add nothing when installed globally. Null when npm couldn't tell.
    /// </summary>
    public async Task<bool?> AddsCommandAsync(ICommandRunner runner, string executable, string name, CancellationToken cancellationToken)
    {
        RequireSafeName(name);
        var output = await SearchProbeAsync(runner, executable, Env, cancellationToken, "view", name, "bin", "--json");
        if (!output.Succeeded)
            return null;
        var text = string.Join('\n', output.Lines).Trim();
        if (text.Length == 0)
            return false; // npm prints nothing for a package without a bin field
        using var doc = FirstJson(text, '[', '{', '"');
        return doc is null ? null : HasCommand(doc.RootElement);

        static bool HasCommand(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Object => e.EnumerateObject().Any(),
            JsonValueKind.String => e.GetString() is { Length: > 0 },
            JsonValueKind.Array => e.EnumerateArray().Any(HasCommand),
            _ => false,
        };
    }

    /// <summary>The first complete JSON value starting at one of <paramref name="starts"/>, ignoring text around it.</summary>
    private static JsonDocument? FirstJson(string text, params char[] starts)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (!starts.Contains((char)bytes[i]))
                continue;
            try
            {
                var reader = new Utf8JsonReader(bytes.AsSpan(i));
                return JsonDocument.ParseValue(ref reader);
            }
            catch (JsonException)
            {
            }
        }
        return null;
    }

    public override CommandSpec BuildInstallStep(AppSettings settings, string executable, AvailablePackage package)
    {
        RequireSafeName(package.Name);
        return new($"Install {package.Name}", executable, ["install", "--global", package.Name]) { Environment = Env };
    }

    public override CommandSpec BuildUninstallStep(AppSettings settings, string executable, InstalledPackage package) =>
        new($"Uninstall {package.Name}", executable, ["uninstall", "--global", package.Name]) { Environment = Env };

    public override bool IsProtected(string packageName) => IsProtectedName(packageName);

    /// <summary>npm and corepack ship with Node.js and must not be uninstalled from here.</summary>
    private static bool IsProtectedName(string name) =>
        name.Equals("npm", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("corepack", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Parses <c>npm ls --global --depth=0 --json</c>. Returns null when the output isn't a JSON object,
    /// and an empty list when there is no "dependencies" object. Hides npm and corepack.
    /// </summary>
    internal static IReadOnlyList<InstalledPackage>? ParseGlobals(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            if (!doc.RootElement.TryGetProperty("dependencies", out var deps) || deps.ValueKind != JsonValueKind.Object)
                return [];

            return
            [
                .. deps.EnumerateObject()
                    .Where(dep => !IsProtectedName(dep.Name))
                    .Select(dep => new InstalledPackage("npm", dep.Name,
                        dep.Value.ValueKind == JsonValueKind.Object
                            && dep.Value.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                            ? v.GetString()
                            : null,
                        PackageKind.Package)),
            ];
        }
    }
}
