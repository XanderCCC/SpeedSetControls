using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SpeedSetControls.Core.Mapping;
using SpeedSetControls.Core.Settings;

namespace SpeedSetControls.App;

/// <summary>
/// The Settings window: connection behaviour, engineer tools, dial lights and lamp brightness. It edits the shared
/// <see cref="AppSettings"/> and calls <c>changed</c> after every edit so the main window can save and apply them.
/// Code only, like the test page.
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Func<SimBridge?> _bridge;
    private readonly Action _changed;
    private readonly CheckBox _followSim;
    private readonly CheckBox _manualOn;
    private readonly TextBlock _dialHint;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };

    public SettingsWindow(AppSettings settings, Func<SimBridge?> bridge, Action changed)
    {
        _settings = settings;
        _bridge = bridge;
        _changed = changed;

        Title = "Speed Set Controls - Settings";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 700;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Margin = new Thickness(18) };

        // General
        root.Children.Add(Heading("Connection"));
        root.Children.Add(Box("Connect automatically", _settings.AutoConnect,
            "Keeps trying in the background until the sim is up, and reconnects if the connection drops.",
            v => _settings.AutoConnect = v));
        root.Children.Add(Box("Panel self-test when USB panels connect", _settings.SelfTest,
            "Hold every lamp on for 2 seconds, blink them, then sweep every gauge slowly through its full range.",
            v => _settings.SelfTest = v));

        // Dial lights
        root.Children.Add(Heading("Dial lights (speedometer and brake gauge)"));
        _followSim = Box("Controlled by the sim", _settings.DialLightsFollowSim,
            "On: the sim decides when the dial lights are on (Classic: instrument lights on the touch screen; TSW: master key). Off: you decide with the box below.",
            v =>
            {
                // Handing control to the user: keep the lights exactly as the sim had them (the box shows that state).
                if (!v)
                    _settings.DialLightsManualOn = _manualOn.IsChecked == true;

                _settings.DialLightsFollowSim = v;
                Refresh();
            });
        root.Children.Add(_followSim);
        _manualOn = Box("Dial lights on", _settings.DialLightsManualOn,
            "Greyed out while the sim controls the lights; it then shows what the sim is doing.",
            v => _settings.DialLightsManualOn = v);
        _manualOn.Margin = new Thickness(24, 6, 0, 0);
        root.Children.Add(_manualOn);
        root.Children.Add(Fader("Dial light brightness", _settings.DialLightBrightness, v => _settings.DialLightBrightness = v));
        _dialHint = new TextBlock
        {
            Text = "The brake gauge light is a plain on/off bulb in the current firmware, so it does not dim.",
            Foreground = System.Windows.Media.Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };
        root.Children.Add(_dialHint);

        // Lamps
        root.Children.Add(Heading("Button and indicator lamps"));
        root.Children.Add(Fader("Lamp brightness", _settings.LampBrightness, v => _settings.LampBrightness = v));
        root.Children.Add(new TextBlock
        {
            Text = "Only lamps whose hardware can dim respond. On/off lamps stay on or off.",
            Foreground = System.Windows.Media.Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });

        // Engineer
        root.Children.Add(Heading("Engineer"));
        root.Children.Add(Box("Engineer tools", _settings.EngineerMode,
            "Live values, log, controller dump, change recording, test page and emulator plug simulation.",
            v => _settings.EngineerMode = v));

        var close = new Button { Content = "Close", Padding = new Thickness(18, 4, 18, 4), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), IsDefault = true };
        close.Click += (_, _) => Close();
        root.Children.Add(close);

        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        Refresh();
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 16, 0, 2)
    };

    private CheckBox Box(string text, bool value, string tip, Action<bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = value, ToolTip = tip, Margin = new Thickness(0, 6, 0, 0) };
        box.Click += (_, _) =>
        {
            set(box.IsChecked == true);
            _changed();
        };
        return box;
    }

    private UIElement Fader(string label, int value, Action<int> set)
    {
        var panel = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var text = new TextBlock { Text = $"{value}%", Width = 44, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(text, Dock.Right);
        var name = new TextBlock { Text = label, Width = 140, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(name, Dock.Left);
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = value, TickFrequency = 10, IsSnapToTickEnabled = false, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            var v = (int)Math.Round(e.NewValue);
            text.Text = $"{v}%";
            set(v);
            _changed();
        };
        panel.Children.Add(text);
        panel.Children.Add(name);
        panel.Children.Add(slider);
        return panel;
    }

    /// <summary>Keeps the manual box in step with the choice and, while the sim is in charge, with what the sim says.</summary>
    private void Refresh()
    {
        var following = _followSim.IsChecked == true;
        _manualOn.IsEnabled = !following;
        _manualOn.IsChecked = following ? _bridge()?.DialLightsSimAllows == true : _settings.DialLightsManualOn;
    }
}
