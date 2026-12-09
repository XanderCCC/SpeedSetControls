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
    private TextBlock? _flashAvrdudeNote;
    private CancellationTokenSource? _flashCts;
    private bool _flashing;
    private FirmwarePicker _fwMain = null!;
    private Button _fwAdvanced = null!;
    private TextBlock _hexLabel = null!;

    private string? SelectedPanel => (_flashPort.SelectedItem as PortChoice)?.Module;

    private FirmwareAsset? _selectedAsset;

    private void UseFirmwareAsset(FirmwareAsset asset)
    {
        _selectedAsset = asset;
        UpdateHexLabel();
    }

    private void UpdateHexLabel()
    {
        var path = _s.FlashHexPath.Trim();
        if (_selectedAsset is not null)
            _hexLabel.Text = $"Firmware to flash: {_selectedAsset.FileName} (downloaded when the flash starts)";
        else
            _hexLabel.Text = path.Length == 0 ? "No firmware chosen yet." : $"Firmware to flash: {Path.GetFileName(path)}";
        _hexLabel.ToolTip = _selectedAsset?.Url ?? path;
    }

    /// <summary>The Firmware tab is always there; only its Advanced button (DEV builds, own file, avrdude) needs Developer mode.</summary>
    private void UpdateFirmwareTab()
    {
        if (_firmwareTab is null)
        {
            _firmwareTab = Tab("Firmware", BuildFirmware());
            _tabs.Items.Add(_firmwareTab);
        }

        _fwAdvanced.Visibility = _s.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;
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
        if (!e.Cancel)
            FirmwarePicker.Cleanup(); // leftovers from an interrupted flash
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

        p.Children.Add(Heading("Firmware"));
        p.Children.Add(Note("The 375 firmware published with the project's releases. Click one to download it and use it."));
        _fwMain = new FirmwarePicker(a => !a.IsBench, () => SelectedPanel, UseFirmwareAsset, "No 375 firmware for that panel in the latest releases.");
        p.Children.Add(_fwMain);
        _flashPort.SelectionChanged += (_, _) => _fwMain.Refilter();

        _hexLabel = new TextBlock { Margin = new Thickness(0, 10, 0, 0), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        p.Children.Add(_hexLabel);
        UpdateHexLabel();

        _fwAdvanced = new Button { Content = "Advanced...", Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        _fwAdvanced.Click += (_, _) => OpenAdvancedFirmware();
        p.Children.Add(_fwAdvanced);
        if (ResolveAvrdude() is null)
            p.Children.Add(Note("The flash program (avrdude) was not found. Install the Arduino IDE, or turn on Developer mode and choose avrdude.exe under Advanced."));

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

    private void OpenAdvancedFirmware()
    {
        var p = Page();
        p.Children.Add(Heading("Developer builds (DEV)"));
        p.Children.Add(Note("Bench and test builds from the project's releases. Each shows DEV and its code name. Not for the finished desk."));
        p.Children.Add(new FirmwarePicker(a => a.IsBench, () => SelectedPanel, UseFirmwareAsset, "No DEV builds for that panel in the latest releases."));

        p.Children.Add(Heading("Your own firmware file"));
        p.Children.Add(TextRow("Your own firmware file (.hex)", _s.FlashHexPath, v =>
        {
            _s.FlashHexPath = v;
            _selectedAsset = v.Length == 0 ? _selectedAsset : null; // your own file replaces a list choice
            UpdateHexLabel();
        }, Browse.File, "Firmware (*.hex)|*.hex|All files (*.*)|*.*"));

        p.Children.Add(Heading("Arduino IDE / avrdude"));
        p.Children.Add(TextRow("avrdude.exe (blank = use the one from the Arduino IDE)", _s.FlashAvrdudePath, v =>
        {
            _s.FlashAvrdudePath = v;
            UpdateAvrdudeNote();
        }, Browse.File, "avrdude (avrdude.exe)|avrdude.exe|All files (*.*)|*.*"));
        _flashAvrdudeNote = Note("");
        p.Children.Add(_flashAvrdudeNote);
        UpdateAvrdudeNote();

        var window = new Window
        {
            Title = "Firmware - advanced",
            Owner = this,
            Width = 560,
            Height = 600,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        };
        window.Closed += (_, _) =>
        {
            _fwMain.Refilter();
            UpdateHexLabel();
        };
        window.ShowDialog();
    }

    private void UpdateAvrdudeNote()
    {
        if (_flashAvrdudeNote is null)
            return;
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

        var hex = _selectedAsset is null ? _s.FlashHexPath.Trim() : "";
        if (_selectedAsset is null && (hex.Length == 0 || !File.Exists(hex)))
        {
            MessageBox.Show(this, "Pick a firmware file from the list first.", "Flash firmware", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var avrdude = ResolveAvrdude();
        if (avrdude is null || !File.Exists(avrdude.Value.Exe))
        {
            MessageBox.Show(this, "I can't find avrdude.exe. Install the Arduino IDE (or, in Developer mode, choose avrdude.exe under Advanced).", "Flash firmware", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var hexName = _selectedAsset?.FileName ?? Path.GetFileName(hex);
        var warning = FlashChecks.PreflashWarning(hexName, choice.Module, choice.Firmware);
        var question = $"Flash {hexName} onto {choice.Port}?"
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
        FlashLog($"Flashing {hexName} to {choice.Port}...");

        FlashResult result;
        var downloaded = false;
        try
        {
            if (_selectedAsset is not null)
            {
                FlashLog("Downloading the firmware from GitHub...");
                FirmwarePicker.Cleanup();
                using var client = FirmwareCatalogue.CreateClient();
                hex = await new FirmwareCatalogue(client).DownloadAsync(_selectedAsset, FirmwarePicker.Folder);
                downloaded = true;
            }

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

        if (downloaded)
            FirmwarePicker.Cleanup(); // the downloaded file is only needed for the flash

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
