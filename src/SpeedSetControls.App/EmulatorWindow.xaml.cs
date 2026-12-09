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
/// Clickable stand-in for the panels (LEFT, CENTRE, RIGHT and PBC). Hold a button with the mouse, flip switches, pick selector positions,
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
            RootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(module.Id.ToWire() switch { "LEFT" => PanelWidthLeft, "CENTRE" => PanelWidthCentre, "PBC" => PanelWidthPbc, _ => PanelWidthRight }, GridUnitType.Star) });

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

    private const double PanelHeight = 840;

    private Border BuildModule(EmulatedModule module)
    {
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var width = module.Id.ToWire() switch { "LEFT" => PanelWidthLeft, "CENTRE" => PanelWidthCentre, "PBC" => PanelWidthPbc, _ => PanelWidthRight };

        // The panel is laid out in the coordinates of the in-game photo, then the whole thing is scaled to fit the window.
        var canvas = new Canvas
        {
            Width = width,
            Height = PanelHeight,
            Background = new LinearGradientBrush(Color.FromRgb(0xE2, 0xE2, 0xE2), Color.FromRgb(0xCA, 0xCA, 0xCA), 90)
        };
        Layout(module, placed, canvas);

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

            var other = Plate(stack, "Other controls", PlateDark, false);
            Canvas.SetLeft(other, 20);
            Canvas.SetTop(other, PanelHeight - 6);
            canvas.Height = PanelHeight + 40 * rest.Count + 30;
            canvas.Children.Add(other);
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
            Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)),
            Child = new Viewbox { Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, Child = canvas }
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

    // ───────────── desk layout, after the in-game picture of the Class 375/3 cab (TSW) ─────────────

    // Panel sizes in the picture's pixels, so the positions below are the picture's own coordinates.
    internal const double PanelWidthLeft = 575, PanelWidthCentre = 706, PanelWidthRight = 436, PanelWidthPbc = 480;

    private static readonly Color PlateDark = Color.FromRgb(0x2A, 0x2A, 0x2A);
    private static readonly Color PlateYellow = Color.FromRgb(0xD8, 0xC6, 0x3A);

    private void Layout(EmulatedModule module, HashSet<string> placed, Canvas canvas)
    {
        // One captioned control, centred on a fixed-width cell. A button can share a spot with a lamp (lit push-button).
        UIElement Cell(string name, string caption, string? lamp = null, double size = 52, Brush? captionBrush = null, double fontSize = 11.5, double width = 100)
        {
            placed.Add(name);
            if (lamp is not null)
                placed.Add(lamp);

            var def = module.Controls.FirstOrDefault(c => c.Name == name);
            var stack = new StackPanel { Margin = new Thickness(4), Width = width, HorizontalAlignment = HorizontalAlignment.Center };
            if (def is null)
            {
                stack.Children.Add(new TextBlock { Text = name + " (not in catalogue)", Foreground = Brushes.Gray });
            }
            else
            {
                var face = def.Kind switch
                {
                    ControlKind.Button => PushFace(module, def, size, ButtonColour(name), lamp),
                    ControlKind.Led => LampFace(def, size),
                    _ => BuildControl(module, def)
                };
                if (face is FrameworkElement fe && def.Kind != ControlKind.Analog)
                {
                    fe.HorizontalAlignment = HorizontalAlignment.Center;
                    if (def.Kind == ControlKind.Selector && !double.IsNaN(width))
                        fe.Width = Math.Min(fe.Width, Math.Max(60, width - 8));
                }

                stack.Children.Add(face);
            }

            if (caption.Length > 0)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = caption,
                    FontSize = fontSize,
                    Foreground = captionBrush ?? Brushes.White,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                });
            }

            return stack;
        }

        void Put(UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            canvas.Children.Add(e);
        }

        // A plate at the photo's coordinates, with its contents centred in it both ways.
        Border Plate1(double x, double y, double w, double h, UIElement? content = null, Brush? edge = null, double radius = 12, Color? colour = null)
        {
            var b = new Border
            {
                Width = w,
                Height = h,
                Background = new SolidColorBrush(colour ?? PlateDark),
                CornerRadius = new CornerRadius(radius),
                BorderBrush = edge,
                BorderThickness = new Thickness(edge is null ? 0 : 2)
            };
            if (content is not null)
            {
                if (content is FrameworkElement fe)
                {
                    fe.HorizontalAlignment = HorizontalAlignment.Center;
                    fe.VerticalAlignment = VerticalAlignment.Center;
                }

                b.Child = content;
            }

            Put(b, x, y);
            return b;
        }

        TextBlock Text(string text, double size, Brush fg, bool bold = false, double width = double.NaN) => new()
        {
            Text = text,
            Width = width,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            FontSize = size,
            Foreground = fg,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        UIElement RowOf(params UIElement[] cells)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var cell in cells)
                panel.Children.Add(cell);
            return panel;
        }

        UIElement ColumnOf(params UIElement[] items)
        {
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var item in items)
                panel.Children.Add(item);
            return panel;
        }

        UIElement TwoByTwo(UIElement a, UIElement b, UIElement c, UIElement d)
        {
            var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            var items = new[] { a, b, c, d };
            for (var i = 0; i < 4; i++)
            {
                Grid.SetRow(items[i], i / 2);
                Grid.SetColumn(items[i], i % 2);
                grid.Children.Add(items[i]);
            }

            return grid;
        }

        void Screws(double w)
        {
            foreach (var (sx, sy) in new[] { (22.0, 22.0), (w - 22, 22.0), (22.0, 566.0), (w - 22, 566.0) })
            {
                var screw = new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50)), Stroke = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)), StrokeThickness = 2 };
                Put(screw, sx - 8, sy - 8);
            }
        }

        var dark = Brushes.Black;
        var white = Brushes.White;
        var panelEdge = new SolidColorBrush(Color.FromRgb(0xB0, 0x20, 0x20)); // red-edged plates (couple, uncouple)
        var small = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0));
        double ox = 0, oy = 40;
        double X(double v) => v - ox;
        double Y(double v) => v - oy;

        switch (module.Id.ToWire())
        {
            case "LEFT":
                ox = 35;
                Screws(PanelWidthLeft);
                Plate1(X(115), Y(108), 88, 108, Cell("CAB_LIGHT", "Cab light RH side", size: 50, width: 84));

                // The yellow "3 step check" plate is L-shaped: a wide top bar and a taller left block.
                Plate1(X(237), Y(92), 248, 83, null, null, 12, PlateYellow);
                Plate1(X(237), Y(92), 158, 194, TwoByTwo(
                    Cell("LAMP_DS_DOORS_OPEN", "Doors open", captionBrush: dark, size: 54, fontSize: 10, width: 76),
                    Cell("DS_SDO_RELEASE", "SDO release", captionBrush: dark, size: 54, fontSize: 10, width: 76),
                    Cell("DS_DOOR_RELEASE", "Door release", captionBrush: dark, size: 54, fontSize: 10, width: 76),
                    Cell("DS_ALL_RELEASE", "All release", captionBrush: dark, size: 54, fontSize: 10, width: 76)),
                    null, 12, PlateYellow);
                Put(Text("←\n3\nSTEP CHECK", 13, dark, false, 80), X(436) - 40, Y(108));

                Put(Cell("SUNFLOWER", "AWS", captionBrush: dark, size: 92, fontSize: 11), X(487) - 50, Y(243) - 52);

                Plate1(X(115), Y(372), 86, 108, Cell("WHISTLE", "Depot whistle", size: 52, width: 80));
                Plate1(X(312), Y(372), 86, 108, Cell("DS_DOOR_CLOSE", "Door close interlock", "LAMP_DS_DOOR_CLOSE", size: 54, fontSize: 10, width: 80));

                // Speaker grille: no function, drawn for the look.
                var grille = new Canvas { Width = 92, Height = 106 };
                for (var gy = 0; gy < 7; gy++)
                    for (var gx = 0; gx < 5; gx++)
                    {
                        var dot = new Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)) };
                        Canvas.SetLeft(dot, 2 + gx * 18 + (gy % 2) * 9);
                        Canvas.SetTop(dot, 2 + gy * 16);
                        grille.Children.Add(dot);
                    }

                Plate1(X(432), Y(375), 110, 122, grille);

                Plate1(X(110), Y(495), 98, 127, ColumnOf(
                    Cell("COUPLE", "Couple", size: 54, width: 90),
                    Text("DO NOT PRESS THIS BUTTON UNTIL THE IDK IS CORRECTLY CONFIGURED", 6.5, small, false, 82)), panelEdge);

                Plate1(X(225), Y(497), 171, 109, RowOf(
                    Cell("LAMP_MCB_VCB", "MCB/ADD", size: 46, width: 80),
                    Cell("LAMP_LINE", "Line", size: 46, width: 80)));

                break;

            case "CENTRE":
                ox = 612;
                Screws(PanelWidthCentre);

                // DRA: lamp on top (goes red when set), label, then the push-set / pull-reset control.
                Plate1(X(620), Y(80), 145, 267, ColumnOf(
                    Cell("LAMP_DRA", "", size: 46),
                    Text("DRA", 17, white, true),
                    Cell("DRA", "PUSH - SET\nPULL - RESET", fontSize: 10)), null, 18);

                // Speedometer: square black bezel.
                Plate1(X(770), Y(72), 280, 290, Dial("mph", placed, new (string, Func<double, double>, Color, string)[]
                {
                    ("GAUGE_SPEEDO", f => 240 + 240 * f, NeedleGrey, "Speed")
                }, "LAMP_SPEEDO", new[] { 120.0 }, labelStep: 20, tickStep: 5, redMark: 100, size: 215),
                    new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)), 6, Color.FromRgb(0x14, 0x14, 0x14));

                // Brake gauge (two needles, m.r. and b.c.).
                Plate1(X(1068), Y(72), 218, 222, Dial("bar", placed, new (string, Func<double, double>, Color, string)[]
                {
                    ("GAUGE_MR", f => 180 + 180 * f, NeedleGrey, "m.r."),
                    ("GAUGE_BC", f => 180 - 180 * f, NeedleGrey, "b.c.")
                }, "LAMP_BRAKE_GAUGE", new[] { 10.0, 7.0 }, labelStep: 1, tickStep: 0.5,
                    pivotOffsets: new[] { -9.0, 9.0 }, needleTop: 0.26, size: 172),
                    null, 16, Color.FromRgb(0x14, 0x14, 0x14));

                // Anti-icing: hold the yellow button about 2 s and it lights, hold again to switch it off. Nothing in the sim.
                Plate1(X(1062), Y(308), 204, 124, ColumnOf(
                    Cell("ANTI_ICE_BTN", "", "LAMP_ANTI_ICE", size: 54, width: 90),
                    Text("ANTI-ICING\nON / OFF", 10.5, white)));

                Plate1(X(645), Y(353), 97, 122, Cell("SAND", "TRACTION SAND", "LAMP_SAND", size: 54, fontSize: 10, width: 90));
                Plate1(X(645), Y(490), 97, 122, Cell("LAMP_FAULT_ACK", "TRAIN FAULT\nACKNOWLEDGE", size: 54, fontSize: 10, width: 90));

                // Yellow notice plate.
                Plate1(X(806), Y(375), 206, 93, ColumnOf(
                    Text("Unsolicited brake application", 7.5, dark, true),
                    Text("Check the TPWS brake demand light", 12.5, dark),
                    Text("If the brake demand is illuminated:\n• DO NOT MOVE THE TRAIN\n• Report the incident to the signaller immediately\n• Act in accordance with instructions given\n• Do not move until instructed to do so", 7, dark, false, 198)),
                    null, 6, PlateYellow);

                Plate1(X(781), Y(484), 255, 123, ColumnOf(
                    Text("TPWS", 14, white, true),
                    RowOf(
                        Cell("LAMP_TPWS_BRAKE", "BRAKE\nDEMAND", size: 48, fontSize: 9.5, width: 82),
                        Cell("LAMP_TPWS_FAULT", "TEMPORARY\nISOLATION / FAULT", size: 48, fontSize: 9.5, width: 82),
                        Cell("TSO", "TRAIN STOP\nOVERRIDE", "LAMP_TSO", size: 48, fontSize: 9.5, width: 82))));

                Plate1(X(1077), Y(487), 98, 123, Cell("LAMP_SAFETY_ISO", "SAFETY SYSTEMS\nISOLATED", size: 50, fontSize: 9.5, width: 92));
                Plate1(X(1190), Y(478), 108, 122, Cell("AWS_RESET", "AWS RESET", size: 78, fontSize: 10, width: 100), null, 14);
                break;

            case "PBC":
                // The driving controls (not in the in-game photo) on their own unit.
                Screws(PanelWidthPbc);
                var driving = new StackPanel();
                driving.Children.Add(RowOf(Cell("MASTER_KEY", "Master key", width: double.NaN), Cell("REVERSER", "Reverser", width: double.NaN), Cell("BRAKE_HOLD", "Brake hold", width: double.NaN)));
                driving.Children.Add(Cell("HANDLE", "Power / brake handle", width: double.NaN));
                Put(Plate(driving, "PBC", PlateDark), 40, 60);
                break;

            case "RIGHT":
                ox = 1320;
                Screws(PanelWidthRight);
                Plate1(X(1360), Y(87), 164, 193, TwoByTwo(
                    Cell("SM_SDO_RELEASE", "SDO release", fontSize: 10, width: 76),
                    Cell("LAMP_SM_DOORS_OPEN", "Doors open", fontSize: 10, width: 76),
                    Cell("SM_ALL_RELEASE", "All release", fontSize: 10, width: 76),
                    Cell("SM_DOOR_RELEASE", "Door release", fontSize: 10, width: 76)));

                Plate1(X(1543), Y(75), 132, 137, ColumnOf(
                    Cell("UNCOUPLE", "UNCOUPLE", size: 56, fontSize: 10, width: 100),
                    Text("DO NOT PRESS THIS BUTTON UNTIL THE IDK IS CORRECTLY CONFIGURED", 6, small, false, 110)), panelEdge);

                // Warning horn: label plate, then the joystick well (the horn selector sits under the stick).
                Plate1(X(1555), Y(245), 67, 50, Text("WARNING HORN\nHIGH  ↕  LOW", 7, white, false, 64), null, 4);
                var stick = new Canvas { Width = 80, Height = 90 };
                var shaft = new Line { X1 = 30, Y1 = 75, X2 = 55, Y2 = 12, Stroke = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)), StrokeThickness = 16, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                var stickBase = new Ellipse { Width = 36, Height = 20, Fill = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)) };
                Canvas.SetLeft(stickBase, 14);
                Canvas.SetTop(stickBase, 66);
                stick.Children.Add(shaft);
                stick.Children.Add(stickBase);
                Plate1(X(1507), Y(298), 173, 167, ColumnOf(stick, Cell("HORN", "", width: 130)), null, 4, Color.FromRgb(0x30, 0x30, 0x30));

                Plate1(X(1370), Y(358), 98, 124, Cell("SM_DOOR_CLOSE", "Door close interlock", "LAMP_SM_DOOR_CLOSE", size: 54, fontSize: 10, width: 86));
                Plate1(X(1370), Y(497), 98, 105, Cell("HAZARD_BTN", "HAZARD LIGHTS", "LAMP_HAZARD", size: 50, fontSize: 10, width: 90));
                Plate1(X(1478), Y(493), 222, 109, ColumnOf(
                    RowOf(Cell("WASH_BTN", "WASH", size: 50, fontSize: 10, width: 70), Cell("WIPER", "", width: 130)),
                    Text("WASH/WIPE CONTROLS", 11.5, white, true)));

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
        "LAMP_ANTI_ICE" => (Color.FromRgb(0x5A, 0x4A, 0x10), Color.FromRgb(0xFF, 0xD8, 0x1A)),
        "LAMP_DRA" => (Color.FromRgb(0xC8, 0xC8, 0xC8), Color.FromRgb(0xFF, 0x30, 0x30)),
        "LAMP_DS_DOORS_OPEN" or "LAMP_SM_DOORS_OPEN" or "LAMP_TPWS_BRAKE" or "LAMP_SAFETY_ISO" or "LAMP_FAULT_ACK" => (Color.FromRgb(0x6A, 0x12, 0x12), Color.FromRgb(0xFF, 0x30, 0x30)),
        "LAMP_DS_DOOR_CLOSE" or "LAMP_SM_DOOR_CLOSE" => (Color.FromRgb(0x14, 0x1E, 0x6E), Color.FromRgb(0x5A, 0x78, 0xFF)),
        "SUNFLOWER" => (Color.FromRgb(0x22, 0x22, 0x22), Color.FromRgb(0xFF, 0xD7, 0x00)),
        "LAMP_LINE" => (Color.FromRgb(0x4A, 0x3A, 0x10), Color.FromRgb(0xFF, 0xC0, 0x40)),
        "LAMP_MCB_VCB" or "LAMP_HAZARD" => (Color.FromRgb(0x55, 0x55, 0x55), Color.FromRgb(0xFF, 0xFF, 0xF0)),
        "LAMP_TPWS_FAULT" or "LAMP_SAND" or "LAMP_TSO" => (Color.FromRgb(0x55, 0x3A, 0x10), Color.FromRgb(0xFF, 0xA0, 0x20)),
        _ => (Color.FromRgb(0x44, 0x44, 0x44), Color.FromRgb(0xFF, 0xB0, 0x20))
    };

    // Resting colour of a push-button face, as on the real plates.
    private static Color ButtonColour(string name) => name switch
    {
        "CAB_LIGHT" or "WASH_BTN" => Color.FromRgb(0x1A, 0x1A, 0x1A),
        "ANTI_ICE_BTN" => Color.FromRgb(0xE8, 0xC8, 0x1A),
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
        double? redMark = null,
        double size = 150)
    {
        var sc = size / 150.0; // everything below was drawn for a 150 dial
        var centre = size / 2;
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
                var inner = centre - (major ? 15 : medium ? 11 : 8) * sc;
                canvas.Children.Add(new Line
                {
                    X1 = centre + Math.Sin(theta) * inner,
                    Y1 = centre - Math.Cos(theta) * inner,
                    X2 = centre + Math.Sin(theta) * (centre - 5 * sc),
                    Y2 = centre - Math.Cos(theta) * (centre - 5 * sc),
                    Stroke = red ? Brushes.Red : markBrush,
                    StrokeThickness = (red ? 3 : major ? 2 : 1) * Math.Sqrt(sc)
                });

                if (!major || (n > 0 && k == 0))
                    continue; // one "0" is enough where two scales meet at the bottom

                var text = new TextBlock
                {
                    Text = v.ToString("0.#"),
                    Width = 18 * sc,
                    TextAlignment = TextAlignment.Center,
                    FontSize = 9 * sc,
                    Foreground = markBrush
                };
                Canvas.SetLeft(text, centre + Math.Sin(theta) * (centre - 27 * sc) - 9 * sc);
                Canvas.SetTop(text, centre - Math.Cos(theta) * (centre - 27 * sc) - 7 * sc);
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

        var unit = new TextBlock { Text = unitText, Foreground = markBrush, FontSize = 13 * sc, FontWeight = FontWeights.Bold };
        Canvas.SetLeft(unit, centre - 14 * sc);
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
                StrokeThickness = 3 * Math.Sqrt(sc),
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
                var tag = new TextBlock { Text = label, FontSize = 9 * sc, FontWeight = FontWeights.Bold, Foreground = markBrush };
                Canvas.SetLeft(tag, offset < 0 ? pivotX - 34 * sc : pivotX + 12 * sc);
                Canvas.SetTop(tag, centre - 7);
                canvas.Children.Add(tag);
            }

            var binding = _mapper?.Outputs.FirstOrDefault(o => o.Control.Name == name);
            var showUnits = binding?.Curve is not null && !string.IsNullOrEmpty(binding.Unit);
            var readout = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xCF, 0xF7, 0x9A)), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Text = label + ": 0" };
            readouts.Children.Add(readout);

            _outputViews[name] = value =>
            {
                // The sim is read about 10 times a second; gliding to each new angle keeps the needle smooth between updates.
                rotate.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(
                    angle(Math.Clamp(value / 1000.0, 0, 1)), TimeSpan.FromMilliseconds(120))
                {
                    FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd
                });
                readout.Text = showUnits
                    ? $"{label}: {UnitDisplay.Format(binding!.Curve!.InverseEvaluate(value), binding.Unit!)}"
                    : $"{label}: {UnitDisplay.FormatPerMille(name, value)}";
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
                var check = new CheckBox { Content = "On", Foreground = Brushes.White, IsChecked = module.GetValue(def.Name) != 0 };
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
                        ? UnitDisplay.Format(binding!.Curve!.InverseEvaluate(value), binding.Unit!)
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
