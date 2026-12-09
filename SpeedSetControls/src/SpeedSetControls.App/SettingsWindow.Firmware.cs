using System.IO;
using System.Windows;
using System.Windows.Controls;
using SpeedSetControls.Core.Connection;
using SpeedSetControls.Core.Flashing;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.App;

/// <summary>The Firmware tab: flash a panel's Arduino from the app. Developer mode only.</summary>
public sealed partial class SettingsWindow
{
    private TabItem? _firmwareTab;
    private ComboBox _flashPort = null!;
    private Button _flashButton = null!;
    private TextBox _flashLog = null!;
    private TextBlock _flashAvrdudeNote = null!;
    private CancellationTokenSource? _flashCts;
    private bool _flashing;
    private ListView _fwList = null!;
    private TextBlock _fwStatus = null!;
    private CheckBox _fwOnlyPanel = null!;
    private Action<string>? _setHexBox;
    private IReadOnlyList<FirmwareAsset> _fwAssets = Array.Empty<FirmwareAsset>();
    private bool _fwBusy;

    private static string FirmwareFolder => Path.Combine(AppContext.BaseDirectory, "firmware");

    private sealed record FwRow(FirmwareAsset Asset, string Panel, string Kind, string Release, string Date, string Size, string OnPc);

    private void UpdateFirmwareTab()
    {
        if (_s.DeveloperMode && _firmwareTab is null)
        {
            _firmwareTab = Tab("Firmware", BuildFirmware());
            _tabs.Items.Add(_firmwareTab);
        }
        else if (!_s.DeveloperMode && _firmwareTab is not null && !_flashing)
        {
            _tabs.Items.Remove(_firmwareTab);
            _firmwareTab = null;
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_flashing)
        {
            MessageBox.Show(this, "A firmware flash is running. Wait for it to finish; stopping half way can leave the board needing a replug.",
                "Speed Set Controls", MessageBoxButton.OK, MessageBoxImage.Information);
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);
    }

    private StackPanel BuildFirmware()
    {
        var p = Page();
        p.Children.Add(Heading("Flash a panel's firmware"));
        p.Children.Add(Note("Puts the Arduino into flash mode, copies a .hex file onto it with avrdude, then asks the board who it is. "
            + "While this runs the panel's link is closed and the app will not open any COM port. The panel comes back by itself afterwards."));

        p.Children.Add(new TextBlock { Text = "Panel port", Margin = new Thickness(0, 10, 0, 0) });
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        var refresh = new Button { Content = "Refresh", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(refresh, Dock.Right);
        _flashPort = new ComboBox { DisplayMemberPath = "Label" };
        refresh.Click += (_, _) => RefreshFlashPorts();
        row.Children.Add(refresh);
        row.Children.Add(_flashPort);
        p.Children.Add(row);
        p.Children.Add(Note("Pick the port the panel normally uses (the one the app connects to), not a bootloader port."));
        RefreshFlashPorts();

        p.Children.Add(Heading("Firmware on GitHub"));
        p.Children.Add(Note("The firmware files published with the project's releases. Click one to download it and use it."));
        var fwButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var fwRefresh = new Button { Content = "Check GitHub", Padding = new Thickness(12, 3, 12, 3) };
        fwRefresh.Click += async (_, _) => await LoadFirmwareListAsync();
        _fwOnlyPanel = new CheckBox { Content = "Only the selected panel's files", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        _fwOnlyPanel.Click += (_, _) => ShowFirmwareList();
        _flashPort.SelectionChanged += (_, _) => ShowFirmwareList();
        fwButtons.Children.Add(fwRefresh);
        fwButtons.Children.Add(_fwOnlyPanel);
        p.Children.Add(fwButtons);

        var grid = new GridView();
        void Col(string header, string path, double width) =>
            grid.Columns.Add(new GridViewColumn { Header = header, Width = width, DisplayMemberBinding = new System.Windows.Data.Binding(path) });
        Col("Panel", nameof(FwRow.Panel), 70);
        Col("Type", nameof(FwRow.Kind), 60);
        Col("Release", nameof(FwRow.Release), 110);
        Col("Date", nameof(FwRow.Date), 90);
        Col("Size", nameof(FwRow.Size), 60);
        Col("On this PC", nameof(FwRow.OnPc), 80);
        _fwList = new ListView { View = grid, Height = 170, Margin = new Thickness(0, 6, 0, 0), SelectionMode = SelectionMode.Single };
        _fwList.SelectionChanged += async (_, _) => await UseSelectedFirmwareAsync();
        p.Children.Add(_fwList);
        _fwStatus = Note("Not checked yet.");
        p.Children.Add(_fwStatus);

        p.Children.Add(TextRow("Firmware file in use (.hex) - or browse for your own", _s.FlashHexPath, v => _s.FlashHexPath = v, Browse.File,
            "Firmware (*.hex)|*.hex|All files (*.*)|*.*", set => _setHexBox = set));
        p.Children.Add(TextRow("avrdude.exe (blank = use the one from the Arduino IDE)", _s.FlashAvrdudePath, v =>
        {
            _s.FlashAvrdudePath = v;
            UpdateAvrdudeNote();
        }, Browse.File, "avrdude (avrdude.exe)|avrdude.exe|All files (*.*)|*.*"));
        _flashAvrdudeNote = Note("");
        p.Children.Add(_flashAvrdudeNote);
        UpdateAvrdudeNote();

        _flashButton = new Button { Content = "Flash firmware", Padding = new Thickness(16, 5, 16, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
        _flashButton.Click += async (_, _) => await FlashAsync();
        p.Children.Add(_flashButton);

        _flashLog = new TextBox
        {
            IsReadOnly = true,
            Height = 200,
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
        };
        p.Children.Add(_flashLog);
        return p;
    }

    private async Task LoadFirmwareListAsync()
    {
        if (_fwBusy)
            return;
        _fwBusy = true;
        _fwStatus.Text = "Checking GitHub...";
        try
        {
            using var client = FirmwareCatalogue.CreateClient();
            _fwAssets = await new FirmwareCatalogue(client).ListAsync();
            ShowFirmwareList();
        }
        catch (Exception ex)
        {
            _fwStatus.Text = $"Could not reach GitHub ({ex.Message}). Files already downloaded still work; or browse for a .hex file.";
        }
        finally
        {
            _fwBusy = false;
        }
    }

    private void ShowFirmwareList()
    {
        var panel = _fwOnlyPanel.IsChecked == true ? (_flashPort.SelectedItem as PortChoice)?.Module : null;
        var rows = _fwAssets
            .Where(a => panel is null || a.Panel is null || string.Equals(a.Panel, panel, StringComparison.OrdinalIgnoreCase))
            .Select(a => new FwRow(a, a.Panel ?? "?", a.IsBench ? "Bench" : "Real", a.PreRelease ? a.Release + " (pre)" : a.Release,
                a.Published?.ToLocalTime().ToString("d MMM yyyy") ?? "", $"{a.Size / 1024.0:0.#} KB",
                FirmwareCatalogue.IsDownloaded(FirmwareFolder, a) ? "yes" : ""))
            .ToList();

        _fwList.ItemsSource = rows;
        if (_fwAssets.Count > 0)
            _fwStatus.Text = rows.Count == 0 ? "No firmware files for that panel in the latest releases." : $"{rows.Count} file(s). Click one to download and use it.";
    }

    private async Task UseSelectedFirmwareAsync()
    {
        if (_fwList.SelectedItem is not FwRow row || _fwBusy || _flashing)
            return;

        _fwBusy = true;
        _fwStatus.Text = $"Downloading {row.Asset.FileName}...";
        try
        {
            using var client = FirmwareCatalogue.CreateClient();
            var path = await new FirmwareCatalogue(client).DownloadAsync(row.Asset, FirmwareFolder);
            _s.FlashHexPath = path;
            _setHexBox?.Invoke(path);
            _host.Changed();
            _fwStatus.Text = $"Using {row.Asset.FileName} ({row.Asset.Release}).";
        }
        catch (Exception ex)
        {
            _fwStatus.Text = $"Could not get that file: {ex.Message}";
        }
        finally
        {
            _fwBusy = false;
            ShowFirmwareList();
        }
    }

    private sealed record PortChoice(string Port, string Label, string? Module, string? Firmware);

    private void RefreshFlashPorts()
    {
        var keep = (_flashPort.SelectedItem as PortChoice)?.Port;
        var status = _host.Manager()?.GetStatus() ?? Array.Empty<ModuleStatus>();
        var choices = ConnectionManager.ListPorts().Select(port =>
        {
            var s = status.FirstOrDefault(m => m.Online && string.Equals(m.Port, port, StringComparison.OrdinalIgnoreCase));
            var label = s is null ? port : $"{port}  -  {s.Module.ToWire()} panel, firmware {s.Firmware ?? "?"}";
            return new PortChoice(port, label, s?.Module.ToWire(), s?.Firmware);
        }).ToList();

        _flashPort.ItemsSource = choices;
        _flashPort.SelectedItem = choices.FirstOrDefault(c => c.Port == keep) ?? (choices.Count == 1 ? choices[0] : null);
    }

    private (string Exe, string? Conf)? ResolveAvrdude()
    {
        if (!string.IsNullOrWhiteSpace(_s.FlashAvrdudePath))
        {
            var exe = _s.FlashAvrdudePath.Trim();
            if (Directory.Exists(exe))
                exe = Path.Combine(exe, "avrdude.exe");
            var conf = Path.Combine(Path.GetDirectoryName(exe) ?? "", "..", "etc", "avrdude.conf");
            if (!File.Exists(conf))
                conf = Path.Combine(Path.GetDirectoryName(exe) ?? "", "avrdude.conf");
            return (exe, File.Exists(conf) ? Path.GetFullPath(conf) : null);
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var root = Path.Combine(local, "Arduino15", "packages", "arduino", "tools", "avrdude");
        return FlashChecks.FindAvrdude(
            new[] { root },
            r => Directory.Exists(r) ? Directory.GetDirectories(r) : Array.Empty<string>(),
            File.Exists);
    }

    private void UpdateAvrdudeNote()
    {
        var found = ResolveAvrdude();
        _flashAvrdudeNote.Text = found is null
            ? "avrdude was not found. Install the Arduino IDE, or browse to avrdude.exe."
            : $"Using: {found.Value.Exe}";
    }

    private void FlashLog(string text)
    {
        _flashLog.AppendText(text + Environment.NewLine);
        _flashLog.ScrollToEnd();
    }

    private async Task FlashAsync()
    {
        if (_flashing)
            return;

        if (_flashPort.SelectedItem is not PortChoice choice)
        {
            MessageBox.Show(this, "Pick the panel's COM port first.", "Flash firmware", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var hex = _s.FlashHexPath.Trim();
        if (hex.Length == 0 || !File.Exists(hex))
        {
            MessageBox.Show(this, "Choose a firmware .hex file first.", "Flash firmware", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var avrdude = ResolveAvrdude();
        if (avrdude is null || !File.Exists(avrdude.Value.Exe))
        {
            MessageBox.Show(this, "I can't find avrdude.exe. Install the Arduino IDE or browse to it.", "Flash firmware", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var warning = FlashChecks.PreflashWarning(Path.GetFileName(hex), choice.Module, choice.Firmware);
        var question = $"Flash {Path.GetFileName(hex)} onto {choice.Port}?"
            + (warning is null ? "" : $"\n\nWARNING: {warning}")
            + "\n\nThe panel will be offline for about 20 seconds.";
        if (MessageBox.Show(this, question, "Flash firmware",
                MessageBoxButton.YesNo, warning is null ? MessageBoxImage.Question : MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _flashing = true;
        _flashButton.IsEnabled = false;
        _flashPort.IsEnabled = false;
        _flashLog.Clear();
        _flashCts = new CancellationTokenSource();
        FlashLog($"Flashing {Path.GetFileName(hex)} to {choice.Port}...");

        FlashResult result;
        try
        {
            var manager = _host.Manager();
            using var hold = manager?.HoldScanning();
            manager?.ReleasePort(choice.Port);

            var progress = new Progress<string>(FlashLog);
            var request = new FlashRequest(choice.Port, hex, avrdude.Value.Exe, avrdude.Value.Conf);
            var flasher = new FirmwareFlasher(new WindowsFlashIo());
            result = await Task.Run(() => flasher.RunAsync(request, progress, _flashCts.Token));
        }
        catch (Exception ex)
        {
            result = new FlashResult(false, "The flash stopped with an error.", Details: ex.Message);
        }

        FlashLog("");
        FlashLog((result.Success ? "DONE: " : "FAILED: ") + result.Summary);
        if (result.Warning is not null)
            FlashLog("WARNING: " + result.Warning);
        if (!string.IsNullOrWhiteSpace(result.Details))
            FlashLog(result.Details);

        _flashCts.Dispose();
        _flashCts = null;
        _flashing = false;
        _flashButton.IsEnabled = true;
        _flashPort.IsEnabled = true;
        RefreshFlashPorts();
        UpdateFirmwareTab();
    }
}
