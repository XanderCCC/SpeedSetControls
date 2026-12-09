using System.IO;
using System.Windows;
using System.Windows.Controls;
using SpeedSetControls.Core.Flashing;

namespace SpeedSetControls.App;

/// <summary>
/// A list of firmware files from the project's GitHub releases. Clicking a row downloads the file (if needed) and reports its path.
/// The same control serves the main Firmware tab (375 builds) and the Advanced window (DEV builds).
/// </summary>
internal sealed class FirmwarePicker : StackPanel
{
    private static IReadOnlyList<FirmwareAsset> _cache = Array.Empty<FirmwareAsset>();

    private readonly Func<FirmwareAsset, bool> _filter;
    private readonly Func<string?> _panel;
    private readonly Action<string> _chosen;
    private readonly string _emptyText;
    private readonly ListView _list;
    private readonly TextBlock _status;
    private readonly CheckBox _onlyPanel;
    private bool _busy;

    /// <summary>Downloads are temporary: this folder is emptied before each download and when Settings closes.</summary>
    public static string Folder => Path.Combine(Path.GetTempPath(), "SpeedSetControls", "firmware");

    public static void Cleanup()
    {
        try
        {
            if (Directory.Exists(Folder))
                Directory.Delete(Folder, true);
        }
        catch
        {
            // in use or locked: harmless, it is in the temp folder
        }
    }

    private sealed record Row(FirmwareAsset Asset, string Panel, string Type, string Release, string Date);

    /// <param name="filter">Which assets this list shows.</param>
    /// <param name="panel">The panel of the selected port (LEFT, CENTRE, RIGHT), or null when unknown.</param>
    /// <param name="chosen">Called with the local path once a file is downloaded and picked.</param>
    /// <param name="emptyText">Shown when the filter leaves nothing.</param>
    public FirmwarePicker(Func<FirmwareAsset, bool> filter, Func<string?> panel, Action<string> chosen, string emptyText)
    {
        _filter = filter;
        _panel = panel;
        _chosen = chosen;
        _emptyText = emptyText;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var check = new Button { Content = "Check GitHub", Padding = new Thickness(12, 3, 12, 3) };
        check.Click += async (_, _) => await LoadAsync();
        _onlyPanel = new CheckBox { Content = "Only the selected panel's files", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        _onlyPanel.Click += (_, _) => Refilter();
        buttons.Children.Add(check);
        buttons.Children.Add(_onlyPanel);
        Children.Add(buttons);

        var grid = new GridView();
        void Col(string header, string path, double width) =>
            grid.Columns.Add(new GridViewColumn { Header = header, Width = width, DisplayMemberBinding = new System.Windows.Data.Binding(path) });
        Col("Panel", nameof(Row.Panel), 70);
        Col("Type", nameof(Row.Type), 120);
        Col("Release", nameof(Row.Release), 130);
        Col("Date", nameof(Row.Date), 90);
        _list = new ListView { View = grid, Height = 170, Margin = new Thickness(0, 6, 0, 0), SelectionMode = SelectionMode.Single };
        _list.SelectionChanged += async (_, _) => await UseSelectedAsync();
        Children.Add(_list);

        _status = new TextBlock { Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Text = "Not checked yet." };
        Children.Add(_status);

        if (_cache.Count > 0)
            Refilter();
    }

    /// <summary>Re-applies the filters (call when the selected port changes).</summary>
    public void Refilter()
    {
        var panel = _onlyPanel.IsChecked == true ? _panel() : null;
        var rows = _cache
            .Where(_filter)
            .Where(a => panel is null || a.Panel is null || string.Equals(a.Panel, panel, StringComparison.OrdinalIgnoreCase))
            .Select(a => new Row(a, a.Panel ?? "?", a.IsBench ? "DEV " + a.Codename : "375",
                a.PreRelease ? a.Release + " (pre)" : a.Release,
                a.Published?.ToLocalTime().ToString("d MMM yyyy") ?? ""))
            .ToList();

        _list.ItemsSource = rows;
        if (_cache.Count > 0)
            _status.Text = rows.Count == 0 ? _emptyText : $"{rows.Count} file(s). Click one to download and use it.";
    }

    private async Task LoadAsync()
    {
        if (_busy)
            return;
        _busy = true;
        _status.Text = "Checking GitHub...";
        try
        {
            using var client = FirmwareCatalogue.CreateClient();
            _cache = await new FirmwareCatalogue(client).ListAsync();
            Refilter();
        }
        catch (Exception ex)
        {
            _status.Text = $"Could not reach GitHub ({ex.Message}). You can still choose your own .hex in Advanced.";
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task UseSelectedAsync()
    {
        if (_list.SelectedItem is not Row row || _busy)
            return;

        _busy = true;
        _status.Text = $"Downloading {row.Asset.FileName}...";
        try
        {
            Cleanup(); // only ever keep the file in use
            using var client = FirmwareCatalogue.CreateClient();
            var path = await new FirmwareCatalogue(client).DownloadAsync(row.Asset, Folder);
            _chosen(path);
            _status.Text = $"Using {row.Asset.FileName} ({row.Asset.Release}).";
        }
        catch (Exception ex)
        {
            _status.Text = $"Could not get that file: {ex.Message}";
        }
        finally
        {
            _busy = false;
            var keep = _status.Text;
            Refilter();
            _status.Text = keep;
        }
    }
}
