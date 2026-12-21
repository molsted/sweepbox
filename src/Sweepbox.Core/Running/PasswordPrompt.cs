namespace Sweepbox.Core.Running;

/// <summary>
/// Lets Homebrew ask for the administrator password through Sweepbox (macOS). Homebrew runs <c>sudo -A</c> when
/// <c>SUDO_ASKPASS</c> is set, and sudo runs that program and reads the password from its standard output. Sweepbox
/// points it at its own executable, which then shows a password window instead of starting the app.
/// sudo and Homebrew pass on almost no other environment, so the step being run is handed over in a small file
/// that only exists while that step runs.
/// </summary>
public static class PasswordPrompt
{
    public const string AskPassVariable = "SUDO_ASKPASS";

    /// <summary>The variables to add to a step: <c>SUDO_ASKPASS</c> for steps that may prompt, on macOS only.</summary>
    public static IReadOnlyDictionary<string, string> Environment(CommandSpec spec, string? processPath, bool isMacOS) =>
        spec.AllowPasswordPrompt && isMacOS && !string.IsNullOrEmpty(processPath)
            ? new Dictionary<string, string> { [AskPassVariable] = processPath }
            : new Dictionary<string, string>();

    /// <summary>True when this process was started by sudo as the password helper of a Sweepbox step.</summary>
    public static bool IsAskPassInvocation(string? sudoAskPass, string? processPath) =>
        !string.IsNullOrEmpty(sudoAskPass) && !string.IsNullOrEmpty(processPath) &&
        string.Equals(sudoAskPass, processPath, StringComparison.Ordinal);

    /// <summary>Writes the step description (readable by this user only); disposing the result deletes the file.</summary>
    public static IDisposable WriteReason(string reasonFile, string reason)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var writer = new StreamWriter(reasonFile, options))
            writer.Write(reason);
        return new Deleter(reasonFile);
    }

    /// <summary>The step that may ask for a password right now, or null when no step does.</summary>
    public static string? ReadReason(string reasonFile)
    {
        try
        {
            var text = File.ReadAllText(reasonFile).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed class Deleter(string path) : IDisposable
    {
        public void Dispose()
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
