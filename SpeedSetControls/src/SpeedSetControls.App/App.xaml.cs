using System.IO;
using System.Windows;

namespace SpeedSetControls.App;

public partial class App : Application
{
    public App()
    {
        // A WinExe has no console, so a startup crash would otherwise be silent.
        DispatcherUnhandledException += (_, e) =>
        {
            ReportCrash(e.Exception);
            e.Handled = true;
            Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(e.ExceptionObject as Exception);
    }

    private static void ReportCrash(Exception? ex)
    {
        var text = ex?.ToString() ?? "Unknown error";
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "crash.txt"), text); } catch { }
        try { MessageBox.Show(text, "Speed Set Controls failed to start"); } catch { }
    }
}
