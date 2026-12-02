using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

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

        // Give every window the logo as its icon. Done in code and guarded, so a bad image can never stop the app starting.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window window && window.Icon is null && LoadLogo() is { } logo)
                window.Icon = logo;
        }));
    }

    private static BitmapImage? _logo;
    private static bool _logoTried;

    private static BitmapImage? LoadLogo()
    {
        if (_logoTried)
            return _logo;
        _logoTried = true;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri("pack://application:,,,/Assets/logo.png", UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            _logo = image;
        }
        catch
        {
            _logo = null;
        }

        return _logo;
    }

    private static void ReportCrash(Exception? ex)
    {
        var text = ex?.ToString() ?? "Unknown error";
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "crash.txt"), text); } catch { }
        try { MessageBox.Show(text, "Speed Set Controls failed to start"); } catch { }
    }
}
