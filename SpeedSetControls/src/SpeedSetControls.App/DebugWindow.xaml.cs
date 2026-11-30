using System.Diagnostics;
using System.Windows;

namespace SpeedSetControls.App;

/// <summary>
/// Live view of what the app is doing: every protocol line to and from the panels (TX / RX), sim writes and app messages.
/// The log file records the same things whether or not this window is open, and always includes PING / PONG.
/// </summary>
public partial class DebugWindow : Window
{
    private const int MaxChars = 300_000;
    private const int KeepChars = 150_000;

    private readonly string? _logFolder;

    public DebugWindow(string? logFile, string? logFolder)
    {
        InitializeComponent();
        _logFolder = logFolder;
        FileText.Text = logFile is null ? "File logging is unavailable (see the main window)." : $"Logging to {logFile}";
    }

    /// <summary>Adds one line. Call on the UI thread. <paramref name="category"/> is TX, RX, SIM or APP.</summary>
    public void AddLine(string category, string text)
    {
        if (PauseBox.IsChecked == true)
            return;

        var isTraffic = category is "TX" or "RX";
        if (isTraffic)
        {
            if (TrafficBox.IsChecked != true)
                return;
            if (PingBox.IsChecked != true && (text.EndsWith(": PING", StringComparison.Ordinal) || text.EndsWith(": PONG", StringComparison.Ordinal)))
                return;
        }

        Output.AppendText($"{DateTime.Now:HH:mm:ss.fff} {category,-3} {text}{Environment.NewLine}");

        if (Output.Text.Length > MaxChars)
            Output.Text = Output.Text[^KeepChars..];

        Output.ScrollToEnd();
    }

    private void OnClearClick(object sender, RoutedEventArgs e) => Output.Clear();

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Output.Text);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Another program has the clipboard open; try again.
        }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        if (_logFolder is null)
            return;

        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_logFolder}\"") { UseShellExecute = true });
    }
}
