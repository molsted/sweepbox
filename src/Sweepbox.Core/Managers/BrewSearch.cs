using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sweepbox.Core.Managers;

/// <summary>Reads the output of <c>brew search</c> and <c>brew info --json=v2</c> for searching.</summary>
internal static partial class BrewSearch
{
    /// <summary>Names from <c>brew search --cask|--formula</c>, one per line; anything that isn't a safe name is skipped.</summary>
    public static IReadOnlyList<string> ParseNames(IEnumerable<string> lines, int limit) =>
        [.. lines.Select(l => l.Trim()).Where(PackageNames.IsSafe).Distinct(StringComparer.Ordinal).Take(limit)];

    /// <summary>
    /// Description and "may ask for a password" per name, from the <c>casks</c> and <c>formulae</c> arrays. Entries are
    /// keyed by both their short and their tap-qualified name. A cask with a <c>pkg</c> or <c>installer</c> artifact
    /// runs an installer that usually asks for an administrator password.
    /// </summary>
    public static IReadOnlyDictionary<string, (string? Desc, bool MayNeedPassword)> ParseInfo(string json)
    {
        var result = new Dictionary<string, (string?, bool)>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("casks", out var casks) && casks.ValueKind == JsonValueKind.Array)
        {
            foreach (var cask in casks.EnumerateArray())
            {
                var entry = (Text(cask, "desc"), NeedsPassword(cask));
                Add(Text(cask, "token"), entry);
                Add(Text(cask, "full_token"), entry);
            }
        }
        if (root.TryGetProperty("formulae", out var formulae) && formulae.ValueKind == JsonValueKind.Array)
        {
            foreach (var formula in formulae.EnumerateArray())
            {
                var entry = (Text(formula, "desc"), false);
                Add(Text(formula, "name"), entry);
                Add(Text(formula, "full_name"), entry);
            }
        }
        return result;

        void Add(string? key, (string?, bool) entry)
        {
            if (key is not null)
                result[key] = entry;
        }

        static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        static bool NeedsPassword(JsonElement cask) =>
            cask.TryGetProperty("artifacts", out var artifacts) && artifacts.ValueKind == JsonValueKind.Array &&
            artifacts.EnumerateArray().Any(a => a.ValueKind == JsonValueKind.Object &&
                (a.TryGetProperty("pkg", out _) || a.TryGetProperty("installer", out _)));
    }

    [GeneratedRegex(@"No available (?:formula|cask) with the name ""(?<name>[^""]+)""|Cask '(?<name>[^']+)' is unavailable",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnknownNameRegex();

    /// <summary>The name a failed <c>brew info</c> reports as unknown (brew stops at the first), or null.</summary>
    public static string? UnknownName(IEnumerable<string> lines) =>
        lines.Select(l => UnknownNameRegex().Match(l)).FirstOrDefault(m => m.Success)?.Groups["name"].Value;

    /// <summary>True when <c>brew search</c> failed only because nothing matched.</summary>
    public static bool IsNoMatches(IEnumerable<string> lines) =>
        lines.Any(l => l.Contains("No formulae or casks found", StringComparison.OrdinalIgnoreCase));
}
