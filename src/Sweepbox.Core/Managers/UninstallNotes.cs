using Sweepbox.Core.Settings;

namespace Sweepbox.Core.Managers;

/// <summary>Extra lines for the uninstall and install confirmations, based on what is selected and how it will run.</summary>
public static class UninstallNotes
{
    public static IReadOnlyList<string> For(AppSettings settings, IReadOnlyCollection<InstalledPackage> packages, bool isElevated)
    {
        var notes = new List<string>();
        if (settings.Brew.Autoremove && packages.Any(p => p.ManagerId == "brew"))
            notes.Add("Homebrew will also remove dependencies that nothing else uses.");
        if (settings.Choco.ElevateWithUac && !isElevated && packages.Any(p => p.ManagerId == "choco"))
            notes.Add(UacNote);
        return notes;
    }

    public static IReadOnlyList<string> ForInstall(AppSettings settings, IReadOnlyCollection<AvailablePackage> packages, bool isElevated) =>
        settings.Choco.ElevateWithUac && !isElevated && packages.Any(p => p.ManagerId == "choco") ? [UacNote] : [];

    private const string UacNote = "You'll be asked for administrator permission once per Chocolatey package.";
}
