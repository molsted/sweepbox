using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Sweepbox.Desktop.Views;

/// <summary>What the uninstall (or install) confirmation shows: one line per package, plus any notes.</summary>
public sealed record UninstallConfirmation(IReadOnlyList<string> Lines, IReadOnlyList<string> Notes, bool IsInstall = false)
{
    public string WindowTitle => IsInstall ? "Install packages" : "Uninstall packages";
    public string Heading => IsInstall ? "Install these packages?" : "Uninstall packages?";
    public string Intro => IsInstall ? "Sweepbox will install:" : "Sweepbox will uninstall:";
    public string ActionText => IsInstall ? "Install" : "Uninstall";
    public string Footer => IsInstall
        ? "The output appears in the Live log. Packages that fail aren't installed."
        : "The output appears in the Live log. Packages that fail stay installed.";
    public string Summary => (Lines.Count == 1 ? "1 package" : $"{Lines.Count} packages") + (IsInstall ? " will be installed." : " will be removed.");
    public bool HasNotes => Notes.Count > 0;
}

/// <summary>Asks before uninstalling (or installing) the ticked packages. Closes with true to go ahead.</summary>
public partial class UninstallConfirmDialog : Window
{
    public UninstallConfirmDialog() => InitializeComponent();

    private void OnUninstall(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
