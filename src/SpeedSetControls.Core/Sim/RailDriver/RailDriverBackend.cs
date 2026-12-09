namespace SpeedSetControls.Core.Sim.RailDriver;

/// <summary>
/// Train Simulator Classic through raildriver64.dll.
/// Connect: load the DLL, SetRailDriverConnected(true), read the controller list once and remember each
/// name's id (its index in the list). After that, reads and writes are by name.
/// </summary>
public sealed class RailDriverBackend : ISimBackend
{
    public const string DllFileName = "raildriver64.dll";

    /// <summary>GetControllerValue type argument: current value.</summary>
    public const int ValueCurrent = 0;

    /// <summary>GetControllerValue type argument: minimum.</summary>
    public const int ValueMin = 1;

    /// <summary>GetControllerValue type argument: maximum.</summary>
    public const int ValueMax = 2;

    private const int ConnectAttempts = 10;
    private static readonly TimeSpan ConnectRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly string? _configuredDllPath;
    private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
    private List<SimController> _controllers = new();
    private RailDriverNative? _native;

    /// <param name="dllPath">Full path to raildriver64.dll, or its folder. Null = search the usual places.</param>
    public RailDriverBackend(string? dllPath = null)
    {
        _configuredDllPath = dllPath;
    }

    public string Name => "RailDriver";

    public bool IsConnected => _native is not null;

    public IReadOnlyList<SimController> Controllers => _controllers;

    /// <summary>Path of the DLL that was loaded, once connected.</summary>
    public string? LoadedDllPath { get; private set; }

    /// <summary>The unparsed string returned by GetControllerList, for diagnostics.</summary>
    public string RawControllerList { get; private set; } = string.Empty;

    public void Connect()
    {
        if (_native is not null)
            return;

        var path = ResolveDllPath(_configuredDllPath);
        var native = RailDriverNative.Load(path);

        try
        {
            native.SetRailDriverConnected(true);

            // The list can be empty for a moment after connecting, and stays empty until a loco is loaded.
            List<string> names = new();
            for (var attempt = 0; attempt < ConnectAttempts; attempt++)
            {
                RawControllerList = native.GetControllerList();
                names = ParseControllerList(RawControllerList).ToList();
                if (names.Count > 0)
                    break;
                Thread.Sleep(ConnectRetryDelay);
            }

            if (names.Count == 0)
                throw new SimBackendException(
                    "RailDriver connected but reported no controllers. Start Train Simulator Classic and load a loco (Armstrong Powerhouse Class 375) in a scenario or free roam, then connect again.");

            _native = native;
            LoadedDllPath = path;
            LoadControllers(names);
        }
        catch
        {
            _native = null;
            LoadedDllPath = null;
            try { native.SetRailDriverConnected(false); } catch { /* best effort */ }
            native.Dispose();
            throw;
        }
    }

    /// <summary>Re-reads the controller list (it changes when the loco changes). Names keep working; ids are rebuilt.</summary>
    public void RefreshControllers()
    {
        if (_native is null)
            return;

        RawControllerList = _native.GetControllerList();
        LoadControllers(ParseControllerList(RawControllerList).ToList());
    }

    public void Disconnect()
    {
        var native = _native;
        _native = null;
        LoadedDllPath = null;
        _ids.Clear();
        _controllers = new List<SimController>();

        if (native is null)
            return;

        try { native.SetRailDriverConnected(false); } catch { /* best effort */ }
        native.Dispose();
    }

    public bool TryRead(string controller, out double value)
    {
        value = 0;
        if (_native is null || !_ids.TryGetValue(controller, out var id))
            return false;

        value = _native.GetControllerValue(id, ValueCurrent);
        return true;
    }

    public bool TryWrite(string controller, double value)
    {
        if (_native is null || !_ids.TryGetValue(controller, out var id))
            return false;

        _native.SetControllerValue(id, (float)value);
        return true;
    }

    /// <summary>
    /// False when the game has closed or its loco has changed: the controller list comes back empty or different.
    /// (Reads alone never fail in RailDriver, they just return the last values.)
    /// </summary>
    public bool StillAvailable()
    {
        if (_native is null)
            return false;

        try
        {
            var names = ParseControllerList(_native.GetControllerList());
            return names.Count > 0 && string.Equals(string.Join("::", names), string.Join("::", ParseControllerList(RawControllerList)), StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose() => Disconnect();

    /// <summary>
    /// Splits the DLL's controller list. Names are separated by "::" and a controller's id is its index.
    /// Empty names in the middle are kept so ids stay aligned; only trailing empties are dropped.
    /// </summary>
    public static IReadOnlyList<string> ParseControllerList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return Array.Empty<string>();

        var names = raw.Split("::").Select(part => part.Trim()).ToList();
        while (names.Count > 0 && names[^1].Length == 0)
            names.RemoveAt(names.Count - 1);

        return names;
    }

    /// <summary>
    /// Name → id. Some locos list a name twice (the Class 375 has HandBrake twice); the first one wins.
    /// </summary>
    public static Dictionary<string, int> BuildIdMap(IReadOnlyList<string> names)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var id = 0; id < names.Count; id++)
        {
            if (names[id].Length > 0)
                map.TryAdd(names[id], id);
        }

        return map;
    }

    private void LoadControllers(IReadOnlyList<string> names)
    {
        var native = _native!;
        var ids = BuildIdMap(names);

        var controllers = new List<SimController>(ids.Count);
        foreach (var (name, id) in ids.OrderBy(pair => pair.Value))
        {
            controllers.Add(new SimController(
                name,
                id,
                native.GetControllerValue(id, ValueMin),
                native.GetControllerValue(id, ValueMax)));
        }

        _ids.Clear();
        foreach (var (name, id) in ids)
            _ids[name] = id;

        _controllers = controllers;
    }

    private static string ResolveDllPath(string? configured)
    {
        var tried = new List<string>();
        foreach (var candidate in Candidates(configured))
        {
            tried.Add(candidate);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new SimBackendException(
            $"{DllFileName} not found. Looked in:\n  " + string.Join("\n  ", tried) +
            "\nSet \"railDriverDllPath\" in sim-mapping.json to the file (it is in the game's RailWorks\\plugins folder).");
    }

    private static IEnumerable<string> Candidates(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
            yield return FileOrFolder(configured);

        var fromEnvironment = Environment.GetEnvironmentVariable("CABDESK_RAILDRIVER_DLL");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            yield return FileOrFolder(fromEnvironment);

        yield return Path.Combine(AppContext.BaseDirectory, DllFileName);

        foreach (var programFiles in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                 })
        {
            if (!string.IsNullOrEmpty(programFiles))
                yield return Path.Combine(programFiles, "Steam", "steamapps", "common", "RailWorks", "plugins", DllFileName);
        }
    }

    private static string FileOrFolder(string value)
    {
        var expanded = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
        return Directory.Exists(expanded) ? Path.Combine(expanded, DllFileName) : expanded;
    }
}
