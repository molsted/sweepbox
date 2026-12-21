using Avalonia;
using Avalonia.Controls;
using Sweepbox.Core.Running;
using Sweepbox.Core.Settings;

namespace Sweepbox.Desktop.Services;

/// <summary>
/// Sweepbox started by sudo as the password helper of a Homebrew step (see <see cref="PasswordPrompt"/>): shows the
/// password window and prints the password for sudo. Nothing is logged, and no instance lock is taken (the app
/// holds it).
/// </summary>
internal static class AskPass
{
    /// <summary>True when this process should be the password helper rather than the app.</summary>
    public static bool IsRequested() =>
        OperatingSystem.IsMacOS() &&
        PasswordPrompt.IsAskPassInvocation(Environment.GetEnvironmentVariable(PasswordPrompt.AskPassVariable), Environment.ProcessPath);

    /// <summary>0 with the password on stdout when OK was chosen; 1 (sudo then fails the step) otherwise.</summary>
    public static int Run(string[] args)
    {
        // Only while a Sweepbox step that may prompt is running; anything else gets no window.
        if (PasswordPrompt.ReadReason(AppPaths.Default().AskPassReasonFile) is not { } reason)
            return 1;
        App.AskPassReason = reason;
        Program.BuildAvaloniaApp(showInDock: true).StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);
        var password = App.AskPassPassword;
        App.AskPassPassword = null;
        if (password is null)
            return 1;
        using (var stdout = Console.OpenStandardOutput())
        using (var writer = new StreamWriter(stdout))
        {
            writer.Write(password);
            writer.Write('\n');
        }
        return 0;
    }
}
