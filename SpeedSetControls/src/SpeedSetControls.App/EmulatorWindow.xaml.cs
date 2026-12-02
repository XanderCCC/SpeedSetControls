using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Emulation;
using SpeedSetControls.Core.Mapping;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.App;

/// <summary>
/// Clickable stand-in for the three panels. Hold a button with the mouse, flip switches, pick selector positions,
/// drag the handle; lamps light up and gauge bars move as the sim drives them. Built from panels.json, so it always
/// matches the catalogue.
/// </summary>
public partial class EmulatorWindow : Window
{
    private static readonly Brush LampOff = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44));
    private static readonly Brush LampOn = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x20));

    private readonly Dictionary<string, Action<int>> _outputViews = new(StringComparer.Ordinal);
    private readonly SimMapper? _mapper;

    /// <param name="mapper">Optional. With it, gauges also show sim units (mph, bar) and the handle gets a notch picker.</param>
    public EmulatorWindow(IEnumerable<EmulatedModule> modules, SimMapper? mapper = null)
    {
        _mapper = mapper;
        InitializeComponent();

        foreach (var module in modules.OrderBy(m => m.Id))
        {
            RootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var box = BuildModule(module);
            Grid.SetColumn(box, RootGrid.ColumnDefinitions.Count - 1);
            RootGrid.Children.Add(box);

            module.OutputChanged += (control, value) => Dispatcher.InvokeAsync(() =>
            {
                if (_outputViews.TryGetValue(control, out var update))
                    update(value);
            });

            foreach (var (control, value) in module.GetOutputs())
            {
                if (_outputViews.TryGetValue(control, out var update))
                    update(value);
            }
        }
    }

    private Border BuildModule(EmulatedModule module)
    {
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var plates = new WrapPanel { Margin = new Thickness(4) };
        foreach (var plate in LayoutFor(module, placed))
            plates.Children.Add(plate);

        // Anything in the catalogue that the picture layout does not place still gets a row, so nothing is ever missing.
        var rest = module.Controls.Where(c => !placed.Contains(c.Name)).ToList();
        if (rest.Count > 0)
        {
            var stack = new StackPanel { Width = 280 };
            foreach (var def in rest)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3), LastChildFill = true };
                var label = new TextBlock
                {
                    Text = def.Label,
                    Width = 110,
                    Foreground = Brushes.White,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(label, Dock.Left);
                row.Children.Add(label);
                row.Children.Add(BuildControl(module, def));
                stack.Children.Add(row);
            }

            plates.Children.Add(Plate(stack, "Other controls", Color.FromRgb(0x3B, 0x3B, 0x3B), false));
        }

        // A title strip above the panel body (a GroupBox put the title on the border line, unreadable on this dark window).
        var title = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)),
            Padding = new Thickness(10, 6, 10, 6),
            Child = new TextBlock
            {
                Text = module.Id.ToWire() + " PANEL",
                Foreground = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
                FontWeight = FontWeights.Bold,
                FontSize = 15
            }
        };
        var body = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xB4, 0xB4, 0xB4)),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = plates }
        };
        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(title, Dock.Top);
        dock.Children.Add(title);
        dock.Children.Add(body);
        return new Border
        {
            Margin = new Thickness(4),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A)),
            BorderThickness = new Thickness(1),
            Child = dock
        };
    }

    // ───────────── desk layout, after the in-game pictures of the Class 375 cab ─────────────

    private static readonly Color PlateDark = Color.FromRgb(0x3B, 0x3B, 0x3B);
    private static readonly Color PlateYellow = Color.FromRgb(0xD8, 0xC6, 0x3A);

    private IEnumerable<UIElement> LayoutFor(EmulatedModule module, HashSet<string> placed)
    {
        // One captioned control. A button can share a plate position with a lamp (lit push-button).
        UIElement Cell(string name, string caption, string? lamp = null, double size = 40, Brush? captionBrush = null)
        {
            placed.Add(name);
            if (lamp is not null)
                placed.Add(lamp);

            var def = module.Controls.FirstOrDefault(c => c.Name == name);
            var stack = new StackPanel { Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Center };
            if (def is null)
            {
                stack.Children.Add(new TextBlock { Text = name + " (not in catalogue)", Foreground = Brushes.Gray });
            }
            else
            {
                stack.Children.Add(def.Kind switch
                {
                    ControlKind.Button => PushFace(module, def, size, ButtonColour(name), lamp),
                    ControlKind.Led => LampFace(def, size),
                    _ => BuildControl(module, def)
                });
            }

            stack.Children.Add(new TextBlock
            {
                Text = caption,
                FontSize = 10,
                Foreground = captionBrush ?? Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 90,
                Margin = new Thickness(0, 3, 0, 0)
            });
            return stack;
        }

        UIElement Row(params UIElement[] cells)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var cell in cells)
                panel.Children.Add(cell);
            return panel;
        }

        UIElement Cluster(UIElement a, UIElement b, UIElement c, UIElement d)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            void Put(UIElement e, int row, int col)
            {
                Grid.SetRow(e, row);
                Grid.SetColumn(e, col);
                grid.Children.Add(e);
            }

            Put(a, 0, 0);
            Put(b, 0, 1);
            Put(c, 1, 0);
            Put(d, 1, 1);
            return grid;
        }

        var dark = Brushes.Black;

        switch (module.Id.ToWire())
        {
            case "LEFT":
                yield return Plate(Cell("CAB_LIGHT", "Cab light RH side", size: 34), null, PlateDark);
                yield return Plate(
                    Cluster(
                        Cell("LAMP_DS_DOORS_OPEN", "Doors open", captionBrush: dark),
                        Cell("DS_SDO_RELEASE", "SDO release", captionBrush: dark),
                        Cell("DS_DOOR_RELEASE", "Door release", captionBrush: dark),
                        Cell("DS_ALL_RELEASE", "All release", captionBrush: dark)),
                    "LEFT DOORS", PlateYellow, true);
                yield return Plate(Cell("SUNFLOWER", "AWS", size: 50), null, PlateDark);
                yield return Plate(Cell("WHISTLE", "Depot whistle"), null, PlateDark);
                yield return Plate(Cell("DS_DOOR_CLOSE", "Door close interlock", "LAMP_DS_DOOR_CLOSE"), null, PlateDark);
                yield return Plate(Cell("COUPLE", "Couple"), null, PlateDark);
                yield return Plate(Row(Cell("LAMP_MCB_VCB", "MCB/ADD", size: 34), Cell("LAMP_LINE", "Line", size: 34)), null, PlateDark);
                var driving = new StackPanel();
                driving.Children.Add(Row(Cell("MASTER_KEY", "Master key"), Cell("REVERSER", "Reverser"), Cell("BRAKE_HOLD", "Brake hold")));
                driving.Children.Add(Cell("HANDLE", "Power / brake handle"));
                yield return Plate(driving, "DRIVING", PlateDark);
                break;

            case "CENTRE":
                yield return Plate(Row(Cell("DRA", "DRA push-set / pull-reset"), Cell("LAMP_DRA", "DRA lamp", size: 30)), null, PlateDark);
                yield return Plate(
                    Dial("mph", placed, new (string, Func<double, double>, Color, string)[]
                    {
                        ("GAUGE_SPEEDO", f => 240 + 240 * f, NeedleGrey, "Speed")
                    }, "LAMP_SPEEDO", new[] { 120.0 }, labelStep: 20, tickStep: 5, redMark: 100),
                    "SPEEDOMETER", Color.FromRgb(0x20, 0x20, 0x20));
                yield return Plate(
                    Dial("bar", placed, new (string, Func<double, double>, Color, string)[]
                    {
                        ("GAUGE_MR", f => 180 + 180 * f, NeedleGrey, "m.r."),
                        ("GAUGE_BC", f => 180 - 180 * f, NeedleGrey, "b.c.")
                    }, "LAMP_BRAKE_GAUGE", new[] { 10.0, 7.0 }, labelStep: 1, tickStep: 0.5,
                    pivotOffsets: new[] { -9.0, 9.0 }, needleTop: 0.26),
                    "BRAKE PRESSURE", Color.FromRgb(0x20, 0x20, 0x20));
                yield return Plate(Cell("SAND", "Traction sand", "LAMP_SAND"), null, PlateDark);
                yield return Plate(Cell("FAULT_ACK", "Train fault acknowledge", "LAMP_FAULT_ACK"), null, PlateDark);
                yield return Plate(
                    Row(Cell("LAMP_TPWS_BRAKE", "Brake demand", size: 34),
                        Cell("LAMP_TPWS_FAULT", "Temporary isolation / fault", size: 34),
                        Cell("TSO", "Train stop override", "LAMP_TSO")),
                    "TPWS", PlateDark);
                yield return Plate(Cell("LAMP_SAFETY_ISO", "Safety systems isolated", size: 34), null, PlateDark);
                yield return Plate(Cell("AWS_RESET", "AWS reset", size: 58), null, PlateDark);
                break;

            case "RIGHT":
                yield return Plate(
                    Cluster(
                        Cell("SM_SDO_RELEASE", "SDO release"),
                        Cell("LAMP_SM_DOORS_OPEN", "Doors open"),
                        Cell("SM_ALL_RELEASE", "All release"),
                        Cell("SM_DOOR_RELEASE", "Door release")),
                    "RIGHT DOORS", PlateDark);
                yield return Plate(Cell("UNCOUPLE", "Uncouple"), null, PlateDark);
                yield return Plate(Cell("HORN", "Warning horn"), null, PlateDark);
                yield return Plate(Cell("SM_DOOR_CLOSE", "Door close interlock", "LAMP_SM_DOOR_CLOSE"), null, PlateDark);
                yield return Plate(Row(Cell("WIPER", "Wash / wipe"), Cell("WASH_BTN", "Wash")), null, PlateDark);
                yield return Plate(Cell("HAZARD_BTN", "Hazard lights"), null, PlateDark);
                yield return Plate(Cell("EMERGENCY_STOP", "Emergency stop"), null, PlateDark);
                break;
        }

    }

    private static Border Plate(UIElement content, string? title, Color background, bool darkText = false)
    {
        var inner = new StackPanel();
        if (title is not null)
        {
            inner.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = darkText ? Brushes.Black : Brushes.LightGray,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 2)
            });
        }

        inner.Children.Add(content);
        return new Border
        {
            Background = new SolidColorBrush(background),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8),
            Margin = new Thickness(5),
            VerticalAlignment = VerticalAlignment.Top,
            Child = inner
        };
    }

    // The real cab's dial lights are green (reference screenshot, 1 Dec): pale lime markings, green glow round the scale.
    private static readonly Color NeedleGrey = Color.FromRgb(0xDD, 0xDD, 0xD5);
    private static readonly Color DialMarkOff = Color.FromRgb(0x7C, 0x80, 0x74);
    private static readonly Color DialMarkOn = Color.FromRgb(0xCF, 0xF7, 0x9A);
    private static readonly Color DialGlow = Color.FromRgb(0x2A, 0x6E, 0x14);

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private static (Color Off, Color On) LampColours(string name) => name switch
    {
        "LAMP_DS_DOORS_OPEN" or "LAMP_SM_DOORS_OPEN" or "LAMP_TPWS_BRAKE" or "LAMP_SAFETY_ISO" or "LAMP_FAULT_ACK" => (Color.FromRgb(0x6A, 0x12, 0x12), Color.FromRgb(0xFF, 0x30, 0x30)),
        "LAMP_DS_DOOR_CLOSE" or "LAMP_SM_DOOR_CLOSE" => (Color.FromRgb(0x14, 0x1E, 0x6E), Color.FromRgb(0x5A, 0x78, 0xFF)),
        "SUNFLOWER" => (Color.FromRgb(0x22, 0x22, 0x22), Color.FromRgb(0xFF, 0xD7, 0x00)),
        "LAMP_LINE" => (Color.FromRgb(0x4A, 0x3A, 0x10), Color.FromRgb(0xFF, 0xC0, 0x40)),
        "LAMP_MCB_VCB" => (Color.FromRgb(0x55, 0x55, 0x55), Color.FromRgb(0xFF, 0xFF, 0xF0)),
        "LAMP_TPWS_FAULT" => (Color.FromRgb(0x55, 0x3A, 0x10), Color.FromRgb(0xFF, 0xA0, 0x20)),
        _ => (Color.FromRgb(0x44, 0x44, 0x44), Color.FromRgb(0xFF, 0xB0, 0x20))
    };

    // Resting colour of a push-button face, as on the real plates.
    private static Color ButtonColour(string name) => name switch
    {
        "CAB_LIGHT" => Color.FromRgb(0x1A, 0x1A, 0x1A),
        "COUPLE" => Color.FromRgb(0x1E, 0x2F, 0xD0),
        "DS_DOOR_CLOSE" or "SM_DOOR_CLOSE" => Color.FromRgb(0x14, 0x1E, 0x6E),
        "SAND" or "TSO" => Color.FromRgb(0xC8, 0x8A, 0x1A),
        "AWS_RESET" => Color.FromRgb(0xE8, 0xD8, 0x20),
        _ => Color.FromRgb(0xC0, 0x28, 0x2D)
    };

    private UIElement LampFace(ControlDefinition def, double size)
    {
        var (off, on) = LampColours(def.Name);
        var lamp = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = new SolidColorBrush(off),
            Stroke = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)),
            StrokeThickness = 4
        };
        _outputViews[def.Name] = value => lamp.Fill = new SolidColorBrush(Lerp(off, on, Math.Clamp(value / 255.0, 0, 1)));
        return lamp;
    }

    /// <summary>A round push-button. Hold with the mouse, Ctrl+click to keep it pressed. An optional lamp lights its face.</summary>
    private UIElement PushFace(EmulatedModule module, ControlDefinition def, double size, Color colour, string? lampName)
    {
        var face = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = new SolidColorBrush(colour),
            Stroke = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)),
            StrokeThickness = 4,
            Cursor = Cursors.Hand,
            ToolTip = def.Label + ". Hold with the mouse. Ctrl+click keeps it pressed (click again to let go), so two buttons can be held at once."
        };

        if (lampName is not null)
        {
            var (off, on) = LampColours(lampName);
            face.Fill = new SolidColorBrush(off);
            _outputViews[lampName] = value => face.Fill = new SolidColorBrush(Lerp(off, on, Math.Clamp(value / 255.0, 0, 1)));
        }

        var pressed = false;
        var latched = false;

        void Show() => face.Stroke = new SolidColorBrush(latched ? Colors.Gold : pressed ? Colors.White : Color.FromRgb(0x10, 0x10, 0x10));

        void Press()
        {
            if (pressed)
                return;
            pressed = true;
            Show();
            module.SetInput(def.Name, 1);
        }

        void Release()
        {
            if (!pressed || latched)
                return;
            pressed = false;
            Show();
            module.SetInput(def.Name, 0);
        }

        face.MouseLeftButtonDown += (_, _) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                latched = !latched;
                if (latched)
                    Press();
                else
                {
                    pressed = true; // let Release() send the 0
                    Release();
                }

                Show();
                return;
            }

            if (latched)
                latched = false;
            Press();
        };
        face.MouseLeftButtonUp += (_, _) => Release();
        face.MouseLeave += (_, _) => Release();
        return face;
    }

    /// <summary>
    /// A dial with one or more needles driven by gauge outputs (0..1000), plus a readout line each. The printed scale is drawn in
    /// the green of the real cab's dial lights: dim with the light off, glowing with it on.
    /// </summary>
    /// <param name="scaleMaxes">Top of each needle's printed scale, in the dial's own units (needle at full travel points there).</param>
    /// <param name="pivotOffsets">Sideways shift of each needle's hub from the dial centre, for dials with two hubs.</param>
    /// <param name="needleTop">How far up the dial a needle reaches, as a fraction of the dial size (smaller = longer).</param>
    /// <param name="redMark">A scale value drawn as a red tick (the speedometer's red mark).</param>
    private UIElement Dial(
        string unitText,
        HashSet<string> placed,
        (string Name, Func<double, double> Angle, Color Needle, string Label)[] needles,
        string? lampName = null,
        double[]? scaleMaxes = null,
        double labelStep = 0,
        double tickStep = 0,
        double[]? pivotOffsets = null,
        double needleTop = 0.12,
        double? redMark = null)
    {
        const double size = 150;
        const double centre = size / 2;
        var canvas = new Canvas { Width = size, Height = size };
        var face = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = Brushes.Black,
            Stroke = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x70)),
            StrokeThickness = 3
        };
        canvas.Children.Add(face);

        var markBrush = new SolidColorBrush(DialMarkOff);

        // Printed scale: long ticks and numbers at labelStep, medium every second tick, short between.
        for (var n = 0; n < needles.Length && tickStep > 0; n++)
        {
            var max = scaleMaxes is not null && n < scaleMaxes.Length ? scaleMaxes[n] : 0;
            if (max <= 0)
                continue;

            var angleOf = needles[n].Angle;
            var count = (int)Math.Round(max / tickStep);
            for (var k = 0; k <= count; k++)
            {
                var v = k * tickStep;
                var theta = angleOf(v / max) * Math.PI / 180.0;
                var major = labelStep > 0 && Math.Abs(v / labelStep - Math.Round(v / labelStep)) < 1e-6;
                var medium = !major && k % 2 == 0;
                var red = redMark is { } rm && Math.Abs(v - rm) < 1e-6;
                var inner = centre - (major ? 15 : medium ? 11 : 8);
                canvas.Children.Add(new Line
                {
                    X1 = centre + Math.Sin(theta) * inner,
                    Y1 = centre - Math.Cos(theta) * inner,
                    X2 = centre + Math.Sin(theta) * (centre - 5),
                    Y2 = centre - Math.Cos(theta) * (centre - 5),
                    Stroke = red ? Brushes.Red : markBrush,
                    StrokeThickness = red ? 3 : major ? 2 : 1
                });

                if (!major || (n > 0 && k == 0))
                    continue; // one "0" is enough where two scales meet at the bottom

                var text = new TextBlock
                {
                    Text = v.ToString("0.#"),
                    Width = 18,
                    TextAlignment = TextAlignment.Center,
                    FontSize = 9,
                    Foreground = markBrush
                };
                Canvas.SetLeft(text, centre + Math.Sin(theta) * (centre - 27) - 9);
                Canvas.SetTop(text, centre - Math.Cos(theta) * (centre - 27) - 7);
                canvas.Children.Add(text);
            }
        }

        if (lampName is not null)
        {
            placed.Add(lampName);
            _outputViews[lampName] = value =>
            {
                var t = Math.Clamp(value / 255.0, 0, 1);
                markBrush.Color = Lerp(DialMarkOff, DialMarkOn, t);
                face.Fill = new RadialGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Colors.Black, 0.0),
                    new GradientStop(Colors.Black, 0.6),
                    new GradientStop(Lerp(Colors.Black, DialGlow, t), 1.0)
                });
            };
        }

        var unit = new TextBlock { Text = unitText, Foreground = markBrush, FontSize = 13, FontWeight = FontWeights.Bold };
        Canvas.SetLeft(unit, centre - 14);
        Canvas.SetTop(unit, size * 0.68);
        canvas.Children.Add(unit);

        var readouts = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        for (var n = 0; n < needles.Length; n++)
        {
            var (name, angle, colour, label) = needles[n];
            placed.Add(name);
            var offset = pivotOffsets is not null && n < pivotOffsets.Length ? pivotOffsets[n] : 0;
            var pivotX = centre + offset;
            var rotate = new RotateTransform(angle(0), pivotX, centre);
            canvas.Children.Add(new Line
            {
                X1 = pivotX,
                Y1 = centre,
                X2 = pivotX,
                Y2 = size * needleTop,
                Stroke = new SolidColorBrush(colour),
                StrokeThickness = 3,
                StrokeEndLineCap = PenLineCap.Round,
                RenderTransform = rotate
            });

            if (offset != 0)
            {
                // Two-hub dial: a hub for each needle, with its name printed on the face beside it.
                canvas.Children.Add(new Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Fill = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0x98)),
                    RenderTransform = new TranslateTransform(pivotX - 5, centre - 5)
                });
                var tag = new TextBlock { Text = label, FontSize = 9, FontWeight = FontWeights.Bold, Foreground = markBrush };
                Canvas.SetLeft(tag, offset < 0 ? pivotX - 34 : pivotX + 12);
                Canvas.SetTop(tag, centre - 7);
                canvas.Children.Add(tag);
            }

            var binding = _mapper?.Outputs.FirstOrDefault(o => o.Control.Name == name);
            var showUnits = binding?.Curve is not null && !string.IsNullOrEmpty(binding.Unit);
            var readout = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xCF, 0xF7, 0x9A)), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Text = label + ": 0" };
            readouts.Children.Add(readout);

            _outputViews[name] = value =>
            {
                rotate.Angle = angle(Math.Clamp(value / 1000.0, 0, 1));
                readout.Text = showUnits
                    ? $"{label}: {binding!.Curve!.InverseEvaluate(value):0.#} {binding.Unit}"
                    : $"{label}: {value}";
            };
        }

        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(canvas);
        panel.Children.Add(readouts);
        return panel;
    }

    private UIElement BuildControl(EmulatedModule module, ControlDefinition def)
    {
        switch (def.Kind)
        {
            case ControlKind.Button:
            {
                var pressed = false;
                var latched = false;
                var button = new Button
                {
                    Content = "Hold",
                    Width = 80,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    ToolTip = "Hold with the mouse. Ctrl+click makes it stay pressed (click again to let go), so you can hold two buttons at once."
                };

                void Press()
                {
                    if (pressed)
                        return;
                    pressed = true;
                    module.SetInput(def.Name, 1);
                }

                void Release()
                {
                    if (!pressed || latched)
                        return;
                    pressed = false;
                    module.SetInput(def.Name, 0);
                }

                button.PreviewMouseLeftButtonDown += (_, _) =>
                {
                    if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                    {
                        // Ctrl+click toggles "stay pressed", so two buttons can be held together with one mouse.
                        latched = !latched;
                        button.Content = latched ? "Held" : "Hold";
                        if (latched)
                            Press();
                        return;
                    }

                    if (latched)
                    {
                        latched = false;
                        button.Content = "Hold";
                    }

                    Press();
                };
                button.PreviewMouseLeftButtonUp += (_, _) => Release();
                button.LostMouseCapture += (_, _) => Release();
                button.MouseLeave += (_, _) => Release();
                return button;
            }

            case ControlKind.Switch:
            {
                var check = new CheckBox { Content = "On", IsChecked = module.GetValue(def.Name) != 0 };
                check.Checked += (_, _) => module.SetInput(def.Name, 1);
                check.Unchecked += (_, _) => module.SetInput(def.Name, 0);
                return check;
            }

            case ControlKind.Selector:
            {
                var combo = new ComboBox
                {
                    ItemsSource = def.Positions,
                    SelectedIndex = module.GetValue(def.Name) - def.Min,
                    Width = 120,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedIndex >= 0)
                        module.SetInput(def.Name, def.Min + combo.SelectedIndex);
                };
                return combo;
            }

            case ControlKind.Analog:
            {
                var entry = _mapper?.FindInput(def.Name);
                var notches = entry?.Curve is not null && entry.Notches is { Count: > 0 } ? entry.Notches : null;

                var readout = new TextBlock { Width = notches is null ? 44 : 100, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(readout, Dock.Right);

                var slider = new Slider
                {
                    Minimum = def.Min,
                    Maximum = def.Max,
                    Value = module.GetValue(def.Name),
                    SmallChange = 1,
                    LargeChange = 32,
                    VerticalAlignment = VerticalAlignment.Center
                };

                string Describe(int value)
                {
                    if (notches is null)
                        return value.ToString();

                    // Name of the detent whose sim value is nearest to what this raw reading means.
                    var simValue = entry!.Curve!.Evaluate(value);
                    var nearest = notches.OrderBy(n => Math.Abs(n.Value - simValue)).First();
                    return $"{value} ({nearest.Name})";
                }

                readout.Text = Describe((int)slider.Value);
                slider.ValueChanged += (_, e) =>
                {
                    var value = (int)Math.Round(e.NewValue);
                    readout.Text = Describe(value);
                    module.SetInput(def.Name, value);
                };

                var panel = new DockPanel { LastChildFill = true };
                panel.Children.Add(readout);

                if (notches is null)
                {
                    panel.Children.Add(slider);
                    return panel;
                }

                // Notch picker: jumps the handle to the raw reading that selects that detent in the sim.
                var picker = new ComboBox
                {
                    ItemsSource = notches.Select(n => n.Name).ToList(),
                    Width = 64,
                    ToolTip = "Jump the handle to a notch"
                };
                DockPanel.SetDock(picker, Dock.Left);
                picker.SelectionChanged += (_, _) =>
                {
                    if (picker.SelectedIndex < 0)
                        return;
                    var raw = entry!.Curve!.InverseEvaluate(notches[picker.SelectedIndex].Value);
                    slider.Value = Math.Clamp(Math.Round(raw), def.Min, def.Max);
                };
                panel.Children.Add(picker);
                panel.Children.Add(slider);
                return panel;
            }

            case ControlKind.Led:
            {
                var lamp = new Ellipse { Width = 18, Height = 18, Fill = LampOff, HorizontalAlignment = HorizontalAlignment.Left };
                _outputViews[def.Name] = value =>
                {
                    lamp.Fill = value > 0 ? LampOn : LampOff;
                    lamp.Opacity = value > 0 ? 0.4 + 0.6 * value / 255.0 : 1.0;
                };
                return lamp;
            }

            default: // Gauge
            {
                var binding = _mapper?.Outputs.FirstOrDefault(o => o.Control.Name == def.Name);
                var showUnits = binding?.Curve is not null && !string.IsNullOrEmpty(binding.Unit);

                var bar = new ProgressBar { Minimum = def.Min, Maximum = def.Max, Height = 16, VerticalAlignment = VerticalAlignment.Center };
                var readout = new TextBlock { Width = showUnits ? 90 : 44, TextAlignment = TextAlignment.Right, Text = "0" };
                DockPanel.SetDock(readout, Dock.Right);
                _outputViews[def.Name] = value =>
                {
                    bar.Value = value;
                    readout.Text = showUnits
                        ? $"{binding!.Curve!.InverseEvaluate(value):0.#} {binding.Unit}"
                        : value.ToString();
                };

                var panel = new DockPanel { LastChildFill = true };
                panel.Children.Add(readout);
                panel.Children.Add(bar);
                return panel;
            }
        }
    }
}
