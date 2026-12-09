using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SpeedSetControls.Core.Connection;
using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Mapping;
using SpeedSetControls.Core.Protocol;
using SpeedSetControls.Core.Settings;

namespace SpeedSetControls.App;

/// <summary>What the Settings window needs from the main window.</summary>
public sealed class SettingsHost
{
    public required PanelCatalogue Catalogue { get; init; }
    public required Func<SimBridge?> Bridge { get; init; }
    public required Func<ConnectionManager?> Manager { get; init; }

    /// <summary>Latest raw value of a panel input, or null if none has arrived.</summary>
    public required Func<string, int?> PanelInput { get; init; }

    /// <summary>Called after every edit: save and apply.</summary>
    public required Action Changed { get; init; }

    /// <summary>Put every setting back to its default.</summary>
    public required Action Reset { get; init; }

    public required Action OpenLogs { get; init; }
}

/// <summary>
/// The Settings window, in tabs. It edits the shared <see cref="AppSettings"/> and calls <see cref="SettingsHost.Changed"/>
/// after every edit so the main window can save and apply it. Code only, like the test page.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private static readonly string[] DetentNames =
        { "E (emergency)", "B3", "B2", "B1", "Off / coast", "P1", "P2", "P3", "P4" };

    private enum Browse { None, File, Folder }

    private readonly AppSettings _s;
    private readonly SettingsHost _host;
    private readonly TabControl _tabs = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };

    private CheckBox _followSim = null!;
    private CheckBox _manualOn = null!;
    private TextBlock _panelStatus = null!;
    private TextBlock _handleLive = null!;
    private TextBlock _detentStatus = null!;
    private readonly TextBox[] _detentBoxes = new TextBox[AppSettings.HandleDetentCount];
    private readonly int?[] _detents = new int?[AppSettings.HandleDetentCount];

    public SettingsWindow(AppSettings settings, SettingsHost host)
    {
        _s = settings;
        _host = host;

        Title = "Speed Set Controls - Settings";
        Width = 600;
        Height = 700;
        MinWidth = 520;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        if (_s.HandleDetents.Length == AppSettings.HandleDetentCount)
        {
            for (var i = 0; i < _detents.Length; i++)
                _detents[i] = _s.HandleDetents[i];
        }

        var tabs = _tabs;
        tabs.Margin = new Thickness(8);
        tabs.Items.Add(Tab("General", BuildGeneral()));
        tabs.Items.Add(Tab("Simulator", BuildSimulator()));
        tabs.Items.Add(Tab("Panels and lights", BuildPanels()));
        tabs.Items.Add(Tab("Calibration", BuildCalibration()));
        tabs.Items.Add(Tab("Realism", BuildRealism()));
        tabs.Items.Add(Tab("Logs", BuildLogs()));
        UpdateFirmwareTab();

        var close = new Button { Content = "Close", Padding = new Thickness(18, 4, 18, 4), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 12, 10), IsDefault = true };
        close.Click += (_, _) => Close();

        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(tabs);
        Content = root;

        Refresh();
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    // ---------- tabs ----------

    private StackPanel BuildGeneral()
    {
        var p = Page();
        p.Children.Add(Note("Nothing to switch on: when the app opens the desk (your panels) turns on and the app connects to the sim by itself. "
            + "It reconnects if the sim closes or you change train. The power button turns the desk off and on again; Connect sim disconnects or reconnects the sim."));

        p.Children.Add(Heading("The app and Windows"));
        var startup = Box("Start with Windows", _s.StartWithWindows,
            "Adds the app to your Windows startup. Only works from the published SpeedSetControls.exe, not from dotnet run.",
            v => _s.StartWithWindows = v);
        p.Children.Add(startup);
        if (!StartupRegistration.CanRegister)
            p.Children.Add(Note("Start with Windows needs the published SpeedSetControls.exe; it has no effect when run from dotnet."));
        p.Children.Add(Box("Start minimised", _s.StartMinimised, "Opens the window minimised to the taskbar.", v => _s.StartMinimised = v));
        p.Children.Add(Box("Close the app after the desk shuts down", _s.CloseAfterShutdown,
            "The green power button shuts the desk down safely (lamps off, needles eased to zero). With this on, the app closes once that has finished.",
            v => _s.CloseAfterShutdown = v));

        p.Children.Add(Heading("Developer"));
        var engineerRow = BuildEngineerRow();
        engineerRow.Visibility = _s.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;
        var portsRow = TextRow("Ignored COM ports (never opened or probed). Example: COM1, COM2", _s.IgnoredPorts,
            v => _s.IgnoredPorts = v, Browse.None);
        portsRow.Visibility = _s.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;
        p.Children.Add(Box("Developer mode", _s.DeveloperMode,
            "Shows the developer tools on the main window: live values, the log, the test page, self-test and reload mapping.",
            v =>
            {
                _s.DeveloperMode = v;
                engineerRow.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
                portsRow.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
                UpdateFirmwareTab();
            }));
        p.Children.Add(engineerRow);
        p.Children.Add(portsRow);

        p.Children.Add(Heading("Everything"));
        var reset = new Button { Content = "Restore all defaults", Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Put every setting back to its default? Your calibration is cleared too.",
                    "Restore defaults", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                _host.Reset();
        };
        p.Children.Add(reset);
        return p;
    }

    // The engineer code: a small box shown with Developer mode. Unlocks the deepest tools (dumps, recording, the debug window,
    // the emulator plug simulation, the test sim and the firmware Advanced options).
    private UIElement BuildEngineerRow()
    {
        var row = new StackPanel { Margin = new Thickness(18, 6, 0, 0) };
        var entry = new StackPanel { Orientation = Orientation.Horizontal };
        var box = new TextBox { Width = 90, VerticalAlignment = VerticalAlignment.Center };
        var unlock = new Button { Content = "Unlock", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        entry.Children.Add(new TextBlock { Text = "Engineer code ", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        entry.Children.Add(box);
        entry.Children.Add(unlock);

        var unlocked = new StackPanel { Orientation = Orientation.Horizontal };
        unlocked.Children.Add(new TextBlock { Text = "Engineer tools are unlocked.", VerticalAlignment = VerticalAlignment.Center });
        var lockButton = new Button { Content = "Lock", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
        unlocked.Children.Add(lockButton);

        var message = new TextBlock { Foreground = Brushes.Gray, Margin = new Thickness(0, 3, 0, 0) };

        void Show()
        {
            entry.Visibility = _s.EngineerUnlocked ? Visibility.Collapsed : Visibility.Visible;
            unlocked.Visibility = _s.EngineerUnlocked ? Visibility.Visible : Visibility.Collapsed;
        }

        void TryUnlock()
        {
            if (EngineerAccess.IsValid(box.Text))
            {
                _s.EngineerUnlocked = true;
                box.Text = "";
                message.Text = "";
                Show();
                UpdateFirmwareTab();
                _host.Changed();
            }
            else
            {
                message.Text = "That code is not right.";
            }
        }

        unlock.Click += (_, _) => TryUnlock();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                TryUnlock();
        };
        lockButton.Click += (_, _) =>
        {
            _s.EngineerUnlocked = false;
            Show();
            UpdateFirmwareTab();
            _host.Changed();
        };

        row.Children.Add(entry);
        row.Children.Add(unlocked);
        row.Children.Add(message);
        Show();
        return row;
    }

    private StackPanel BuildSimulator()
    {
        var p = Page();
        p.Children.Add(Note("Leave a box blank to use what the mapping file says. Changes apply the next time you connect."));

        p.Children.Add(Heading("Train Sim World"));
        p.Children.Add(TextRow("Address of the TSW API (blank = http://127.0.0.1:31270)", _s.TswBaseUrl, v => _s.TswBaseUrl = v, Browse.None));
        p.Children.Add(TextRow("API key file (CommAPIKey.txt; blank = look in Documents\\My Games)", _s.TswKeyFile, v => _s.TswKeyFile = v, Browse.File));

        p.Children.Add(Heading("Train Simulator Classic"));
        p.Children.Add(TextRow("RailDriver DLL (raildriver64.dll, or its folder; blank = search the usual places)", _s.RailDriverDllPath, v => _s.RailDriverDllPath = v, Browse.File));

        p.Children.Add(Heading("Mapping"));
        var combo = new ComboBox { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 300 };
        combo.Items.Add("Automatic (recommended)");
        var files = new List<string>();
        try
        {
            files = Directory.GetFiles(AppContext.BaseDirectory, "sim-mapping*.json")
                .Select(f => Path.GetFileName(f))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (IOException)
        {
            // an unreadable folder just leaves Automatic
        }

        foreach (var f in files)
            combo.Items.Add(f);
        var selected = files.FindIndex(f => string.Equals(f, _s.MappingFile, StringComparison.OrdinalIgnoreCase));
        combo.SelectedIndex = selected < 0 ? 0 : selected + 1;
        combo.SelectionChanged += (_, _) =>
        {
            _s.MappingFile = combo.SelectedIndex <= 0 ? "" : (string)combo.SelectedItem;
            _host.Changed();
        };
        p.Children.Add(combo);
        p.Children.Add(Note("Automatic uses the Classic mapping for Classic, and for Train Sim World picks the file that best matches the train you have loaded."));
        return p;
    }

    private StackPanel BuildPanels()
    {
        var p = Page();

        p.Children.Add(Heading("Panels"));
        p.Children.Add(Box("Panel self-test when USB panels connect", _s.SelfTest,
            "Hold every lamp on for 2 seconds, blink them, then sweep every gauge slowly through its full range.",
            v => _s.SelfTest = v));
        p.Children.Add(Note("Panels are recognised by the name each one reports, not by COM port, so you never have to say which port is which."));
        _panelStatus = new TextBlock { FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.DimGray };
        p.Children.Add(_panelStatus);

        p.Children.Add(Heading("Doors"));
        p.Children.Add(IntRow("Hold time for Door Release with All Release (milliseconds)", _s.DoorHoldMs, 0, 5000, v => _s.DoorHoldMs = v));

        p.Children.Add(Heading("Dial lights (speedometer and brake gauge)"));
        _followSim = Box("Controlled by the sim", _s.DialLightsFollowSim,
            "On: the sim decides when the dial lights are on (Classic: instrument lights on the touch screen; TSW: master key). Off: you decide with the box below.",
            v =>
            {
                // Handing control to the user: keep the lights exactly as the sim had them (the box shows that state).
                if (!v)
                    _s.DialLightsManualOn = _manualOn.IsChecked == true;

                _s.DialLightsFollowSim = v;
                Refresh();
            });
        p.Children.Add(_followSim);
        _manualOn = Box("Dial lights on", _s.DialLightsManualOn,
            "Greyed out while the sim controls the lights; it then shows what the sim is doing.",
            v => _s.DialLightsManualOn = v);
        _manualOn.Margin = new Thickness(24, 6, 0, 0);
        p.Children.Add(_manualOn);
        p.Children.Add(Note("Both dial lights are plain on/off in the current firmware, so there is no brightness setting for them."));

        p.Children.Add(Heading("Button and indicator lamps"));
        p.Children.Add(Fader("Lamp brightness", _s.LampBrightness, v => _s.LampBrightness = v));
        p.Children.Add(Note("Only lamps whose hardware can dim respond. On/off lamps stay on or off."));
        return p;
    }

    private StackPanel BuildCalibration()
    {
        var p = Page();

        p.Children.Add(Heading("Power / brake handle"));
        p.Children.Add(Note("With the real handle connected: move it to each notch and press Learn. Once all nine are learned, each notch picks its exact sim position. "
            + "Until then the handle is a straight line over its whole travel."));
        _handleLive = new TextBlock { Margin = new Thickness(0, 6, 0, 0), FontWeight = FontWeights.SemiBold };
        p.Children.Add(_handleLive);

        for (var i = 0; i < DetentNames.Length; i++)
        {
            var index = i;
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var learn = new Button { Content = "Learn", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(learn, Dock.Right);
            var name = new TextBlock { Text = DetentNames[i], Width = 120, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(name, Dock.Left);
            var box = new TextBox { Width = 80, HorizontalAlignment = HorizontalAlignment.Left, Text = _detents[i]?.ToString() ?? "" };
            _detentBoxes[i] = box;
            box.LostFocus += (_, _) => CommitDetentBox(index);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter)
                    CommitDetentBox(index);
            };
            learn.Click += (_, _) =>
            {
                if (_host.PanelInput(SimBridge.HandleControl) is not { } raw)
                {
                    MessageBox.Show(this, "No handle reading yet. Connect with USB panels and move the handle first.", "Learn", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                _detents[index] = raw;
                box.Text = raw.ToString();
                SaveDetents();
            };
            row.Children.Add(learn);
            row.Children.Add(name);
            row.Children.Add(box);
            p.Children.Add(row);
        }

        _detentStatus = new TextBlock { Margin = new Thickness(0, 6, 0, 0), Foreground = Brushes.DimGray };
        p.Children.Add(_detentStatus);
        var clear = new Button { Content = "Clear learned notches", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        clear.Click += (_, _) =>
        {
            for (var i = 0; i < _detents.Length; i++)
            {
                _detents[i] = null;
                _detentBoxes[i].Text = "";
            }

            SaveDetents();
        };
        p.Children.Add(clear);

        p.Children.Add(Box("Reverse the handle (straight-line mode only)", _s.HandleInvert,
            "Use if pushing the handle forward moves the sim the wrong way. Learned notches already include the direction.",
            v => _s.HandleInvert = v));
        p.Children.Add(IntRow("Dead band: ignore handle movements smaller than (0 to 100 counts)", _s.HandleDeadband, 0, 100, v => _s.HandleDeadband = v));

        p.Children.Add(Heading("Gauge needles"));
        p.Children.Add(Note("Find where each needle sits on its printed zero and its printed full mark (the sliders on the Test page in Developer mode drive a needle directly, 0 to 1000), "
            + "then enter them here. The sim's values are then spread across exactly that span."));
        foreach (var gauge in _host.Catalogue.Controls.Where(c => c.Kind == ControlKind.Gauge))
        {
            var name = gauge.Name;
            var trim = _s.GaugeTrims.TryGetValue(name, out var existing)
                ? existing
                : new GaugeTrim();
            var title = new TextBlock { Text = gauge.Label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
            p.Children.Add(title);
            p.Children.Add(IntRow("Zero position (0 to 1000)", trim.Zero, 0, 1000, v =>
            {
                trim.Zero = v;
                StoreTrim(name, trim);
            }));
            p.Children.Add(IntRow("Full-scale position (0 to 1000)", trim.Full, 0, 1000, v =>
            {
                trim.Full = v;
                StoreTrim(name, trim);
            }));
        }

        return p;
    }

    private StackPanel BuildRealism()
    {
        var p = Page();
        p.Children.Add(Heading("Brake gauges"));
        p.Children.Add(Box("Brake gauge needle weight", _s.RealismBrakeGauges,
            "The main reservoir and brake cylinder needles move with some weight: they chase the sim's value instead of jumping, and rise and fall at their own speeds. Off by default. No waver is added.",
            v => _s.RealismBrakeGauges = v));
        p.Children.Add(SecondsFader("Apply (rising)", _s.BrakeGaugeApplySeconds, v => _s.BrakeGaugeApplySeconds = v));
        p.Children.Add(SecondsFader("Release (falling)", _s.BrakeGaugeReleaseSeconds, v => _s.BrakeGaugeReleaseSeconds = v));
        p.Children.Add(Note("The time is how long the needle takes to cross the whole dial. The needle motors already smooth each move, so small values are fine."));

        p.Children.Add(Heading("Brake hold"));
        p.Children.Add(Box("Brake hold only at low speed", _s.RealismBrakeHoldLimit,
            "Presses of Brake hold are ignored above the limit speed, like the real train. Off by default.",
            v => _s.RealismBrakeHoldLimit = v));
        p.Children.Add(IntRow("Limit (mph, real 375 is 3, Armstrong model allows 6)", (int)Math.Round(_s.BrakeHoldLimitMph), 1, 20, v => _s.BrakeHoldLimitMph = v));

        p.Children.Add(Heading("Main reservoir"));
        p.Children.Add(Box("Simulated main reservoir", _s.RealismSimulatedReservoir,
            "For trains where the sim gives no main reservoir (the TSW 375/3). The needle builds from empty like a cold start, cycles between cut-in and cut-out, and dips as brakes are used. Ignored when the sim reports its own.",
            v => _s.RealismSimulatedReservoir = v));

        p.Children.Add(Heading("Speedometer"));
        p.Children.Add(Box("Speedo waver and junction jitter", _s.RealismSpeedoWaver,
            "A faint waver while moving, and now and then a small kick like a rail joint. Nothing is added when stopped.",
            v => _s.RealismSpeedoWaver = v));

        return p;
    }

    private StackPanel BuildLogs()
    {
        var p = Page();
        p.Children.Add(Heading("Log files"));
        p.Children.Add(TextRow("Folder for log files (blank = a logs folder beside the app)", _s.LogFolder, v => _s.LogFolder = v, Browse.Folder));
        var open = new Button { Content = "Open the logs folder", Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        open.Click += (_, _) => _host.OpenLogs();
        p.Children.Add(open);
        p.Children.Add(Note("A new log folder or file count takes effect the next time the app starts."));
        return p;
    }

    // ---------- calibration helpers ----------

    private void CommitDetentBox(int index)
    {
        var box = _detentBoxes[index];
        if (string.IsNullOrWhiteSpace(box.Text))
            _detents[index] = null;
        else if (int.TryParse(box.Text.Trim(), out var v))
            _detents[index] = Math.Clamp(v, ProtocolConstants.AnalogMin, ProtocolConstants.AnalogMax);

        box.Text = _detents[index]?.ToString() ?? "";
        SaveDetents();
    }

    private void SaveDetents()
    {
        _s.HandleDetents = _detents.All(d => d.HasValue) ? _detents.Select(d => d!.Value).ToArray() : Array.Empty<int>();
        _host.Changed();
        Refresh();
    }

    private void StoreTrim(string name, GaugeTrim trim)
    {
        if (trim.Zero == ProtocolConstants.GaugeMin && trim.Full == ProtocolConstants.GaugeMax)
            _s.GaugeTrims.Remove(name);
        else if (trim.Zero != trim.Full)
            _s.GaugeTrims[name] = trim;

        _host.Changed();
    }

    // ---------- building blocks ----------

    private static StackPanel Page() => new() { Margin = new Thickness(14, 8, 14, 14) };

    private static TabItem Tab(string header, StackPanel page) => new()
    {
        Header = header,
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
    };

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 16, 0, 2)
    };

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        Foreground = Brushes.Gray,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0)
    };

    private CheckBox Box(string text, bool value, string tip, Action<bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = value, ToolTip = tip, Margin = new Thickness(0, 6, 0, 0) };
        box.Click += (_, _) =>
        {
            set(box.IsChecked == true);
            _host.Changed();
        };
        return box;
    }

    private UIElement IntRow(string label, int value, int min, int max, Action<int> set)
    {
        var current = value;
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var box = new TextBox { Width = 70, Text = value.ToString(), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(box, Dock.Right);
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };

        void Commit()
        {
            if (int.TryParse(box.Text.Trim(), out var v))
            {
                v = Math.Clamp(v, min, max);
                if (v != current)
                {
                    current = v;
                    set(v);
                    _host.Changed();
                }
            }

            box.Text = current.ToString();
        }

        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                Commit();
        };
        row.Children.Add(box);
        row.Children.Add(text);
        return row;
    }

    private UIElement TextRow(string label, string value, Action<string> set, Browse browse, string? filter = null, Action<Action<string>>? bind = null)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });

        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        var box = new TextBox { Text = value };

        void Commit()
        {
            var text = box.Text.Trim();
            if (text == value)
                return;

            value = text;
            set(text);
            _host.Changed();
        }

        if (browse != Browse.None)
        {
            var button = new Button { Content = "Browse...", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
            DockPanel.SetDock(button, Dock.Right);
            button.Click += (_, _) =>
            {
                if (browse == Browse.File)
                {
                    var dialog = new OpenFileDialog { CheckFileExists = true };
                    if (filter is not null)
                        dialog.Filter = filter;
                    if (dialog.ShowDialog(this) == true)
                    {
                        box.Text = dialog.FileName;
                        Commit();
                    }
                }
                else
                {
                    var dialog = new OpenFolderDialog();
                    if (dialog.ShowDialog(this) == true)
                    {
                        box.Text = dialog.FolderName;
                        Commit();
                    }
                }
            };
            row.Children.Add(button);
        }

        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                Commit();
        };
        bind?.Invoke(text =>
        {
            box.Text = text;
            value = text;
        });
        row.Children.Add(box);
        panel.Children.Add(row);
        return panel;
    }

    private UIElement Fader(string label, int value, Action<int> set)
    {
        var panel = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var text = new TextBlock { Text = $"{value}%", Width = 44, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(text, Dock.Right);
        var name = new TextBlock { Text = label, Width = 140, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(name, Dock.Left);
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = value, TickFrequency = 10, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            var v = (int)Math.Round(e.NewValue);
            text.Text = $"{v}%";
            set(v);
            _host.Changed();
        };
        panel.Children.Add(text);
        panel.Children.Add(name);
        panel.Children.Add(slider);
        return panel;
    }

    private UIElement SecondsFader(string label, double value, Action<double> set)
    {
        var panel = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var text = new TextBlock { Text = $"{value:0.0} s", Width = 52, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(text, Dock.Right);
        var name = new TextBlock { Text = label, Width = 140, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(name, Dock.Left);
        var slider = new Slider { Minimum = 0.2, Maximum = 20, Value = value, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            var v = Math.Round(e.NewValue, 1);
            text.Text = $"{v:0.0} s";
            set(v);
            _host.Changed();
        };
        panel.Children.Add(text);
        panel.Children.Add(name);
        panel.Children.Add(slider);
        return panel;
    }

    // ---------- live updates ----------

    /// <summary>Keeps live readouts current, and the manual dial light box in step with the sim while the sim is in charge.</summary>
    private void Refresh()
    {
        var following = _followSim.IsChecked == true;
        _manualOn.IsEnabled = !following;
        _manualOn.IsChecked = following ? _host.Bridge()?.DialLightsSimAllows == true : _s.DialLightsManualOn;

        var raw = _host.PanelInput(SimBridge.HandleControl);
        _handleLive.Text = raw is { } r ? $"Handle reading now: {r}" : "Handle reading now: none yet (connect USB panels and move the handle)";

        var learned = _detents.Count(d => d.HasValue);
        _detentStatus.Text = learned == AppSettings.HandleDetentCount
            ? "All nine notches learned: the handle snaps to them."
            : $"{learned} of {AppSettings.HandleDetentCount} notches learned: the handle is still a straight line.";

        var lines = new List<string> { "COM ports now: " + (ConnectionManager.ListPorts() is { Count: > 0 } ports ? string.Join(", ", ports) : "none") };
        if (_host.Manager() is { } manager)
        {
            foreach (var m in manager.GetStatus())
                lines.Add($"{m.Module.ToWire(),-7} {(m.Online ? $"online on {m.Port} (firmware {m.Firmware})" : "offline")}");
        }
        else
        {
            lines.Add("Not connected, so no panel status yet.");
        }

        _panelStatus.Text = string.Join("\n", lines);
    }
}
