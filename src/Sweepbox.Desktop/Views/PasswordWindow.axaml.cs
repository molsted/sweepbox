using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Sweepbox.Desktop.Views;

/// <summary>
/// The administrator password window shown when Homebrew's sudo asks through Sweepbox. <see cref="Password"/> is set
/// only when OK was chosen; it closes by itself after two minutes.
/// </summary>
public partial class PasswordWindow : Window
{
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(2);
    private readonly DispatcherTimer _giveUp;

    public PasswordWindow() : this("")
    {
    }

    public PasswordWindow(string reason)
    {
        InitializeComponent();
        ReasonText.Text = $"To: {reason}";
        _giveUp = new DispatcherTimer(GiveUpAfter, DispatcherPriority.Normal, (_, _) => Close());
        Opened += (_, _) =>
        {
            Activate();
            PasswordBox.Focus();
        };
        Closed += (_, _) => _giveUp.Stop();
    }

    public string? Password { get; private set; }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        Password = PasswordBox.Text ?? "";
        PasswordBox.Text = "";
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    // Return in the password box means OK; the window's default button (Return elsewhere) is Cancel.
    private void OnPasswordKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        OnOk(sender, e);
    }
}
