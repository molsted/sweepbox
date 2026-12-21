using Sweepbox.Core.Running;

namespace Sweepbox.Tests;

public sealed class RunnerEnvironmentTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sweepbox-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly CommandSpec Prompting = new("Install zoom", "/fake/brew", ["install", "--cask", "zoom"]) { AllowPasswordPrompt = true };

    [Fact]
    public void A_step_that_may_prompt_points_sudo_at_sweepbox_on_macos()
    {
        var env = PasswordPrompt.Environment(Prompting, "/Applications/Sweepbox.app/Contents/MacOS/Sweepbox", isMacOS: true);

        Assert.Equal(new Dictionary<string, string> { ["SUDO_ASKPASS"] = "/Applications/Sweepbox.app/Contents/MacOS/Sweepbox" }, env);
    }

    [Fact]
    public void A_step_that_may_not_prompt_gets_no_password_helper() =>
        Assert.Empty(PasswordPrompt.Environment(Prompting with { AllowPasswordPrompt = false }, "/x/Sweepbox", isMacOS: true));

    [Fact]
    public void Other_systems_get_no_password_helper() =>
        Assert.Empty(PasswordPrompt.Environment(Prompting, "/x/Sweepbox", isMacOS: false));

    [Fact]
    public void An_unknown_process_path_gets_no_password_helper() =>
        Assert.Empty(PasswordPrompt.Environment(Prompting, null, isMacOS: true));

    [Fact]
    public void The_reason_file_holds_the_step_while_it_runs_and_is_removed_after()
    {
        var file = Path.Combine(_dir, "askpass-reason");

        using (PasswordPrompt.WriteReason(file, "Install zoom"))
            Assert.Equal("Install zoom", PasswordPrompt.ReadReason(file));

        Assert.False(File.Exists(file));
        Assert.Null(PasswordPrompt.ReadReason(file));
    }

    [Fact]
    public void Askpass_mode_needs_sudo_pointing_at_this_executable()
    {
        Assert.True(PasswordPrompt.IsAskPassInvocation("/x/Sweepbox", "/x/Sweepbox"));
        Assert.False(PasswordPrompt.IsAskPassInvocation(null, "/x/Sweepbox"));
        Assert.False(PasswordPrompt.IsAskPassInvocation("/other/helper", "/x/Sweepbox"));
        Assert.False(PasswordPrompt.IsAskPassInvocation("/x/Sweepbox", null));
    }
}
