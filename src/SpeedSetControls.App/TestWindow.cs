using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpeedSetControls.Core.Connection;
using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.App;

/// <summary>
/// Bench test page: a slider for every lamp and gauge, and a live readout for every button, switch, selector and the
/// handle, grouped by panel. While it is open the sim does not drive the panels (the main window holds its outputs).
/// </summary>
public sealed class TestWindow : Window
{
    private readonly PanelCatalogue _catalogue;
    private readonly ConnectionManager _manager;
    private readonly Dictionary<string, Action<int>> _inputViews = new();
    private readonly Dictionary<string, Slider> _sliders = new();
    private readonly Dictionary<string, System.Windows.Controls.Primitives.ToggleButton> _lampBoxes = new();
    private readonly Dictionary<ModuleId, (System.Windows.Shapes.Ellipse Dot, TextBlock Text)> _health = new();
    private readonly System.Windows.Threading.DispatcherTimer _healthTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public TestWindow(PanelCatalogue catalogue, ConnectionManager manager, Action runSelfTest)
    {
        _catalogue = catalogue;
        _manager = manager;
        Title = "Speed Set Controls - Test page";
        Width = 1250;
        Height = 760;
        Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3));

        var root = new DockPanel { Margin = new Thickness(12) };

        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(bar, Dock.Top);
        bar.Children.Add(MakeButton("All lamps on", () => SetAll(ControlKind.Led, c => c.Max)));
        bar.Children.Add(MakeButton("All lamps off", () => SetAll(ControlKind.Led, c => c.Min)));
        bar.Children.Add(MakeButton("Gauges full", () => SetAll(ControlKind.Gauge, c => c.Max)));
        bar.Children.Add(MakeButton("Gauges zero", () => SetAll(ControlKind.Gauge, c => c.Min)));
        bar.Children.Add(MakeButton("Run self-test", runSelfTest));
        bar.Children.Add(new TextBlock
        {
            Text = "Move a slider to drive that lamp or gauge. Press and flip things on the desk and watch them respond below.",
            Margin = new Thickness(14, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.DimGray,
        });
        root.Children.Add(bar);

        var columns = new Grid();
        var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = columns };
        root.Children.Add(scroller);

        var column = 0;
        foreach (var module in Enum.GetValues<ModuleId>())
        {
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            panel.Children.Add(new TextBlock { Text = $"{module.ToWire()} panel", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });

            var dot = new System.Windows.Shapes.Ellipse { Width = 14, Height = 14, Fill = Brushes.Gray, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var healthText = new TextBlock { Text = "checking...", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var healthRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            healthRow.Children.Add(dot);
            healthRow.Children.Add(healthText);
            panel.Children.Add(healthRow);
            _health[module] = (dot, healthText);

            AddSection(panel, "Outputs", _catalogue.ForModule(module).Where(c => c.IsOutput));
            AddSection(panel, "Inputs", _catalogue.ForModule(module).Where(c => c.IsInput));

            Grid.SetColumn(panel, column++);
            columns.Children.Add(panel);
        }

        Content = root;
        _healthTimer.Tick += (_, _) => RefreshHealth();
        _healthTimer.Start();
        RefreshHealth();
        _manager.InputChanged += OnInput;
        Closed += (_, _) =>
        {
            _healthTimer.Stop();
            _manager.InputChanged -= OnInput;
            SetAll(ControlKind.Led, c => c.Min);
            SetAll(ControlKind.Gauge, c => c.Min);
        };
    }

    private static Button MakeButton(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    private void SetAll(ControlKind kind, Func<ControlDefinition, int> value)
    {
        foreach (var control in _catalogue.Controls.Where(c => c.Kind == kind))
        {
            var v = value(control);
            if (_sliders.TryGetValue(control.Name, out var slider))
                slider.Value = v; // its change handler sends it
            else
            {
                if (_lampBoxes.TryGetValue(control.Name, out var box))
                    box.IsChecked = v > control.Min;
                _manager.SetOutput(control.Name, v); // sent even when the box already shows it, so the lamp always follows
            }
        }
    }

    private void AddSection(StackPanel parent, string heading, IEnumerable<ControlDefinition> controls)
    {
        var list = controls.ToList();
        if (list.Count == 0)
            return;

        parent.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 4) });
        foreach (var control in list)
            parent.Children.Add(control.IsOutput ? OutputRow(control) : InputRow(control));
    }

    private UIElement OutputRow(ControlDefinition control)
    {
        var grid = Row(control);
        if (control.Kind == ControlKind.Led)
        {
            // Lamps are just on or off here; brightness comes from the sim and the settings.
            var box = new System.Windows.Controls.Primitives.ToggleButton
            {
                Content = "Off",
                Width = 70,
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
            };
            box.Checked += (_, _) => { box.Content = "On"; _manager.SetOutput(control.Name, control.Max); };
            box.Unchecked += (_, _) => { box.Content = "Off"; _manager.SetOutput(control.Name, control.Min); };
            _lampBoxes[control.Name] = box;
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            return grid;
        }

        var value = new TextBlock { Text = "0", Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            Minimum = control.Min,
            Maximum = control.Max,
            Value = control.Min,
            SmallChange = 1,
            LargeChange = (control.Max - control.Min) / 10.0,
            VerticalAlignment = VerticalAlignment.Center,
        };
        slider.ValueChanged += (_, e) =>
        {
            var v = (int)Math.Round(e.NewValue);
            value.Text = v.ToString();
            _manager.SetOutput(control.Name, v);
        };
        _sliders[control.Name] = slider;
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(value, 2);
        grid.Children.Add(slider);
        grid.Children.Add(value);
        return grid;
    }

    private UIElement InputRow(ControlDefinition control)
    {
        var grid = Row(control);
        var text = new TextBlock { Text = "-", Width = 90, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
        Grid.SetColumn(text, 2);

        FrameworkElement indicator;
        if (control.Kind == ControlKind.Analog)
        {
            var bar = new ProgressBar { Minimum = control.Min, Maximum = control.Max, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            _inputViews[control.Name] = v =>
            {
                bar.Value = v;
                text.Text = v.ToString();
            };
            indicator = bar;
        }
        else
        {
            var lamp = new System.Windows.Shapes.Ellipse { Width = 18, Height = 18, Fill = Brushes.LightGray, Stroke = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            _inputViews[control.Name] = v =>
            {
                lamp.Fill = v != 0 ? Brushes.LimeGreen : Brushes.LightGray;
                text.Text = control.Kind == ControlKind.Selector && control.Positions is { } p && v >= 0 && v < p.Count
                    ? $"{p[v]} ({v})"
                    : (control.Kind == ControlKind.Button ? (v != 0 ? "pressed" : "released") : (v != 0 ? "on" : "off"));
            };
            indicator = lamp;
        }

        Grid.SetColumn(indicator, 1);
        grid.Children.Add(indicator);
        grid.Children.Add(text);
        return grid;
    }

    private static Grid Row(ControlDefinition control)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = control.Label,
            ToolTip = control.Name,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return grid;
    }

    // Health of each module: is it online, on which port, which firmware. Offline means nothing below it will respond.
    private void RefreshHealth()
    {
        foreach (var status in _manager.GetStatus())
        {
            if (!_health.TryGetValue(status.Module, out var view))
                continue;

            view.Dot.Fill = status.Online ? Brushes.LimeGreen : Brushes.IndianRed;
            view.Text.Text = status.Online
                ? $"Online on {status.Port ?? "?"}, firmware {status.Firmware ?? "unknown"}"
                : "Offline: not found on any USB port (check the cable, power and that the right firmware is loaded)";
        }
    }

    private void OnInput(string control, int value)
    {
        if (_inputViews.TryGetValue(control, out var view))
            Dispatcher.BeginInvoke(() => view(value));
    }
}
