using System.IO;
using Microsoft.Win32;

namespace SpeedSetControls.App;

/// <summary>Starts the app with Windows by adding or removing one value in the current user's Run key. Never throws.</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SpeedSetControls";

    /// <summary>True when the running program is the published SpeedSetControls.exe (not dotnet.exe running a build).</summary>
    public static bool CanRegister =>
        Environment.ProcessPath is { } path
        && string.Equals(Path.GetFileNameWithoutExtension(path), "SpeedSetControls", StringComparison.OrdinalIgnoreCase);

    /// <summary>Makes the Run key match <paramref name="enabled"/>. Returns false if that was not possible.</summary>
    public static bool Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key is null)
                return false;

            if (!enabled)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return true;
            }

            if (!CanRegister)
                return false;

            key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }
}
