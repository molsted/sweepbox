using Sweepbox.Core.Engine;
using Sweepbox.Core.Managers;

namespace Sweepbox.Tests;

public sealed class SearchTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sweepbox-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("zoom")]
    [InlineData("visual-studio-code")]
    [InlineData("@angular/cli")]
    [InlineData("homebrew/cask-fonts/font-x")]
    [InlineData("c++")]
    [InlineData("7zip.install")]
    public void Safe_package_names_are_accepted(string name) => Assert.True(PackageNames.IsSafe(name));

    [Theory]
    [InlineData("-rf")]
    [InlineData("a b")]
    [InlineData("../x")]
    [InlineData("x/../y")]
    [InlineData("a\u0007")]
    [InlineData("/abs")]
    [InlineData("a/b/c/d")]
    [InlineData("")]
    [InlineData("a/")]
    [InlineData("scope/name@")]
    public void Unsafe_package_names_are_refused(string name) => Assert.False(PackageNames.IsSafe(name));

    [Fact]
    public void A_package_name_longer_than_214_characters_is_refused()
    {
        Assert.True(PackageNames.IsSafe(new string('a', 214)));
        Assert.False(PackageNames.IsSafe(new string('a', 215)));
    }

    [Theory]
    [InlineData("  zoom ", "zoom")]
    [InlineData("--help", "help")]
    [InlineData("-rf", "rf")]
    [InlineData("/zo+m/", "zo+m")]
    [InlineData("z", "z")]
    public void Search_terms_are_cleaned_so_they_cannot_be_read_as_options(string raw, string expected) =>
        Assert.Equal(expected, SearchTerm.Clean(raw));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("--")]
    [InlineData("//")]
    [InlineData("a\nb")]
    [InlineData(null)]
    public void Search_terms_that_must_not_be_searched_are_null(string? raw) => Assert.Null(SearchTerm.Clean(raw));

    [Fact]
    public void A_search_term_longer_than_100_characters_is_not_searched()
    {
        Assert.NotNull(SearchTerm.Clean(new string('a', 100)));
        Assert.Null(SearchTerm.Clean(new string('a', 101)));
    }

    [Fact]
    public void An_installed_cask_hides_the_same_cask_but_not_a_formula_of_that_name()
    {
        var found = AvailableFilter.Exclude(
            [new("brew", "zoom", null, PackageKind.Cask), new("brew", "zoom", null, PackageKind.Formula)],
            [new InstalledPackage("brew", "zoom", "6.2", PackageKind.Cask)]);

        Assert.Equal(PackageKind.Formula, Assert.Single(found).Kind);
    }

    [Fact]
    public void An_installed_chocolatey_package_hides_itself_and_its_variants_ignoring_case()
    {
        var found = AvailableFilter.Exclude(
            [new("choco", "git", null, PackageKind.Package), new("choco", "git.install", null, PackageKind.Package),
             new("choco", "GIT.portable", null, PackageKind.Package), new("choco", "gitkraken", null, PackageKind.Package)],
            [new InstalledPackage("choco", "Git", "2.47", PackageKind.Package)]);

        Assert.Equal(["gitkraken"], found.Select(p => p.Name));
    }

    [Fact]
    public void Npm_packages_match_by_exact_name_and_only_within_their_manager()
    {
        var found = AvailableFilter.Exclude(
            [new("npm", "@angular/cli", null, PackageKind.Package), new("npm", "@Angular/cli", null, PackageKind.Package),
             new("npm", "wget", null, PackageKind.Package)],
            [new InstalledPackage("npm", "@angular/cli", "19", PackageKind.Package),
             new InstalledPackage("brew", "wget", "1.25", PackageKind.Formula)]);

        Assert.Equal(["@Angular/cli", "wget"], found.Select(p => p.Name));
    }

    [Fact]
    public void Latest_maintenance_ignores_install_runs()
    {
        var history = new RunHistoryStore(Path.Combine(_dir, "history.json"));
        var maintenance = new RunReport { Trigger = RunTrigger.Scheduled };
        history.Add(maintenance);
        history.Add(new RunReport { Trigger = RunTrigger.Install });

        Assert.Same(maintenance, history.LatestMaintenance);
        Assert.Equal(RunTrigger.Install, history.Latest!.Trigger);
    }

    [Fact]
    public void Only_scheduled_and_manual_runs_count_as_maintenance()
    {
        Assert.True(MaintenanceEngine.IsMaintenance(RunTrigger.Scheduled));
        Assert.True(MaintenanceEngine.IsMaintenance(RunTrigger.Manual));
        Assert.False(MaintenanceEngine.IsMaintenance(RunTrigger.Uninstall));
        Assert.False(MaintenanceEngine.IsMaintenance(RunTrigger.Install));
    }
}
