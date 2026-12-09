using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace SpeedSetControls.App;

/// <summary>
/// Two icons by the clock: a speedometer for the desk (the panels) and a socket-and-plug for the sim. Green = on or connected,
/// red = off or not connected. Right-click gives the same controls as the main window; double-click shows the window.
/// The icons are drawn here, so there are no image files.
/// </summary>
internal sealed class TrayStatus : IDisposable
{
    private static readonly Color Green = Color.FromArgb(46, 160, 67);
    private static readonly Color Red = Color.FromArgb(204, 59, 59);

    private readonly Forms.NotifyIcon _desk;
    private readonly Forms.NotifyIcon _sim;
    private readonly Icon _deskOn;
    private readonly Icon _deskOff;
    private readonly Icon _simOn;
    private readonly Icon _simOff;

    public TrayStatus(Action show, Action toggleDesk, Action toggleSim, Action exit, Func<bool> deskIsOn, Func<bool> simIsOn)
    {
        _deskOn = Draw(true, Green);
        _deskOff = Draw(true, Red);
        _simOn = Draw(false, Green);
        _simOff = Draw(false, Red);

        _desk = Create(_deskOff, "Desk", show, toggleDesk, toggleSim, exit, deskIsOn, simIsOn);
        _sim = Create(_simOff, "Sim", show, toggleDesk, toggleSim, exit, deskIsOn, simIsOn);
    }

    /// <summary>Shows the current state. The tooltip texts are cut to the 63 characters Windows allows.</summary>
    public void Update(bool deskOn, bool simOn, string deskText, string simText)
    {
        _desk.Icon = deskOn ? _deskOn : _deskOff;
        _desk.Text = Cut(deskText);
        _sim.Icon = simOn ? _simOn : _simOff;
        _sim.Text = Cut(simText);
    }

    public void Dispose()
    {
        _desk.Visible = false;
        _sim.Visible = false;
        _desk.Dispose();
        _sim.Dispose();
        _deskOn.Dispose();
        _deskOff.Dispose();
        _simOn.Dispose();
        _simOff.Dispose();
    }

    private static string Cut(string text) => text.Length <= 63 ? text : text[..60] + "...";

    private static Forms.NotifyIcon Create(Icon icon, string text, Action show, Action toggleDesk, Action toggleSim, Action exit,
        Func<bool> deskIsOn, Func<bool> simIsOn)
    {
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

        var notify = new Forms.NotifyIcon { Icon = icon, Text = text, ContextMenuStrip = menu, Visible = true };
        notify.DoubleClick += (_, _) => show();
        return notify;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    // A round badge with a white speedometer (desk) or socket-and-plug (sim) on it.
    private static Icon Draw(bool speedometer, Color background)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var fill = new SolidBrush(background))
                g.FillEllipse(fill, 1, 1, 30, 30);

            using var pen = new Pen(Color.White, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var brush = new SolidBrush(Color.White);
            if (speedometer)
            {
                g.DrawArc(pen, 6, 8, 20, 20, 180, 180); // the dial
                g.DrawLine(pen, 16, 19, 22, 12);         // the needle
            }
            else
            {
                g.FillRectangle(brush, 10, 12, 12, 8);   // the plug body
                g.DrawLine(pen, 13, 6, 13, 12);          // the pins
                g.DrawLine(pen, 19, 6, 19, 12);
                g.DrawLine(pen, 16, 20, 16, 26);         // the cord
            }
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
