namespace Sweepbox.Core.Managers;

/// <summary>A package a manager offers that isn't installed, found by searching.</summary>
/// <param name="MayNeedPassword">The installer is likely to ask for an administrator password (e.g. a cask with a .pkg).</param>
/// <param name="Publisher">Who published it, when the manager says (npm).</param>
public sealed record AvailablePackage(string ManagerId, string Name, string? Description, PackageKind Kind,
    bool MayNeedPassword = false, string? Publisher = null)
{
    public PackageKey Key => new(ManagerId, Name, Kind);
}

/// <summary>Which package names Sweepbox will pass to a package manager.</summary>
public static class PackageNames
{
    private const int MaxLength = 214;

    /// <summary>
    /// True for names that can't be read as an option or a path: letters, digits and <c>. _ - + @</c>,
    /// with <c>/</c> only between parts (an npm scope or a Homebrew tap, at most two), never starting with <c>-</c>.
    /// </summary>
    public static bool IsSafe(string name)
    {
        if (name.Length is 0 or > MaxLength || name[0] == '-')
            return false;
        var parts = name.Split('/');
        if (parts.Length > 3)
            return false;
        foreach (var part in parts)
        {
            if (part.Length == 0 || part is "." or ".." || part[0] == '-' || part[^1] == '@')
                return false;
            if (!part.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+' or '@'))
                return false;
        }
        return true;
    }
}

/// <summary>Turns what the user typed into a term that is safe to hand to a manager's search command.</summary>
public static class SearchTerm
{
    private const int MaxLength = 100;

    /// <summary>
    /// The trimmed term with leading dashes removed (so it can't be read as an option) and <c>/regex/</c> slashes
    /// removed (Homebrew would treat it as a regex), repeatedly, until neither is left. Null when there is nothing to search, the term is longer than
    /// 100 characters, or it contains control characters.
    /// </summary>
    public static string? Clean(string? raw)
    {
        if (raw is null || raw.Any(char.IsControl))
            return null;
        var term = raw.Trim();
        if (term.Length > MaxLength)
            return null;
        // Repeat until nothing changes: "- -rf", "/--help/" and "//x//" must not leave an option or a regex behind.
        string previous;
        do
        {
            previous = term;
            term = term.Trim().TrimStart('-').Trim();
            if (term.Length >= 2 && term[0] == '/' && term[^1] == '/')
                term = term[1..^1];
        }
        while (term != previous);
        return term.Length == 0 ? null : term;
    }
}

/// <summary>Removes search results that are already installed.</summary>
public static class AvailableFilter
{
    /// <summary>
    /// Drops results with the same manager, kind and name as an installed package (ignoring case for Chocolatey,
    /// where <c>X.install</c> and <c>X.portable</c> also count as installed when <c>X</c> is).
    /// </summary>
    public static IReadOnlyList<AvailablePackage> Exclude(IReadOnlyList<AvailablePackage> found, IReadOnlyList<InstalledPackage> installed)
    {
        var exact = installed.Where(p => p.ManagerId != "choco").Select(PackageKey.Of).ToHashSet();
        var choco = installed.Where(p => p.ManagerId == "choco")
            .SelectMany(p => (IEnumerable<string>)[p.Name, .. p.Companions ?? []])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return found.Where(p => p.ManagerId == "choco" ? !choco.Contains(ChocoBase(p.Name)) && !choco.Contains(p.Name) : !exact.Contains(p.Key))
            .ToList();
    }

    private static string ChocoBase(string name)
    {
        foreach (var suffix in (string[])[".install", ".portable"])
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return name[..^suffix.Length];
        return name;
    }
}
