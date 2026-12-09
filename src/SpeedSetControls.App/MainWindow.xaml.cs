using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SpeedSetControls.Core.Connection;
using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Emulation;
using SpeedSetControls.Core.Logging;
using SpeedSetControls.Core.Mapping;
using SpeedSetControls.Core.Protocol;
using SpeedSetControls.Core.Settings;
using SpeedSetControls.Core.Sim;
using SpeedSetControls.Core.Sim.RailDriver;
using SpeedSetControls.Core.Sim.Tsw;

namespace SpeedSetControls.App;

/// <summary>
/// Main window. Simple view: one status card (connected or not, which panels are online) and a Connect button, with
/// automatic connecting and reconnecting. Developer mode (live values, log, dump, record) are one toggle away.
/// </summary>
public partial class MainWindow : Window
{
    // Train Simulator Classic (RailDriver) and the test sim share one mapping; TSW's HTTP API has its own, because
    // its controller names are API paths.
    // Which sim the choice means right now: the box, or (for Automatic) whatever was last found running.
    // 1 Classic, 2 Train Sim World, 3 test sim, 0 none found yet.
    private int _detectedSim;

    private int EffectiveSim => BackendBox.SelectedIndex == 0 ? _detectedSim : BackendBox.SelectedIndex;

    // The file chosen in Settings, or the standard one for the chosen simulator.
    private string MappingPath
    {
        get
        {
            var forced = Path.GetFileName(_settings.MappingFile ?? "");
            if (!string.IsNullOrEmpty(forced) && File.Exists(Path.Combine(AppContext.BaseDirectory, forced)))
                return Path.Combine(AppContext.BaseDirectory, forced);

            return Path.Combine(AppContext.BaseDirectory, EffectiveSim == 2 ? "sim-mapping-tsw.json" : "sim-mapping.json");
        }
    }

    private bool MappingForced =>
        !string.IsNullOrEmpty(Path.GetFileName(_settings.MappingFile ?? ""))
        && File.Exists(Path.Combine(AppContext.BaseDirectory, Path.GetFileName(_settings.MappingFile)!));

    private static readonly string SettingsPath = Path.Combine(AppContext.BaseDirectory, "settings.json");

    private readonly PanelCatalogue _catalogue = PanelCatalogue.LoadDefault();
    private readonly DispatcherTimer _uiTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private MappingConfig? _config;
    private ISimBackend? _sim;
    private SimBridge? _bridge;
    private CancellationTokenSource? _cts;
    private ConnectionManager? _manager;      // the desk: set while the desk is on, independent of the sim
    private readonly SwitchableOutput _deskOutput = new(); // sim bridge -> whichever desk is on right now
    private SimMapper? _mapper;
    private FileLogger? _fileLog;
    private DebugWindow? _debugWindow;
    private EmulatorWindow? _emuWindow;
    private readonly List<EmulatedModule> _emuModules = new();

    // Automatic connecting: keep trying until the sim is up, and reconnect if it drops. A manual Disconnect pauses
    // it until Connect is pressed again.
    private readonly DispatcherTimer _autoTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _trayTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private TrayStatus? _tray;
    private bool _connecting;
    private bool _autoPaused = true; // nothing connects until the user presses Connect
    private int _failedAttempts;
    private string _mappingName = "";
    private readonly AppSettings _settings;
    private bool _loading = true;

    // Panel self-test: runs once per module each time it comes online (USB panels), or on demand.
    private readonly HashSet<ModuleId> _tested = new();
    private bool _selfTesting;
    private CancellationTokenSource? _testCts;

    // "Record changes": log every change to a cab control, so operating the cab is all that is needed to see its values.
    private readonly DispatcherTimer _recordTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private Dictionary<string, double>? _recordLast;
    private string[] _recordNames = Array.Empty<string>();
    private string? _recordFile;
    private HashSet<string> _changeNames = new(StringComparer.Ordinal);
    private string[] _seriesNames = Array.Empty<string>();
    private string? _seriesFile;
    private DateTime _seriesNext;
    private static readonly System.Text.RegularExpressions.Regex SeriesPattern = new(
        "Pressure|Reservoir|Compress|Air|Brake|Speed|Throttle|Reverser|MasterKey|Aux|Pantograph|Shoe|Volt|Amp|Current|Line|Power|Regulator|Handle|Sand|Wheel|Slip|Emergency|Door|Interlock|AWS|TPWS|DRA|Hold|Light",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    public MainWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load(SettingsPath);
        try
        {
            var logFolder = string.IsNullOrWhiteSpace(_settings.LogFolder)
                ? Path.Combine(AppContext.BaseDirectory, "logs")
                : _settings.LogFolder;
            _fileLog = new FileLogger(logFolder);
            Log($"Logging to {_fileLog.FilePath}");
        }
        catch (Exception ex)
        {
            Log($"File logging is off: {ex.Message}");
        }

        RestoreWindowPlacement();
        BackendBox.SelectedIndex = _settings.Backend;
        PanelsBox.SelectedIndex = _settings.Panels;
        ApplyDeveloperMode();
        _loading = false;

        _uiTimer.Tick += (_, _) => RefreshLive();
        _recordTimer.Tick += (_, _) => RecordTick();
        _autoTimer.Tick += (_, _) => AutoTick();
        LoadMapping();

        BackendBox.SelectionChanged += (_, _) =>
        {
            SaveSettings();
            if (_sim is null)
                LoadMapping();
            ShowDisconnected();
        };
        PanelsBox.SelectionChanged += (_, _) => SaveSettings();
        StartupRegistration.Apply(_settings.StartWithWindows);

        ShowDisconnected();
        _autoTimer.Start();

        // Two status icons by the clock (desk and sim), with a right-click menu.
        _tray = new TrayStatus(
            ShowFromTray,
            () => OnPowerClick(this, new RoutedEventArgs()),
            () => OnConnectClick(this, new RoutedEventArgs()),
            () => Close(),
            () => _manager is not null,
            () => _sim is not null);
        _trayTimer.Tick += (_, _) => RefreshTray();
        _trayTimer.Start();
        RefreshTray();
        Closed += (_, _) =>
        {
            _trayTimer.Stop();
            _tray?.Dispose();
        };

        // Nothing to switch on: the desk turns on and the sim connects by itself (and reconnects if it drops or the train changes).
        // The power button and Connect sim are still there to turn either off again.
        Loaded += async (_, _) =>
        {
            StartDesk();
            _autoPaused = false;
            await AutoStepAsync(false);
        };
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private void RefreshTray()
    {
        if (_tray is null)
            return;

        var deskOn = _manager is not null;
        var simOn = _sim is not null;
        var panelsOnline = _manager?.GetStatus().Count(s => s.Online) ?? 0;
        var deskText = deskOn ? $"Desk: on, {panelsOnline} of 3 panels" : "Desk: off";
        var simText = simOn ? $"Sim: {SimName}" : _autoPaused ? "Sim: not connected" : "Sim: waiting for a sim";
        _tray.Update(deskOn, simOn, deskText, simText);
    }

    // Remember where the window was, and put it back, as long as that spot is still on a screen.
    private void RestoreWindowPlacement()
    {
        if (_settings.WindowWidth is { } w && _settings.WindowHeight is { } h && w >= MinWidth && h >= MinHeight)
        {
            Width = w;
            Height = h;
        }

        if (_settings.WindowLeft is { } left && _settings.WindowTop is { } top
            && left > SystemParameters.VirtualScreenLeft - 20 && top > SystemParameters.VirtualScreenTop - 20
            && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
            && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }

        if (_settings.StartMinimised)
            WindowState = WindowState.Minimized;
        else if (_settings.WindowMaximised)
            WindowState = WindowState.Maximized;
    }

    private void RememberWindowPlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.Width < 100 || bounds.Height < 100 || double.IsNaN(bounds.Left) || double.IsNaN(bounds.Top))
            return;

        _settings.WindowLeft = bounds.Left;
        _settings.WindowTop = bounds.Top;
        _settings.WindowWidth = bounds.Width;
        _settings.WindowHeight = bounds.Height;
        _settings.WindowMaximised = WindowState == WindowState.Maximized;
        _settings.Save(SettingsPath);
    }

    private void SaveSettings()
    {
        if (_loading)
            return;

        _settings.Backend = Math.Max(0, BackendBox.SelectedIndex);
        _settings.Panels = Math.Max(0, PanelsBox.SelectedIndex);
        _settings.Save(SettingsPath);
    }

    private void ApplyDeveloperMode()
    {
        var developer = _settings.DeveloperMode;
        EngineerBar.Visibility = developer ? Visibility.Visible : Visibility.Collapsed;
        Tabs.Visibility = developer ? Visibility.Visible : Visibility.Collapsed;
        OverviewCard.Visibility = developer ? Visibility.Collapsed : Visibility.Visible;

        // Engineer level (the code in Settings > General): the deepest tools, for the person who builds the desk.
        // Developer level (anyone): live values, log, test page, self-test, reload mapping.
        var engineer = _settings.Engineer;
        var engineerOnly = engineer ? Visibility.Visible : Visibility.Collapsed;
        DumpButton.Visibility = engineerOnly;
        FullDumpButton.Visibility = engineerOnly;
        RecordButton.Visibility = engineerOnly;
        RecordAllBox.Visibility = engineerOnly;
        PlugSimBox.Visibility = engineerOnly;
        DebugButton.Visibility = engineerOnly;
        if (!engineer)
            PlugPanel.Visibility = Visibility.Collapsed;
        TestSimItem.Visibility = engineerOnly;
        EmulatorItem.Visibility = engineerOnly;
        EmulatorButton.Visibility = engineerOnly;
        // Only engineers have a choice of panels (USB, emulator, none); everyone else just has the USB panels, so no box.
        PanelsLabel.Visibility = engineerOnly;
        PanelsBox.Visibility = engineerOnly;
        if (!engineer && PanelsBox.SelectedIndex != 2 && _manager is null)
            PanelsBox.SelectedIndex = 2;
        if (!engineer && BackendBox.SelectedIndex == 3)
            BackendBox.SelectedIndex = 0; // the test sim is for engineers only
    }

    private string _loadedMappingPath = "";

    private void LoadMapping()
    {
        try
        {
            _config = MappingConfig.Load(MappingPath);
            _loadedMappingPath = MappingPath;
            Log($"Loaded mapping: {MappingPath}");
            Log($"  {_config.Entries.Count} mappings, poll {_config.PollHz} Hz");
        }
        catch (Exception ex)
        {
            _config = null;
            Log($"Could not load mapping '{MappingPath}': {ex.Message}");
        }
    }

    // Each TSW train can expose different controls, so there is one sim-mapping-tsw*.json per train. Use the one whose
    // controllers best match what the connected train actually offers.
    private string _lastPickedMapping = "";

    private MappingConfig PickTswMapping(MappingConfig current, ISimBackend sim)
    {
        var present = sim.Controllers.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var best = current;
        var bestFile = Path.GetFileName(MappingPath);
        var bestScore = current.Entries.Count(e => present.Contains(e.Controller));

        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "sim-mapping-tsw*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var candidate = MappingConfig.Load(file);
                var score = candidate.Entries.Count(e => present.Contains(e.Controller));
                if (candidate.RequiresControllers.Count > 0)
                {
                    // A train-specific file (the 378, by its pantograph controls) only applies where its marker controllers exist, and then wins.
                    if (!candidate.RequiresControllers.All(present.Contains))
                        continue;
                    score += 1000;
                }

                Log($"  {Path.GetFileName(file)}: {score} of {candidate.Entries.Count} mapped controllers exist on this train");
                if (score > bestScore)
                {
                    best = candidate;
                    bestFile = Path.GetFileName(file);
                    bestScore = score;
                }
            }
            catch (Exception ex)
            {
                Log($"  {Path.GetFileName(file)}: skipped ({ex.Message})");
            }
        }

        Log($"Using mapping {bestFile} for this train.");
        _lastPickedMapping = bestFile;
        return best;
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        if (_sim is not null)
        {
            Log("Disconnect first, then reload the mapping.");
            return;
        }

        LoadMapping();
        ShowDisconnected();
    }

    private async void OnConnectClick(object sender, RoutedEventArgs e)
    {
        if (_sim is not null)
        {
            _autoPaused = true; // the user chose to disconnect: do not reconnect behind their back
            Disconnect();
            return;
        }

        _autoPaused = false;
        await AutoStepAsync(false);
    }

    private async void AutoTick()
    {
        if (_autoPaused || _sim is not null || _connecting)
            return;

        await AutoStepAsync(true);
    }

    private bool _detecting;

    /// <summary>One attempt to connect. With Automatic it first looks for a running sim; with a chosen sim it just connects.</summary>
    private async Task AutoStepAsync(bool automatic)
    {
        if (BackendBox.SelectedIndex != 0)
        {
            await ConnectAsync(automatic);
            return;
        }

        if (_detecting || _connecting || _sim is not null)
            return;

        _detecting = true;
        DetectedSim found;
        try
        {
            found = await SimDetector.DetectAsync(Override(_settings.TswBaseUrl, _config?.TswBaseUrl));
        }
        finally
        {
            _detecting = false;
        }

        var kind = (int)found;
        if (kind != _detectedSim)
        {
            _detectedSim = kind;
            if (kind != 0)
                Log($"Found {SimName} running.");
            LoadMapping();
            ShowDisconnected();
        }

        if (kind == 0)
        {
            if (!automatic)
                Log("No sim is running yet (Train Simulator Classic or Train Sim World). It will connect as soon as one starts.");
            return;
        }

        await ConnectAsync(automatic);
    }

    private async Task ConnectAsync(bool automatic)
    {
        if (_connecting || _sim is not null || EffectiveSim == 0)
            return; // nothing to connect to yet (Automatic has not found a sim)

        if (_config is null)
        {
            LoadMapping(); // maybe the file was fixed since
            if (_config is null)
            {
                _autoPaused = true; // retrying every few seconds cannot fix a bad file; Connect or Reload resumes
                Log($"No valid mapping loaded; fix {Path.GetFileName(MappingPath)} and press Connect.");
                SetStatus(Dot.Red, "Mapping file problem", $"Could not read {Path.GetFileName(MappingPath)}. Developer mode > Log has the details.");
                return;
            }
        }

        _connecting = true;
        var config = _config;
        ISimBackend sim = EffectiveSim switch
        {
            1 => new RailDriverBackend(Override(_settings.RailDriverDllPath, config.RailDriverDllPath)),
            2 => new TswBackend(Override(_settings.TswBaseUrl, config.TswBaseUrl), Override(_settings.TswKeyFile, config.TswKeyFile)),
            _ => new TestSimBackend(config.Entries.Select(m => m.Controller)
                .Concat(config.DialLights?.EnabledBy is { } dial ? new[] { dial } : Array.Empty<string>())),
        };

        ConnectButton.IsEnabled = false;
        SetStatus(Dot.Amber, $"Connecting to {sim.Name}...", "");

        try
        {
            await Task.Run(sim.Connect);
        }
        catch (Exception ex)
        {
            sim.Dispose();
            _failedAttempts++;

            // Automatic retries every few seconds would flood the log: say it on the first failure, then now and then.
            if (!automatic || _failedAttempts == 1 || _failedAttempts % 10 == 0)
            {
                var suffix = automatic ? $"\nStill trying every few seconds (attempt {_failedAttempts})." : "";
                Log($"{sim.Name}: could not connect.\n{ex.Message}{suffix}");
            }

            _connecting = false;
            ConnectButton.IsEnabled = true;
            ShowDisconnected();
            return;
        }

        if (sim is TswBackend)
        {
            if (MappingForced)
            {
                _lastPickedMapping = Path.GetFileName(MappingPath);
                Log($"Using mapping {_lastPickedMapping} (chosen in Settings).");
            }
            else
            {
                config = PickTswMapping(config, sim);
            }
        }

        _mappingName = sim is TswBackend ? _lastPickedMapping : "";

        SimMapper mapper;
        try
        {
            mapper = new SimMapper(_catalogue, config);
        }
        catch (Exception ex)
        {
            Log($"Mapping error: {ex.Message}");
            sim.Dispose();
            _connecting = false;
            ConnectButton.IsEnabled = true;
            _autoPaused = true; // retrying cannot fix a bad mapping file
            SetStatus(Dot.Red, "Mapping file problem", ex.Message);
            return;
        }

        _failedAttempts = 0;
        Log($"Connected to {sim.Name}: {sim.Controllers.Count} controllers.");
        if (sim is RailDriverBackend rd)
            Log($"  DLL: {rd.LoadedDllPath}");
        ReportIssues(config.Validate(_catalogue, sim.Controllers.Select(c => c.Name)));

        _mapper = mapper;

        _sim = sim;
        var simBridge = new SimBridge(sim, mapper, _deskOutput);
        ApplyLampSettings(simBridge);
        if (_selfTesting || _testWindow is not null)
            simBridge.OutputsHeld = true; // the desk is busy with its own test: the sim waits
        simBridge.Written += (controller, value, ok) =>
        {
            var text = $"WRITE {controller} = {value:0.####} ({(ok ? "sim accepted" : "sim REFUSED")})";
            _fileLog?.Write("SIM", text);
            Dispatcher.BeginInvoke(() =>
            {
                _debugWindow?.AddLine("SIM", text);
                if (_recordTimer.IsEnabled)
                    ShowOnScreen(text);
            });
        };
        _bridge = simBridge;
        _bridge.Faulted += ex => Dispatcher.InvokeAsync(() =>
        {
            Log($"Polling stopped: {ex.Message}");
            Disconnect(); // automatic mode reconnects on the next tick
        });

        _bridge.SimLost += () => Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(_bridge, simBridge))
                return;

            Log("The sim stopped answering (the train changed, or you left the cab). Disconnecting; "
                + "reconnecting as soon as a cab is available.");
            Disconnect();
        });

        _cts = new CancellationTokenSource();
        var bridge = _bridge;
        var token = _cts.Token;
        _ = Task.Run(() => bridge.RunAsync(config.PollHz, token));
        _uiTimer.Start();

        ConnectButton.Content = "Disconnect sim";
        ConnectButton.IsEnabled = true;
        DumpButton.IsEnabled = true;
        FullDumpButton.IsEnabled = sim is TswBackend;
        RecordButton.IsEnabled = true;
        BackendBox.IsEnabled = false;
        UpdateStatus();
        _connecting = false;
        UpdatePower();
    }

    /// <summary>A value set in Settings wins over the one in the mapping file.</summary>
    private static string? Override(string? fromSettings, string? fromMapping) =>
        string.IsNullOrWhiteSpace(fromSettings) ? fromMapping : fromSettings.Trim();

    /// <summary>Disconnects from the sim. The desk (panels) stays on, with lamps off and needles at zero.</summary>
    private void Disconnect()
    {
        StopRecording();
        RecordButton.IsEnabled = false;
        BackendBox.IsEnabled = true;
        _uiTimer.Stop();
        _cts?.Cancel();
        _cts = null;
        var lastSent = _bridge?.SentSnapshot();
        _bridge = null;

        _sim?.Dispose();
        _sim = null;

        FadeOutputsDown(lastSent);

        ConnectButton.Content = "Connect sim";
        ConnectButton.IsEnabled = true;
        DumpButton.IsEnabled = false;
        FullDumpButton.IsEnabled = false;
        Log("Disconnected from the sim.");
        ShowDisconnected();
    }

    private readonly DispatcherTimer _fadeTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private OutputFade? _fade;

    /// <summary>Needles ease back to zero and lamps fade out over about a second and a half.</summary>
    private void FadeOutputsDown(IReadOnlyDictionary<string, int>? lastSent)
    {
        CancelFade();
        if (_manager is null || lastSent is null)
        {
            ZeroOutputs();
            return;
        }

        var fade = new OutputFade(lastSent, TimeSpan.FromMilliseconds(1500));
        if (fade.IsEmpty)
        {
            ZeroOutputs();
            return;
        }

        _fade = fade;
        _fadeTimer.Tick -= OnFadeTick;
        _fadeTimer.Tick += OnFadeTick;
        _fadeTimer.Start();
    }

    private void OnFadeTick(object? sender, EventArgs e)
    {
        var manager = _manager;
        if (_fade is null || manager is null)
        {
            CancelFade();
            return;
        }

        if (_fade.Step((name, value) => manager.SetOutput(name, value)))
            CancelFade();
    }

    private void CancelFade()
    {
        _fadeTimer.Stop();
        _fade = null;
    }

    /// <summary>All lamps off and all needles to zero, straight away.</summary>
    private void ZeroOutputs()
    {
        var manager = _manager;
        if (manager is null)
            return;

        foreach (var control in _catalogue.Controls.Where(c => c.Kind is ControlKind.Led or ControlKind.Gauge))
            manager.SetOutput(control.Name, 0);
    }

    /// <summary>Starts the desk: opens the panels (emulator or USB) and runs the self-test. Nothing to do with the sim.</summary>
    private void StartDesk()
    {
        if (_manager is not null || _shuttingDown)
            return;

        if (_mapper is null && _config is not null)
        {
            try
            {
                _mapper = new SimMapper(_catalogue, _config); // lets the emulator show sim units before the sim is connected
            }
            catch (Exception ex)
            {
                Log($"Mapping error: {ex.Message}");
            }
        }

        var manager = new ConnectionManager(_catalogue);
        ApplyManagerSettings(manager);
        manager.Log += text => Dispatcher.InvokeAsync(() => Log(text));
        manager.StatusChanged += () => Dispatcher.InvokeAsync(() =>
        {
            UpdateStatus();
            CheckSelfTest();
        });
        manager.Traffic += (who, outgoing, line) =>
        {
            var category = outgoing ? "TX" : "RX";
            _fileLog?.Write(category, $"{who}: {line}");
            if (_debugWindow is not null)
                Dispatcher.InvokeAsync(() => _debugWindow?.AddLine(category, $"{who}: {line}"));
        };
        manager.InputChanged += (control, value) =>
        {
            lock (_lastInputs)
                _lastInputs[control] = value;
            _bridge?.HandlePanelInput(control, value); // no sim yet: the press is simply not sent anywhere
        };

        _manager = manager;
        _deskOutput.Target = manager;
        PanelsBox.IsEnabled = false;
        SelfTestButton.IsEnabled = true;
        TestPageButton.IsEnabled = true;
        _bridge?.ResendAll(); // a sim that is already connected fills the new panels in
        Log("Desk started.");
        StartPanels(manager);
        UpdateStatus();
        UpdatePower();
    }

    /// <summary>Stops the desk: closes the panels (they are told lamps off, needles to zero). The sim connection is untouched.</summary>
    private void StopDesk()
    {
        _testCts?.Cancel();
        _testWindow?.Close();
        _tested.Clear();
        lock (_lastInputs)
            _lastInputs.Clear();

        CancelFade();
        _deskOutput.Target = null;
        StopPanels();
        UpdateUnits();
        PanelsBox.IsEnabled = true;
        SelfTestButton.IsEnabled = false;
        TestPageButton.IsEnabled = false;
        Log("Desk stopped.");
        UpdatePower();
    }

    private bool _closingSafely;

    /// <summary>The X button: shut the desk down safely (lamps off, needles to zero) and disconnect the sim first, then close for real.</summary>
    private async Task CloseSafelyAsync()
    {
        _autoTimer.Stop();
        _autoPaused = true; // no reconnecting while we shut down

        try
        {
            if (_manager is not null)
                await SafeShutdownAsync(allowClose: false);

            if (_sim is not null)
                Disconnect();
        }
        catch (Exception ex)
        {
            Log($"Closing: {ex.Message}");
        }

        _closingSafely = true;
        Close();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_closingSafely)
        {
            e.Cancel = true; // not yet: the safe shutdown runs first and then closes the window again
            if (!_shuttingDown)
                _ = CloseSafelyAsync();
            return;
        }

        RememberWindowPlacement();
        _autoTimer.Stop();
        _autoPaused = true;
        StopPanels(waitForClose: true);
        _recordTimer.Stop();
        _uiTimer.Stop();
        _cts?.Cancel();
        _sim?.Dispose();
        _debugWindow?.Close();
        _fileLog?.Dispose();
    }

    // USB panels: when a module comes online (or comes back after a replug), run the self-test on it once.
    private void CheckSelfTest()
    {
        if (_manager is null || _selfTesting)
            return;

        var online = _manager.GetStatus().Where(x => x.Online).Select(x => x.Module).ToHashSet();
        _tested.RemoveWhere(m => !online.Contains(m));

        if (!_settings.SelfTest || PanelsBox.SelectedIndex == 0)
            return;

        var fresh = online.Where(m => !_tested.Contains(m)).ToList();
        if (fresh.Count == 0)
            return;

        foreach (var module in fresh)
            _tested.Add(module);
        _ = RunSelfTestAsync(fresh.Cast<ModuleId?>().ToList());
    }

    private TestWindow? _testWindow;

    private void OnTestPageClick(object sender, RoutedEventArgs e)
    {
        if (_testWindow is not null)
        {
            _testWindow.Activate();
            return;
        }

        var manager = _manager;
        if (manager is null)
            return;

        // The sim must not fight the sliders while the page is open.
        if (_bridge is not null)
            _bridge.OutputsHeld = true;
        var window = new TestWindow(_catalogue, manager, () => OnSelfTestClick(this, new RoutedEventArgs()));
        window.Closed += (_, _) =>
        {
            _testWindow = null;
            Log("Test page closed.");
            if (!_selfTesting && _bridge is not null)
                _bridge.OutputsHeld = false;
        };
        _testWindow = window;
        window.Show();
        Log("Test page open: the sim is not driving the panels until it is closed.");
    }

    private void OnSelfTestClick(object sender, RoutedEventArgs e)
    {
        if (_manager is null || _selfTesting)
            return;

        _ = RunSelfTestAsync(new List<ModuleId?> { null });
    }

    private async Task RunSelfTestAsync(List<ModuleId?> modules)
    {
        var manager = _manager;
        if (manager is null || _selfTesting)
            return;

        _selfTesting = true;
        SelfTestButton.IsEnabled = false;
        _testCts = new CancellationTokenSource();
        var token = _testCts.Token;
        Log("Panel self-test: lamps held on, blink, slow gauge sweeps...");
        if (_bridge is not null)
            _bridge.OutputsHeld = true;
        try
        {
            foreach (var module in modules)
                await PanelSelfTest.RunAsync(_catalogue, manager, module, token);
            Log("Panel self-test finished.");
        }
        catch (OperationCanceledException)
        {
            Log("Panel self-test cancelled.");
        }
        finally
        {
            if (_bridge is not null)
                _bridge.OutputsHeld = _testWindow is not null; // else the sim's values go back to the panels on the next poll
            _selfTesting = false;
            SelfTestButton.IsEnabled = _manager is not null;
        }

        CheckSelfTest(); // a panel may have come online while this ran
    }

    private CheckBox PlugBox(ModuleId id) => id switch
    {
        ModuleId.Left => PlugLeft,
        ModuleId.Centre => PlugCentre,
        ModuleId.Pbc => PlugPbc,
        _ => PlugRight,
    };

    private bool IsPlugged(ModuleId id) => PlugBox(id).IsChecked == true;

    private void OnPlugSimClick(object sender, RoutedEventArgs e) =>
        PlugPanel.Visibility = PlugSimBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    // Builds an emulated panel and returns the host end of its (in-memory) USB cable.
    private InMemoryTransport CreateEmulatedModule(ModuleId id)
    {
        var (host, device) = InMemoryTransport.CreatePair($"{id.ToWire()} emulator");
        var emulated = new EmulatedModule(id, _catalogue, device);
        emulated.Start();
        _emuModules.Add(emulated);
        return host;
    }

    // Plug or unplug an emulated panel while connected, like pulling its USB cable.
    private void OnPlugClick(object sender, RoutedEventArgs e)
    {
        // Before connecting this just chooses which panels start plugged in.
        if (_manager is null || sender is not CheckBox { Tag: string tag } box || !Enum.TryParse<ModuleId>(tag, out var id))
            return;

        if (box.IsChecked == true)
        {
            if (_emuModules.Any(m => m.Id == id))
                return;
            Log($"{id.ToWire()} emulated panel plugged in.");
            _manager.AddTransport(CreateEmulatedModule(id));
        }
        else
        {
            var module = _emuModules.FirstOrDefault(m => m.Id == id);
            if (module is null)
                return;
            Log($"{id.ToWire()} emulated panel unplugged.");
            _emuModules.Remove(module);
            module.Dispose(); // closes the cable: the link ends and the panel shows offline
        }

        RebuildEmulatorWindow();
    }

    // The emulator window shows the panels that are plugged in; rebuild it in the same place when that changes.
    private void RebuildEmulatorWindow()
    {
        var old = _emuWindow;
        Rect? bounds = old is null ? null : new Rect(old.Left, old.Top, old.Width, old.Height);
        old?.Close();
        _emuWindow = null;

        if (_emuModules.Count == 0)
        {
            EmulatorButton.IsEnabled = false;
            return;
        }

        ShowEmulator();
        EmulatorButton.IsEnabled = true;
        if (bounds is { } r && _emuWindow is not null)
        {
            _emuWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            _emuWindow.Left = r.Left;
            _emuWindow.Top = r.Top;
            _emuWindow.Width = r.Width;
            _emuWindow.Height = r.Height;
        }
    }

    private void OnEmulatorClick(object sender, RoutedEventArgs e) => ShowEmulator();

    // Latest raw value of every panel input, for calibration ("Learn" reads the handle from here).
    private readonly Dictionary<string, int> _lastInputs = new(StringComparer.Ordinal);

    private int? LastInput(string control)
    {
        lock (_lastInputs)
            return _lastInputs.TryGetValue(control, out var v) ? v : null;
    }

    private SettingsWindow? _settingsWindow;

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        var host = new SettingsHost
        {
            Catalogue = _catalogue,
            Bridge = () => _bridge,
            Manager = () => _manager,
            PanelInput = LastInput,
            Changed = OnSettingsChanged,
            Reset = OnSettingsReset,
            OpenLogs = OpenLogsFolder,
        };
        _settingsWindow = new SettingsWindow(_settings, host) { Owner = this };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void OnSettingsChanged()
    {
        SaveSettings();
        ApplyDeveloperMode();
        ApplyLampSettings(_bridge);
        ApplyManagerSettings(_manager);
        StartupRegistration.Apply(_settings.StartWithWindows);
        if (_sim is null && !string.Equals(_loadedMappingPath, MappingPath, StringComparison.OrdinalIgnoreCase))
            LoadMapping(); // the mapping choice changed
        ShowDisconnected();
    }

    private void OnSettingsReset()
    {
        _loading = true;
        _settings.CopyFrom(new AppSettings());
        BackendBox.SelectedIndex = _settings.Backend;
        PanelsBox.SelectedIndex = _settings.Panels;
        _loading = false;

        OnSettingsChanged();

        // Reopen the window so every box shows the defaults.
        _settingsWindow?.Close();
        Dispatcher.BeginInvoke(() => OnSettingsClick(this, new RoutedEventArgs()));
    }

    private void OpenLogsFolder()
    {
        var folder = _fileLog?.Folder
            ?? (string.IsNullOrWhiteSpace(_settings.LogFolder) ? Path.Combine(AppContext.BaseDirectory, "logs") : _settings.LogFolder);
        try
        {
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log($"Could not open {folder}: {ex.Message}");
        }
    }

    /// <summary>Pushes every setting that the running bridge uses: dial lights, lamp brightness, calibration, door hold.</summary>
    private void ApplyLampSettings(SimBridge? bridge)
    {
        if (bridge is null)
            return;

        bridge.DialLightsFollowSim = _settings.DialLightsFollowSim;
        bridge.DialLightsManualOn = _settings.DialLightsManualOn;
        bridge.LampBrightness = _settings.LampBrightness;
        bridge.ChordHoldMs = _settings.DoorHoldMs;
        bridge.SetHandleCalibration(_settings.HandleInvert, _settings.HandleDeadband, _settings.HandleDetents);

        bridge.SetNeedleWeight(
            _settings.RealismBrakeGauges ? SimBridge.BrakeGauges : Array.Empty<string>(),
            _settings.BrakeGaugeApplySeconds,
            _settings.BrakeGaugeReleaseSeconds);

        bridge.SetBrakeHoldLimit(_settings.RealismBrakeHoldLimit ? _settings.BrakeHoldLimitMph : null);
        bridge.SetSimulatedReservoir(_settings.RealismSimulatedReservoir);
        bridge.SetSpeedoWaver(_settings.RealismSpeedoWaver);

        bridge.ClearGaugeTrims();
        foreach (var (control, trim) in _settings.GaugeTrims)
            bridge.SetGaugeTrim(control, trim.Zero, trim.Full);
    }

    /// <summary>The allowed COM ports.</summary>
    private void ApplyManagerSettings(ConnectionManager? manager)
    {
        if (manager is null)
            return;

        var allowed = _settings.AllowedPorts;
        var ignored = _settings.IgnoredPorts;
        manager.PortAllowed = port => PortFilter.Allows(port, allowed, ignored);
    }

    private void ShowEmulator()
    {
        if (_emuWindow is not null)
        {
            _emuWindow.Activate();
            return;
        }

        if (_emuModules.Count == 0)
            return;

        var window = new EmulatorWindow(_emuModules, _mapper);
        window.Closed += (_, _) =>
        {
            _emuWindow = null;
            EmulatorButton.IsEnabled = _emuModules.Count > 0;
        };
        _emuWindow = window;
        window.Show();
    }

    private enum Dot { Grey, Amber, Green, Red }

    private void SetStatus(Dot dot, string text, string detail)
    {
        UpdatePower();
        StatusText.Text = text;
        StatusText.FontWeight = _shuttingDown ? FontWeights.Bold : FontWeights.SemiBold; // bold while the desk shuts down
        DetailText.Text = detail;
    }

    private bool _shuttingDown;

    // The power button is the desk (the panels), not the sim: red = desk off (press to start it), green = desk on
    // (press to shut it down safely), amber = shutting down. The Connect button is the sim.
    private void UpdatePower()
    {
        var colour = _shuttingDown
            ? Color.FromRgb(0xE0, 0xA0, 0x10)
            : _manager is not null
                ? Color.FromRgb(0x2E, 0xA0, 0x43)
                : Color.FromRgb(0xCC, 0x3B, 0x3B);
        PowerButton.Background = new SolidColorBrush(colour);
        PowerButton.IsEnabled = !_shuttingDown;
        PowerButton.ToolTip = _manager is not null
            ? "Desk is on. Press to shut it down safely: lamps off, needles to zero, then the panels close."
            : "Desk is off. Press to start it: opens the panels. Connecting to the sim is separate.";
    }

    private async void OnPowerClick(object sender, RoutedEventArgs e)
    {
        if (_shuttingDown)
            return;

        if (_manager is null)
        {
            StartDesk();
            return;
        }

        await SafeShutdownAsync();
    }

    /// <summary>Lamps off, needles eased down to zero, then the desk stops. The sim connection is left alone. Closes the app afterwards if Settings says so.</summary>
    private async Task SafeShutdownAsync(bool allowClose = true)
    {
        _shuttingDown = true;
        SetStatus(Dot.Amber, "Safely shutting down Desk", "");
        Log("Safe shutdown: lamps off, needles to zero, then the desk stops.");

        try
        {
            _testCts?.Cancel();
            _testWindow?.Close();

            var bridge = _bridge;
            var manager = _manager;
            if (manager is not null)
            {
                if (bridge is not null)
                    bridge.OutputsHeld = true; // the sim must not move anything while this runs

                // What was last sent, which also holds needles the app drives itself (the simulated main reservoir), unlike the sim rows.
                var start = bridge is null
                    ? new Dictionary<string, int>(StringComparer.Ordinal)
                    : new Dictionary<string, int>(bridge.SentSnapshot(), StringComparer.Ordinal);
                var gauges = _catalogue.Controls.Where(c => c.Kind == ControlKind.Gauge).ToList();

                foreach (var lamp in _catalogue.Controls.Where(c => c.Kind == ControlKind.Led))
                    manager.SetOutput(lamp.Name, 0);

                const int steps = 20;
                for (var i = 1; i <= steps; i++)
                {
                    foreach (var gauge in gauges)
                    {
                        if (start.TryGetValue(gauge.Name, out var from))
                            manager.SetOutput(gauge.Name, (int)Math.Round(from * (1.0 - i / (double)steps)));
                    }

                    await Task.Delay(75);
                }

                foreach (var gauge in gauges)
                    manager.SetOutput(gauge.Name, 0);

                await Task.Delay(500); // let the panels act on the last commands before the link closes
            }
        }
        catch (Exception ex)
        {
            Log($"Safe shutdown: {ex.Message}");
        }

        StopDesk();
        if (_bridge is not null)
            _bridge.OutputsHeld = false; // the target is gone, so this just discards; a desk started later gets everything again
        _shuttingDown = false;
        UpdatePower();
        SetStatus(Dot.Grey, "Desk shut down safely", "Lamps are off and needles are at zero. Safe to switch the desk off.");
        Log("Safe shutdown finished.");

        if (allowClose && _settings.CloseAfterShutdown)
            Close();
    }

    private string SimName => EffectiveSim switch
    {
        1 => "Train Simulator Classic",
        2 => "Train Sim World",
        3 => "the test sim",
        _ => "a sim",
    };

    // The desk half of the status line.
    private string DeskText()
    {
        if (_manager is null)
            return "Desk is off: press the power button to start it.";

        if (PanelsBox.SelectedIndex == 0)
            return "Desk is on. No panels selected.";

        var online = _manager.GetStatus().Where(x => x.Online).Select(x => x.Module.ToWire()).ToList();
        return online.Count == 0
            ? "Desk is on. Panels: none online yet."
            : $"Desk is on. Panels online: {string.Join(", ", online)}";
    }

    // Not connected to the sim: say what is going on and what the user can do.
    private void ShowDisconnected()
    {
        if (_sim is not null || _connecting || _shuttingDown)
            return;

        var waiting = !_autoPaused;
        if (waiting)
        {
            var auto = BackendBox.SelectedIndex == 0 && _detectedSim == 0;
            SetStatus(Dot.Amber, auto ? "Waiting for a sim" : $"Waiting for {SimName}",
                auto
                    ? $"Start Train Simulator Classic or Train Sim World. It finds it and connects by itself.  {DeskText()}"
                    : EffectiveSim == 2
                        ? $"Start Train Sim World and load a train. It connects by itself as soon as the game is ready.  {DeskText()}"
                        : $"Start {SimName}. It connects by itself as soon as it is ready.  {DeskText()}");
            HintText.Text = auto
                ? "Power button = the desk (panels). The sim is found automatically: start it and drive."
                : $"Power button = the desk (panels). Connecting to {SimName} is automatic: start it and drive.";
        }
        else
        {
            SetStatus(Dot.Grey, "Sim not connected", $"Press Connect sim to link it again.  {DeskText()}");
            HintText.Text = "You disconnected the sim. Press Connect sim to link it again. The power button turns the desk (panels) on and off.";
        }
    }

    private void OnDebugClick(object sender, RoutedEventArgs e)
    {
        if (_debugWindow is not null)
        {
            _debugWindow.Activate();
            return;
        }

        var window = new DebugWindow(_fileLog?.FilePath, _fileLog?.Folder);
        window.Closed += (_, _) => _debugWindow = null;
        _debugWindow = window;
        window.Show();
    }

    private void StartPanels(ConnectionManager manager)
    {
        switch (PanelsBox.SelectedIndex)
        {
            case 1:
            {
                foreach (var id in Enum.GetValues<ModuleId>().Where(IsPlugged))
                {
                    manager.AddTransport(CreateEmulatedModule(id));
                    _tested.Add(id); // present from the start: no self-test, only panels plugged in later get one
                }

                ShowEmulator();
                EmulatorButton.IsEnabled = _emuModules.Count > 0;
                break;
            }

            case 2:
                manager.EnableSerialScan(true);
                Log("Looking for panels on the USB serial ports...");
                break;
        }

        manager.Start();
    }

    private void StopPanels(bool waitForClose = false)
    {
        // Shut the panels down on another thread: with the desk unplugged, writes and port closes can be slow, and the
        // window must never freeze waiting for them. At exit we wait a few seconds so lamps and needles still get zeroed.
        var manager = _manager;
        _manager = null;
        if (manager is not null)
        {
            var closing = Task.Run(() =>
            {
                try { manager.Shutdown(); } catch { /* nothing more to do */ }
            });
            if (waitForClose)
                closing.Wait(TimeSpan.FromSeconds(3));
        }

        foreach (var module in _emuModules)
            module.Dispose();
        _emuModules.Clear();

        _emuWindow?.Close();
        _emuWindow = null;
        EmulatorButton.IsEnabled = false;
    }

    private static readonly System.Windows.Media.Brush UnitOnBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2E, 0x9E, 0x5B));
    private static readonly System.Windows.Media.Brush UnitOffBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE4, 0xE4, 0xE4));
    private static readonly System.Windows.Media.Brush UnitBenchBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD9, 0x8E, 0x1F));
    private static readonly System.Windows.Media.Brush UnitOnText = System.Windows.Media.Brushes.White;
    private static readonly System.Windows.Media.Brush UnitOffText = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x99, 0x99, 0x99));

    // The three panel boxes under the status text: green when that panel is online, grey when not (or the desk is off).
    private void UpdateUnits()
    {
        var status = _manager?.GetStatus() ?? new List<ModuleStatus>();
        void Set(ModuleId id, Border box, TextBlock text)
        {
            var found = status.FirstOrDefault(x => x.Module == id);
            var online = found is { Online: true };
            var bench = online && found!.Firmware is { } fw && Core.Flashing.FlashChecks.IsBenchName(fw);
            box.Background = bench ? UnitBenchBrush : online ? UnitOnBrush : UnitOffBrush;
            text.Foreground = online ? UnitOnText : UnitOffText;
            text.Text = bench ? "DEV" : id.ToWire(); // a test-bench build just says DEV
            box.ToolTip = online
                ? $"{id.ToWire()} is connected" + (bench ? " (test-bench build)" : "") + (found!.Port is null ? "" : $" on {found.Port}") + (found.Firmware is null ? "" : $", firmware {found.Firmware}")
                : _manager is null ? $"{id.ToWire()}: the desk is off" : $"{id.ToWire()} is not connected";
        }

        Set(ModuleId.Left, UnitLeft, UnitLeftText);
        Set(ModuleId.Centre, UnitCentre, UnitCentreText);
        Set(ModuleId.Right, UnitRight, UnitRightText);
        Set(ModuleId.Pbc, UnitPbc, UnitPbcText);
    }

    private void UpdateStatus()
    {
        UpdateUnits();
        if (_sim is null)
        {
            ShowDisconnected();
            return;
        }

        var allPanels = _manager is not null;
        if (_manager is not null && PanelsBox.SelectedIndex != 0)
        {
            var status = _manager.GetStatus();
            allPanels = status.Count > 0 && status.All(x => x.Online);
        }

        var detail = DeskText();
        if (_mappingName.Length > 0)
            detail += $"  Mapping: {_mappingName}";

        SetStatus(allPanels ? Dot.Green : Dot.Amber, $"Connected to {_sim.Name}", detail);
        HintText.Text = _manager is null
            ? $"You are connected to {_sim.Name}. Press the power button to start the desk."
            : $"You are connected to {_sim.Name}. Drive from the desk; the lamps and gauges follow the sim.";
    }

    private void RefreshLive()
    {
        if (_bridge is null)
            return;

        var sb = new StringBuilder();
        sb.AppendLine($"{"Panel control",-18}{"Sim controller",-28}{"Sim value",14}  {"-> panel",8}");
        sb.AppendLine(new string('-', 70));
        foreach (var row in _bridge.Snapshot())
        {
            var sim = row.SimValue is { } v ? v.ToString("0.####") : "-";
            var panel = row.PanelValue is { } p ? p.ToString() : "-";
            sb.AppendLine($"{row.Control,-18}{row.Controller,-28}{sim,14}  {panel,8}");
        }

        LiveBox.Text = sb.ToString();
    }

    private async void OnFullDumpClick(object sender, RoutedEventArgs e)
    {
        if (_sim is not TswBackend tsw)
            return;

        FullDumpButton.IsEnabled = false;
        var path = Path.Combine(AppContext.BaseDirectory, "tsw-full-dump.txt");
        Log("Full TSW dump started. This reads every endpoint and can take a minute or more; leave the game alone until it finishes.");

        try
        {
            var lines = await Task.Run(() => tsw.DumpEverything(text => Dispatcher.Invoke(() => Log(text))));
            var header = $"# TSW full dump, {lines.Count} endpoints (path.Endpoint = value), no filtering";
            await File.WriteAllTextAsync(path, header + Environment.NewLine + string.Join(Environment.NewLine, lines) + Environment.NewLine);
            Log($"Full TSW dump written: {path} ({lines.Count} endpoints).");
        }
        catch (Exception ex)
        {
            Log($"Full TSW dump failed: {ex.Message}");
        }
        finally
        {
            FullDumpButton.IsEnabled = _sim is TswBackend;
        }
    }

    private async void OnDumpClick(object sender, RoutedEventArgs e)
    {
        var sim = _sim;
        if (sim is null)
            return;

        DumpButton.IsEnabled = false;
        var isTsw = sim is TswBackend;
        var path = Path.Combine(AppContext.BaseDirectory, isTsw ? "tsw-controllers-dump.txt" : "controllers-dump.txt");
        var controllers = sim.Controllers.ToList();
        Log($"Dumping {controllers.Count} controllers to {path} ...");

        try
        {
            // Off the UI thread: each TSW read is an HTTP call, and there can be hundreds.
            var (text, failed) = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                sb.AppendLine($"# {sim.Name}: {controllers.Count} controllers (name, min, max, current)");
                var misses = 0;
                var consecutive = 0;
                foreach (var c in controllers)
                {
                    if (RecordingNoise.IsAction(c.Name))
                    {
                        sb.AppendLine($"{c.Name,-32}{c.Min,12:0.####}{c.Max,12:0.####}{"(not read)",14}"); // calling it could change the train
                    }
                    else if (sim.TryRead(c.Name, out var current))
                    {
                        consecutive = 0;
                        sb.AppendLine($"{c.Name,-32}{c.Min,12:0.####}{c.Max,12:0.####}{current,14:0.####}");
                    }
                    else
                    {
                        misses++;
                        sb.AppendLine($"{c.Name,-32}{c.Min,12:0.####}{c.Max,12:0.####}{"(no value)",14}");
                        if (++consecutive >= 15)
                        {
                            sb.AppendLine("# stopped: 15 reads in a row failed");
                            break;
                        }
                    }
                }

                return (sb.ToString(), misses);
            });

            File.WriteAllText(path, text);
            Log($"Dumped {controllers.Count} controllers to {path} ({failed} without a value)");
            if (!isTsw)
                Log(text.TrimEnd());
        }
        catch (Exception ex)
        {
            Log($"Could not dump: {ex.Message}");
        }
        finally
        {
            DumpButton.IsEnabled = _sim is not null;
        }
    }

    private void OnRecordClick(object sender, RoutedEventArgs e)
    {
        if (RecordButton.IsChecked == true)
            StartRecording();
        else
            StopRecording();
    }

    private void StartRecording()
    {
        if (_bridge is null || _sim is null)
        {
            RecordButton.IsChecked = false;
            return;
        }

        var noFilter = RecordAllBox.IsChecked == true;
        var change = _sim.Controllers.Select(c => c.Name).Where(n => !RecordingNoise.IsNoise(n, noFilter)).ToArray();

        // Alongside the change log, every pressure, speed, brake, power and compressor-looking controller is sampled twice a
        // second into a CSV, whatever the filter says, so a long run (a cold start, compressor cycles, brake applications)
        // can be plotted and fitted afterwards. Only the clock and timers are left out.
        _seriesNames = _sim.Controllers.Select(c => c.Name)
            .Where(n => !RecordingNoise.IsNoise(n, true) && SeriesPattern.IsMatch(n))
            .ToArray();
        _changeNames = new HashSet<string>(change, StringComparer.Ordinal);
        _recordNames = change.Union(_seriesNames, StringComparer.Ordinal).ToArray();
        _recordLast = _bridge.ReadValues(_recordNames);

        var stampName = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        _recordFile = Path.Combine(AppContext.BaseDirectory, $"changes-{stampName}.txt");
        _seriesFile = Path.Combine(AppContext.BaseDirectory, $"series-{stampName}.csv");
        _seriesNext = DateTime.MinValue;
        try
        {
            // Starting values of everything watched, so the first change has something to compare with.
            var start = DateTime.Now.ToString("HH:mm:ss.fff");
            File.AppendAllLines(_recordFile, _recordLast.Where(kv => _changeNames.Contains(kv.Key))
                .Select(kv => $"[{start}] START {kv.Key,-28}{kv.Value:0.####}"));
            File.WriteAllText(_seriesFile, "time," + string.Join(",", _seriesNames.Select(n => n.Replace(',', ';'))) + Environment.NewLine);
        }
        catch (Exception ex)
        {
            Log($"Could not start the recording files: {ex.Message}");
        }

        Log($"Recording changes to {_recordFile}" + (noFilter ? " (no filter: audio and meters included, clock and timers still left out)" : ""));
        Log($"  Also sampling {_seriesNames.Length} pressure, speed, brake and power controllers twice a second into {_seriesFile}.");
        Log("  Operate the cab controls one at a time and pause a second between them. Press Record changes again to stop.");
        _recordTimer.Start();
    }

    private void StopRecording()
    {
        if (!_recordTimer.IsEnabled)
            return;

        _recordTimer.Stop();
        _recordLast = null;
        RecordButton.IsChecked = false;
        Log($"Stopped recording. Changes saved in {_recordFile}, samples in {_seriesFile}");
    }

    private bool _recordBusy;

    private async void RecordTick()
    {
        var bridge = _bridge;
        if (bridge is null || _recordLast is null || _recordBusy)
            return;

        // A full pass over a TSW cab takes seconds: read off the UI thread and skip ticks while one is running.
        _recordBusy = true;
        Dictionary<string, double> now;
        try
        {
            var names = _recordNames;
            now = await Task.Run(() => bridge.ReadValues(names));
        }
        finally
        {
            _recordBusy = false;
        }

        if (_recordLast is null)
            return; // stopped while reading

        var lines = new List<string>();
        foreach (var (name, value) in now)
        {
            if (!_changeNames.Contains(name))
            {
                _recordLast[name] = value; // sampled for the CSV only
                continue;
            }

            if (!_recordLast.TryGetValue(name, out var before))
            {
                _recordLast[name] = value;
                continue;
            }

            // Fractional controls (handle, regulator-style) creep; ignore sub-1% wobble.
            if (Math.Abs(value - before) < 0.01)
                continue;

            _recordLast[name] = value;
            lines.Add($"{name,-28}{before,10:0.####} -> {value:0.####}");
        }

        if (_seriesFile is not null && DateTime.Now >= _seriesNext && _seriesNames.Length > 0)
        {
            _seriesNext = DateTime.Now.AddMilliseconds(500);
            try
            {
                var row = DateTime.Now.ToString("HH:mm:ss.fff") + "," + string.Join(",",
                    _seriesNames.Select(n => now.TryGetValue(n, out var v)
                        ? v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)
                        : ""));
                File.AppendAllText(_seriesFile, row + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Log($"Could not write {_seriesFile}: {ex.Message}");
            }
        }

        if (lines.Count == 0)
            return;

        var stamp = DateTime.Now.ToString("HH:mm:ss.fff");
        foreach (var line in lines)
            Log(line);

        try
        {
            File.AppendAllLines(_recordFile!, lines.Select(l => $"[{stamp}] {l}"));
        }
        catch (Exception ex)
        {
            Log($"Could not write {_recordFile}: {ex.Message}");
            StopRecording();
        }
    }

    private void ReportIssues(IReadOnlyList<MappingIssue> issues)
    {
        foreach (var issue in issues.Where(i => i.Severity != IssueSeverity.Info))
            Log($"  {issue.Severity.ToString().ToUpperInvariant()}: {issue.Message}");

        var check = issues.Count(i => i.Severity == IssueSeverity.Info && i.Message.Contains("check in game"));
        var unmapped = issues.Count(i => i.Severity == IssueSeverity.Info && i.Message.Contains("no sim controller mapped"));
        Log($"  {check} mappings to check in game, {unmapped} panel controls without a sim controller (see docs/MAPPING.md).");
    }

    private void Log(string message)
    {
        _fileLog?.Write("APP", message);
        LastMessage.Text = message;
        _debugWindow?.AddLine("APP", message);
        ShowOnScreen(message);
    }

    private void ShowOnScreen(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }
}
