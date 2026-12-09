using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace SpeedSetControls.App;

/// <summary>
/// One icon by the clock: a speedometer badge for the desk (green = on, red = off) with a small dot in the corner for the sim
/// (green = connected, red = not). Hover for both in words. Right-click gives the same controls as the main window; double-click
/// shows the window. The icons are drawn here, so there are no image files.
/// </summary>
internal sealed class TrayStatus : IDisposable
{
    private static readonly Color Green = Color.FromArgb(46, 160, 67);
    private static readonly Color Red = Color.FromArgb(204, 59, 59);

    private readonly Forms.NotifyIcon _notify;
    private readonly Icon[] _icons = new Icon[4]; // index = (desk on ? 2 : 0) + (sim on ? 1 : 0)

    public TrayStatus(Action show, Action toggleDesk, Action toggleSim, Action exit, Func<bool> deskIsOn, Func<bool> simIsOn)
    {
        for (var i = 0; i < _icons.Length; i++)
            _icons[i] = Draw(deskOn: i >= 2, simOn: i % 2 == 1);

        var showItem = new Forms.ToolStripMenuItem("Show window");
        showItem.Click += (_, _) => show();
        var deskItem = new Forms.ToolStripMenuItem("Turn the desk on");
        deskItem.Click += (_, _) => toggleDesk();
        var simItem = new Forms.ToolStripMenuItem("Connect sim");
        simItem.Click += (_, _) => toggleSim();
        var exitItem = new Forms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => exit();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.AddRange(new Forms.ToolStripItem[] { showItem, deskItem, simItem, new Forms.ToolStripSeparator(), exitItem });
        menu.Opening += (_, _) =>
        {
            deskItem.Text = deskIsOn() ? "Turn the desk off" : "Turn the desk on";
            simItem.Text = simIsOn() ? "Disconnect sim" : "Connect sim";
        };

        _notify = new Forms.NotifyIcon { Icon = _icons[0], Text = "Speed Set Controls", ContextMenuStrip = menu, Visible = true };
        _notify.DoubleClick += (_, _) => show();
    }

    /// <summary>Shows the current state. The tooltip is cut to the 63 characters Windows allows.</summary>
    public void Update(bool deskOn, bool simOn, string deskText, string simText)
    {
        _notify.Icon = _icons[(deskOn ? 2 : 0) + (simOn ? 1 : 0)];
        var text = deskText + "\n" + simText;
        _notify.Text = text.Length <= 63 ? text : text[..60] + "...";
    }

    public void Dispose()
    {
        _notify.Visible = false;
        _notify.Dispose();
        foreach (var icon in _icons)
            icon.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    // A round badge (colour = desk) with a white speedometer, and a ringed dot in the corner (colour = sim).
    private static Icon Draw(bool deskOn, bool simOn)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var fill = new SolidBrush(deskOn ? Green : Red))
                g.FillEllipse(fill, 1, 1, 30, 30);

            using (var pen = new Pen(Color.White, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(pen, 5, 6, 20, 20, 180, 180); // the dial
                g.DrawLine(pen, 15, 17, 21, 10);         // the needle
            }

            using (var ring = new SolidBrush(Color.White))
                g.FillEllipse(ring, 15, 15, 17, 17);
            using (var dot = new SolidBrush(simOn ? Green : Red))
                g.FillEllipse(dot, 18, 18, 11, 11);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }
}
