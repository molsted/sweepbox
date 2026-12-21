using Sweepbox.Core.Engine;
using Sweepbox.Core.Managers;
using Sweepbox.Core.Running;
using Sweepbox.Core.Settings;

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
    [InlineData("- -rf", "rf")]
    [InlineData("/--help/", "help")]
    [InlineData("-- --source=x", "source=x")]
    [InlineData("- /.*/", ".*")]
    [InlineData("//x//", "x")]
    public void Search_terms_are_cleaned_so_they_cannot_be_read_as_options(string raw, string expected) =>
        Assert.Equal(expected, SearchTerm.Clean(raw));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("--")]
    [InlineData("//")]
    [InlineData("- / - /")]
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

    // ---- Homebrew ----

    private const string ZoomInfo = """
        {"formulae":[],"casks":[
          {"token":"zoom","full_token":"zoom","desc":"Video communication and virtual meeting platform",
           "artifacts":[{"uninstall":[{"pkgutil":"us.zoom.pkg"}]},{"pkg":["zoomusInstallerFull.pkg"]},{"zap":[]}]},
          {"token":"visual-studio-code","full_token":"visual-studio-code","desc":"Open-source code editor",
           "artifacts":[{"app":["Visual Studio Code.app"]},{"binary":["code"]}]},
          {"token":"some-installer","full_token":"some-installer","desc":null,
           "artifacts":[{"installer":[{"script":"x"}]}]}
        ]}
        """;

    private const string WgetInfo = """
        {"formulae":[{"name":"wget","full_name":"wget","desc":"Internet file retriever"},
                     {"name":"tool","full_name":"user/tap/tool","desc":"A tap tool"}],"casks":[]}
        """;

    [Fact]
    public void Brew_search_names_skip_headers_blank_lines_and_unsafe_names()
    {
        var names = BrewSearch.ParseNames(["==> Casks", "zoom", "", "  zoom-rooms ", "-evil", "Warning: something", "user/tap/x"], 20);

        Assert.Equal(["zoom", "zoom-rooms", "user/tap/x"], names);
    }

    [Fact]
    public void Brew_search_names_stop_at_the_limit()
    {
        Assert.Equal(["a", "b"], BrewSearch.ParseNames(["a", "b", "c"], 2));
    }

    [Fact]
    public void Brew_info_gives_descriptions_and_flags_casks_with_installer_packages()
    {
        var info = BrewSearch.ParseInfo(ZoomInfo);

        Assert.Equal(("Video communication and virtual meeting platform", true), info["zoom"]);
        Assert.Equal(("Open-source code editor", false), info["visual-studio-code"]);
        Assert.Equal(((string?)null, true), info["some-installer"]);
    }

    [Fact]
    public void Brew_info_maps_formulae_by_short_and_tap_qualified_name()
    {
        var info = BrewSearch.ParseInfo(WgetInfo);

        Assert.Equal(("Internet file retriever", false), info["wget"]);
        Assert.Equal(("A tap tool", false), info["user/tap/tool"]);
    }

    [Theory]
    [InlineData("Error: No available formula with the name \"stale\".")]
    [InlineData("Error: No available cask with the name \"stale\".")]
    [InlineData("Error: Cask 'stale' is unavailable: No Cask with this name exists.")]
    public void Brew_info_errors_name_the_unknown_package(string line) =>
        Assert.Equal("stale", BrewSearch.UnknownName(["Warning: x", line]));

    private static FakeRunner BrewSearchRunner()
    {
        var runner = new FakeRunner();
        runner.ProbeAnswers["search --cask -- zoom"] = "zoom\nvisual-studio-code\n";
        runner.ProbeAnswers["search --formula -- zoom"] = "wget\n";
        runner.ProbeAnswers["info --json=v2 --cask zoom visual-studio-code"] = ZoomInfo;
        runner.ProbeAnswers["info --json=v2 --formula wget"] = WgetInfo;
        return runner;
    }

    [Fact]
    public async Task Brew_search_merges_casks_and_formulae_with_descriptions()
    {
        var found = await new BrewManager().SearchAsync(BrewSearchRunner(), "/fake/brew", "zoom", 20, CancellationToken.None);

        Assert.Equal(
            [
                new AvailablePackage("brew", "zoom", "Video communication and virtual meeting platform", PackageKind.Cask, true),
                new AvailablePackage("brew", "visual-studio-code", "Open-source code editor", PackageKind.Cask),
                new AvailablePackage("brew", "wget", "Internet file retriever", PackageKind.Formula),
            ],
            found);
    }

    [Fact]
    public async Task Brew_search_probes_carry_the_brew_environment_and_a_short_timeout()
    {
        var runner = BrewSearchRunner();

        await new BrewManager().SearchAsync(runner, "/fake/brew", "zoom", 20, CancellationToken.None);

        Assert.All(runner.Probes, p => Assert.Equal("1", p.Environment["HOMEBREW_NO_AUTO_UPDATE"]));
    }

    [Fact]
    public async Task Brew_search_with_no_matches_is_empty_not_an_error()
    {
        var runner = new FakeRunner();
        foreach (var kind in (string[])["--cask", "--formula"])
        {
            runner.ProbeAnswers[$"search {kind} -- zzz"] = "Error: No formulae or casks found for \"zzz\".";
            runner.ProbeExitCodes[$"search {kind} -- zzz"] = 1;
        }

        Assert.Empty(await new BrewManager().SearchAsync(runner, "/fake/brew", "zzz", 20, CancellationToken.None));
        Assert.DoesNotContain(runner.Probes, p => p.Arguments[0] == "info");
    }

    [Fact]
    public async Task A_failed_brew_search_throws_with_the_reason()
    {
        var runner = new FakeRunner();
        runner.ProbeAnswers["search --cask -- zoom"] = "Error: something broke";
        runner.ProbeExitCodes["search --cask -- zoom"] = 1;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new BrewManager().SearchAsync(runner, "/fake/brew", "zoom", 20, CancellationToken.None));
        Assert.Contains("something broke", ex.Message);
    }

    [Fact]
    public async Task Brew_info_retries_without_the_name_it_reports_as_unknown()
    {
        var runner = BrewSearchRunner();
        runner.ProbeAnswers["search --cask -- zoom"] = "stale\nzoom\n";
        runner.ProbeAnswers["info --json=v2 --cask stale zoom"] = "Error: Cask 'stale' is unavailable: No Cask with this name exists.";
        runner.ProbeExitCodes["info --json=v2 --cask stale zoom"] = 1;
        runner.ProbeAnswers["info --json=v2 --cask zoom"] = ZoomInfo;

        var found = await new BrewManager().SearchAsync(runner, "/fake/brew", "zoom", 20, CancellationToken.None);

        Assert.Equal(["zoom", "wget"], found.Select(p => p.Name));
        Assert.Equal("Video communication and virtual meeting platform", found[0].Description);
    }

    [Fact]
    public async Task Brew_info_drops_every_unknown_name_it_reports_one_at_a_time()
    {
        var runner = BrewSearchRunner();
        runner.ProbeAnswers["search --cask -- zoom"] = "stale1\nzoom\nstale2\n";
        runner.ProbeAnswers["info --json=v2 --cask stale1 zoom stale2"] = "Error: Cask 'stale1' is unavailable: No Cask with this name exists.";
        runner.ProbeExitCodes["info --json=v2 --cask stale1 zoom stale2"] = 1;
        runner.ProbeAnswers["info --json=v2 --cask zoom stale2"] = "Error: Cask 'stale2' is unavailable: No Cask with this name exists.";
        runner.ProbeExitCodes["info --json=v2 --cask zoom stale2"] = 1;
        runner.ProbeAnswers["info --json=v2 --cask zoom"] = ZoomInfo;

        var found = await new BrewManager().SearchAsync(runner, "/fake/brew", "zoom", 20, CancellationToken.None);

        Assert.Equal(["zoom", "wget"], found.Select(p => p.Name));
        Assert.True(found[0].MayNeedPassword);
    }

    [Fact]
    public async Task Brew_search_keeps_names_without_descriptions_when_info_keeps_failing()
    {
        var runner = BrewSearchRunner();
        runner.ProbeExitCodes["info --json=v2 --cask zoom visual-studio-code"] = 1;

        var found = await new BrewManager().SearchAsync(runner, "/fake/brew", "zoom", 20, CancellationToken.None);

        Assert.Equal(new AvailablePackage("brew", "zoom", null, PackageKind.Cask), found[0]);
    }

    [Fact]
    public void Brew_installs_casks_and_formulae_without_auto_updating()
    {
        var brew = new BrewManager();

        var cask = brew.BuildInstallStep(new AppSettings(), "/fake/brew", new("brew", "zoom", null, PackageKind.Cask));
        var formula = brew.BuildInstallStep(new AppSettings(), "/fake/brew", new("brew", "wget", null, PackageKind.Formula));

        Assert.Equal("Install zoom", cask.Description);
        Assert.Equal(["install", "--cask", "zoom"], cask.Arguments);
        Assert.Equal(["install", "--formula", "wget"], formula.Arguments);
        Assert.Equal("1", cask.Environment["HOMEBREW_NO_AUTO_UPDATE"]);
        Assert.Equal("1", cask.Environment["NONINTERACTIVE"]);
    }

    [Fact]
    public void Brew_refuses_to_install_an_unsafe_name() =>
        Assert.Throws<ArgumentException>(() =>
            new BrewManager().BuildInstallStep(new AppSettings(), "/fake/brew", new("brew", "--force", null, PackageKind.Cask)));

    // ---- npm ----

    private const string NpmSearchJson = """

        [
        {"name":"eslint","description":"An AST-based pattern checker for JavaScript.","version":"10.17.0","publisher":{"username":"eslintbot","email":"x@y"}}
        ,
        {"name":"d3-zoom","version":"3.0.0","description":null}
        ,
        {"name":"npm","description":"the package manager"}
        ,
        {"name":"-evil","description":"[not] safe"}
        ]
        npm warn something [x]
        """;

    [Fact]
    public void Npm_search_json_is_read_around_blank_lines_and_trailing_warnings()
    {
        var found = NpmManager.ParseSearch(NpmSearchJson, 20);

        Assert.Equal(
            [
                new AvailablePackage("npm", "eslint", "An AST-based pattern checker for JavaScript.", PackageKind.Package, Publisher: "eslintbot"),
                new AvailablePackage("npm", "d3-zoom", null, PackageKind.Package),
            ],
            found);
    }

    [Fact]
    public void An_empty_npm_search_is_an_empty_list() => Assert.Empty(NpmManager.ParseSearch("\n[]\n", 20)!);

    [Fact]
    public void Npm_search_output_without_json_is_null() => Assert.Null(NpmManager.ParseSearch("npm error code ENOTFOUND", 20));

    [Fact]
    public void Npm_search_stops_at_the_limit() => Assert.Single(NpmManager.ParseSearch(NpmSearchJson, 1)!);

    [Fact]
    public async Task Npm_search_puts_the_term_after_a_double_dash()
    {
        var runner = new FakeRunner();
        runner.ProbeAnswers["search --json --searchlimit=20 -- eslint"] = NpmSearchJson;

        var found = await new NpmManager().SearchAsync(runner, "/fake/npm", "eslint", 20, CancellationToken.None);

        Assert.Equal(["eslint", "d3-zoom"], found.Select(p => p.Name));
    }

    [Fact]
    public async Task A_failed_npm_search_throws()
    {
        var runner = new FakeRunner();
        runner.ProbeAnswers["search --json --searchlimit=20 -- eslint"] = "npm error network";
        runner.ProbeExitCodes["search --json --searchlimit=20 -- eslint"] = 1;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new NpmManager().SearchAsync(runner, "/fake/npm", "eslint", 20, CancellationToken.None));
    }

    [Theory]
    [InlineData("{\"eslint\":\"bin/eslint.js\"}", true)]
    [InlineData("[{\"eslint\":\"bin/eslint.js\"}]", true)]
    [InlineData("\"bin/tool.js\"", true)]
    [InlineData("{}", false)]
    [InlineData("", false)]
    public async Task Npm_view_bin_tells_whether_a_package_adds_a_command(string output, bool expected)
    {
        var runner = new FakeRunner();
        runner.ProbeAnswers["view eslint bin --json"] = output;

        Assert.Equal(expected, await new NpmManager().AddsCommandAsync(runner, "/fake/npm", "eslint", CancellationToken.None));
    }

    [Fact]
    public async Task Npm_view_bin_failing_is_unknown()
    {
        var runner = new FakeRunner();
        runner.ProbeExitCodes["view eslint bin --json"] = 1;

        Assert.Null(await new NpmManager().AddsCommandAsync(runner, "/fake/npm", "eslint", CancellationToken.None));
    }

    [Fact]
    public void Npm_installs_globally()
    {
        var step = new NpmManager().BuildInstallStep(new AppSettings(), "/fake/npm", new("npm", "@angular/cli", null, PackageKind.Package));

        Assert.Equal("Install @angular/cli", step.Description);
        Assert.Equal(["install", "--global", "@angular/cli"], step.Arguments);
        Assert.Equal("false", step.Environment["npm_config_fund"]);
    }

    [Fact]
    public void Npm_refuses_to_install_an_unsafe_name() =>
        Assert.Throws<ArgumentException>(() =>
            new NpmManager().BuildInstallStep(new AppSettings(), "/fake/npm", new("npm", "../x", null, PackageKind.Package)));

    // ---- Chocolatey ----

    [Fact]
    public void Choco_search_hides_chocolatey_itself_and_variants_of_listed_packages()
    {
        var found = ChocoManager.ParseSearch(
            ["git|2.47", "git.install|2.47", "chocolatey|2.4", "chocolatey-core.extension|1", "7zip.portable|24", "junk line", "-evil|1"], 20);

        Assert.Equal(["git", "7zip.portable"], found.Select(p => p.Name));
        Assert.All(found, p => Assert.Equal(PackageKind.Package, p.Kind));
    }

    [Fact]
    public void Choco_search_stops_at_the_limit() =>
        Assert.Equal(["a"], ChocoManager.ParseSearch(["a|1", "b|1"], 1).Select(p => p.Name));

    [Fact]
    public async Task Choco_search_matches_ids_only_and_pages_by_the_limit()
    {
        var runner = new FakeRunner();
        runner.ProbeAnswers["search git --limit-output --by-id-only --page-size=20"] = "git|2.47\ngitkraken|10\n";

        var found = await new ChocoManager(null).SearchAsync(runner, "/fake/choco", "git", 20, CancellationToken.None);

        Assert.Equal(["git", "gitkraken"], found.Select(p => p.Name));
    }

    [Fact]
    public async Task A_failed_choco_search_throws()
    {
        var runner = new FakeRunner();
        runner.ProbeExitCodes["search git --limit-output --by-id-only --page-size=20"] = 1;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ChocoManager(null).SearchAsync(runner, "/fake/choco", "git", 20, CancellationToken.None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Choco_installs_elevated_as_the_setting_says(bool elevate)
    {
        var settings = new AppSettings();
        settings.Choco.ElevateWithUac = elevate;

        var step = new ChocoManager(null).BuildInstallStep(settings, "/fake/choco", new("choco", "git", null, PackageKind.Package));

        Assert.Equal("Install git", step.Description);
        Assert.Equal(["install", "git", "--yes", "--no-progress", "--limit-output"], step.Arguments);
        Assert.Equal(elevate, step.Elevate);
    }

    [Fact]
    public void Choco_refuses_to_install_an_unsafe_name() =>
        Assert.Throws<ArgumentException>(() =>
            new ChocoManager(null).BuildInstallStep(new AppSettings(), "/fake/choco", new("choco", "a b", null, PackageKind.Package)));

    [Fact]
    public void Installing_chocolatey_packages_mentions_the_administrator_prompt()
    {
        var settings = new AppSettings();
        settings.Choco.ElevateWithUac = true;
        AvailablePackage[] choco = [new("choco", "git", null, PackageKind.Package)];

        Assert.Equal(["You'll be asked for administrator permission once per Chocolatey package."],
            UninstallNotes.ForInstall(settings, choco, isElevated: false));
        Assert.Empty(UninstallNotes.ForInstall(settings, choco, isElevated: true));
        Assert.Empty(UninstallNotes.ForInstall(settings, [new("npm", "x", null, PackageKind.Package)], isElevated: false));
    }
}
