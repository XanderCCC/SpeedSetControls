using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace SpeedSetControls.Core.Sim.Tsw;

/// <summary>
/// Train Sim World through its built-in HTTP API (start the game with the launch option <c>-HTTPAPI</c>).
/// The API is a tree: <c>list/CurrentDrivableActor</c> shows the cab controls as nodes, each with endpoints such as
/// <c>InputValue</c>. A "controller" here is the node path plus the endpoint, e.g.
/// <c>CurrentDrivableActor/Throttle(Lever).InputValue</c>; <see cref="TryRead"/> is <c>GET get/&lt;name&gt;</c> and
/// <see cref="TryWrite"/> is <c>PATCH set/&lt;name&gt;?Value=x</c>.
/// </summary>
/// <remarks>
/// Written from the published description of the API and not yet run against the game. Responses are parsed leniently
/// and the raw first reply is kept in <see cref="RawRootReply"/> so any mismatch can be diagnosed from a dump.
/// </remarks>
public sealed class TswBackend : ISimBackend, IParallelReadBackend
{
    public const string DefaultBaseUrl = "http://127.0.0.1:31270";

    /// <summary>Header carrying the key from <c>CommAPIKey.txt</c>.</summary>
    public const string KeyHeader = "DTGCommKey";

    public const string RootNode = "CurrentDrivableActor";

    private const int MaxDepth = 5;
    private const int MaxNodes = 1500;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(2);

    private readonly string _baseUrl;
    private readonly string? _keyFile;
    private readonly HttpMessageHandler? _handler;
    private readonly List<SimController> _controllers = new();
    private HttpClient? _http;

    /// <param name="baseUrl">API address. Null = <see cref="DefaultBaseUrl"/>.</param>
    /// <param name="keyFile">Full path of <c>CommAPIKey.txt</c>. Null = look in Documents\My Games\TrainSimWorld*\Saved\Config.</param>
    /// <param name="handler">For tests: replaces the real network.</param>
    public TswBackend(string? baseUrl = null, string? keyFile = null, HttpMessageHandler? handler = null)
    {
        _baseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim()).TrimEnd('/');
        _keyFile = string.IsNullOrWhiteSpace(keyFile) ? null : keyFile.Trim();
        _handler = handler;
    }

    public string Name => "TSW HTTP API";

    public bool IsConnected => _http is not null;

    public IReadOnlyList<SimController> Controllers => _controllers;

    /// <summary>The unparsed reply to <c>list/CurrentDrivableActor</c>, for diagnostics.</summary>
    public string RawRootReply { get; private set; } = string.Empty;

    /// <summary>The key file that was used, once connected.</summary>
    public string? LoadedKeyFile { get; private set; }

    public void Connect()
    {
        if (_http is not null)
            return;

        var keyFile = _keyFile ?? FindKeyFile()
            ?? throw new SimBackendException(
                "Could not find TSW's CommAPIKey.txt. Start Train Sim World with the launch option -HTTPAPI (Steam: right-click the game, " +
                "Properties, Launch Options), run it once, and the file appears under Documents\\My Games\\TrainSimWorld...\\Saved\\Config. " +
                "Or put its full path in settings.tswKeyFile in the mapping file.");

        string key;
        try
        {
            key = File.ReadAllText(keyFile).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SimBackendException($"Could not read the TSW key file '{keyFile}': {ex.Message}");
        }

        if (key.Length == 0)
            throw new SimBackendException($"The TSW key file '{keyFile}' is empty.");

        var http = _handler is null ? new HttpClient() : new HttpClient(_handler, disposeHandler: false);
        http.Timeout = RequestTimeout;
        http.DefaultRequestHeaders.Add(KeyHeader, key);

        try
        {
            RawRootReply = SendOrThrow(http, HttpMethod.Get, $"list/{RootNode}");
            var root = ParseOrThrow(RawRootReply);
            EnumerateControllers(http, root);
        }
        catch
        {
            http.Dispose();
            _controllers.Clear();
            throw;
        }

        if (_controllers.Count == 0)
        {
            http.Dispose();
            throw new SimBackendException(
                "TSW answered but reported no cab controls. Load a scenario and sit in the cab of a loco, then connect again.");
        }

        LoadedKeyFile = keyFile;
        _http = http;
    }

    public void Disconnect()
    {
        _http?.Dispose();
        _http = null;
        _controllers.Clear();
    }

    public void Dispose() => Disconnect();

    public bool TryRead(string controller, out double value)
    {
        value = 0;
        if (_http is null)
            return false;

        try
        {
            var text = Send(_http, HttpMethod.Get, $"get/{controller}", out var status);
            if (status != HttpStatusCode.OK)
                return false;

            using var doc = JsonDocument.Parse(text);
            if (!TryGetProperty(doc.RootElement, "Values", out var values) || values.ValueKind != JsonValueKind.Object)
                return false;

            var endpoint = EndpointOf(controller);
            JsonElement found = default;
            var ok = TryGetProperty(values, endpoint, out found);
            if (!ok)
            {
                foreach (var p in values.EnumerateObject())
                {
                    found = p.Value;
                    ok = true;
                    break;
                }
            }

            return ok && TryNumber(found, out value);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or ObjectDisposedException)
        {
            return false;
        }
    }

    public bool TryWrite(string controller, double value)
    {
        if (_http is null)
            return false;

        try
        {
            var text = Send(
                _http,
                HttpMethod.Patch,
                $"set/{controller}?Value={value.ToString("0.#####", CultureInfo.InvariantCulture)}",
                out var status);

            if (status != HttpStatusCode.OK)
                return false;

            try
            {
                using var doc = JsonDocument.Parse(text);
                if (TryGetProperty(doc.RootElement, "Result", out var result) && result.ValueKind == JsonValueKind.String)
                    return string.Equals(result.GetString(), "Success", StringComparison.OrdinalIgnoreCase);
            }
            catch (JsonException)
            {
                // A plain 200 with a body we don't understand still counts as accepted.
            }

            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Lists and reads every endpoint in the cab with none of the filters the normal connection uses: all endpoint kinds, the
    /// "Simulation" subtree, no depth limit and no node limit. Slow on a real cab (thousands of requests), so it is a one-off
    /// diagnostic, not part of connecting. Returns one sorted line per endpoint: <c>path.Endpoint = value</c>.
    /// </summary>
    /// <param name="progress">Called now and then with a progress line.</param>
    public IReadOnlyList<string> DumpEverything(Action<string>? progress = null)
    {
        var http = _http ?? throw new SimBackendException("Not connected to TSW.");
        var endpoints = new List<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(RootNode);
        var nodes = 0;

        while (pending.Count > 0)
        {
            var path = pending.Pop();
            if (!visited.Add(path))
                continue;

            string reply;
            HttpStatusCode status;
            try
            {
                reply = Send(http, HttpMethod.Get, $"list/{path}", out status);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                continue;
            }

            if (status != HttpStatusCode.OK)
                continue;

            try
            {
                using var doc = JsonDocument.Parse(reply);
                if (TryGetProperty(doc.RootElement, "Endpoints", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var endpoint in list.EnumerateArray())
                    {
                        if (TryGetProperty(endpoint, "Name", out var name) && name.ValueKind == JsonValueKind.String)
                        {
                            // Reading a Function endpoint calls it, so never read the ones that set or handle something.
                            var full = $"{path}.{name.GetString()}";
                            if (!RecordingNoise.IsAction(full))
                                endpoints.Add(full);
                        }
                    }
                }

                if (TryGetProperty(doc.RootElement, "Nodes", out var children) && children.ValueKind == JsonValueKind.Array)
                {
                    foreach (var child in children.EnumerateArray())
                    {
                        if (TryGetProperty(child, "Name", out var name) && name.ValueKind == JsonValueKind.String)
                            pending.Push($"{path}/{name.GetString()}");
                    }
                }
            }
            catch (JsonException)
            {
                // Skip a node whose reply is not JSON.
            }

            if (++nodes % 100 == 0)
                progress?.Invoke($"TSW full dump: listed {nodes} nodes, {endpoints.Count} endpoints so far...");
        }

        progress?.Invoke($"TSW full dump: {nodes} nodes, {endpoints.Count} endpoints; reading their values...");

        var lines = new string[endpoints.Count];
        var done = 0;
        Parallel.For(0, endpoints.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            lines[i] = $"{endpoints[i]} = {ReadRaw(http, endpoints[i])}";
            var count = Interlocked.Increment(ref done);
            if (count % 1000 == 0)
                progress?.Invoke($"TSW full dump: read {count} of {lines.Length} values...");
        });

        Array.Sort(lines, StringComparer.Ordinal);
        return lines;
    }

    private string ReadRaw(HttpClient http, string controller)
    {
        try
        {
            var text = Send(http, HttpMethod.Get, $"get/{controller}", out var status);
            if (status != HttpStatusCode.OK)
                return $"(HTTP {(int)status})";

            using var doc = JsonDocument.Parse(text);
            if (!TryGetProperty(doc.RootElement, "Values", out var values) || values.ValueKind != JsonValueKind.Object)
                return "(no value)";

            if (TryGetProperty(values, EndpointOf(controller), out var found))
                return found.GetRawText();

            foreach (var p in values.EnumerateObject())
                return p.Value.GetRawText();

            return "(no value)";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or ObjectDisposedException)
        {
            return "(unreadable)";
        }
    }

    // ─────────────── tree walk ───────────────

    // A real cab has ~11,000 endpoints, nearly all engine internals. Below the actor itself only these are listed,
    // and the physics "Simulation" subtree is not walked at all.
    private static readonly HashSet<string> KeptEndpoints = new(StringComparer.Ordinal)
    {
        "InputValue", "Function.GetCurrentOutputValue", "Function.GetCurrentInputValue", "Function.GetCurrentNotchIndex",
    };

    // Nodes that carry state worth reading in full (AWS sunflower, AWS/TPWS brake demand, acknowledged, warning; the
    // current collectors, whose supply flags should show when the shoes lose the live rail: the Line lamp).
    private static readonly HashSet<string> FullNodes = new(StringComparer.Ordinal) { "AWS_TPWS", "CurrentCollector_F", "CurrentCollector_B", "CurrentCollector_AC", "CurrentCollector_DC" };

    private static string LastSegment(string path)
    {
        var i = path.LastIndexOf('/');
        return i < 0 ? path : path[(i + 1)..];
    }

    private static readonly HashSet<string> SkippedNodes = new(StringComparer.Ordinal) { "Simulation" };

    private void EnumerateControllers(HttpClient http, JsonElement root)
    {
        _controllers.Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var nodes = 0;
        Walk(http, root, RootNode, depth: 0, seen, ref nodes);
    }

    private void Walk(HttpClient http, JsonElement node, string path, int depth, HashSet<string> seen, ref int nodes)
    {
        if (TryGetProperty(node, "Endpoints", out var endpoints) && endpoints.ValueKind == JsonValueKind.Array)
        {
            foreach (var endpoint in endpoints.EnumerateArray())
            {
                if (!TryGetProperty(endpoint, "Name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
                    continue;

                var endpointName = nameElement.GetString() ?? "";
                if (depth > 0 && !KeptEndpoints.Contains(endpointName) && !FullNodes.Contains(LastSegment(path)))
                    continue;

                var name = $"{path}.{endpointName}";
                if (seen.Add(name))
                    _controllers.Add(new SimController(name, _controllers.Count, 0, 1));
            }
        }

        if (depth >= MaxDepth
            || !TryGetProperty(node, "Nodes", out var children)
            || children.ValueKind != JsonValueKind.Array)
            return;

        foreach (var child in children.EnumerateArray())
        {
            if (nodes++ >= MaxNodes)
                return;
            if (!TryGetProperty(child, "Name", out var childName) || childName.ValueKind != JsonValueKind.String)
                continue;

            if (SkippedNodes.Contains(childName.GetString() ?? ""))
                continue;

            var childPath = $"{path}/{childName.GetString()}";
            var reply = Send(http, HttpMethod.Get, $"list/{childPath}", out var status);
            if (status != HttpStatusCode.OK)
                continue;

            try
            {
                using var doc = JsonDocument.Parse(reply);
                Walk(http, doc.RootElement, childPath, depth + 1, seen, ref nodes);
            }
            catch (JsonException)
            {
                // Skip a node whose reply is not JSON.
            }
        }
    }

    // ─────────────── helpers ───────────────

    private string SendOrThrow(HttpClient http, HttpMethod method, string relative)
    {
        string text;
        HttpStatusCode status;
        try
        {
            text = Send(http, method, relative, out status);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new SimBackendException(
                $"Could not reach TSW at {_baseUrl}. Start Train Sim World with the launch option -HTTPAPI and load a scenario. ({ex.Message})");
        }

        return status switch
        {
            HttpStatusCode.OK => text,
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => throw new SimBackendException(
                "TSW rejected the API key. The key in CommAPIKey.txt changes when the game restarts, so connect again after restarting TSW."),
            HttpStatusCode.NotFound => throw new SimBackendException(
                $"TSW says there is nothing at '{RootNode}'. Sit in the cab of a loco in a scenario, then connect again."),
            _ => throw new SimBackendException($"TSW answered {(int)status} {status}: {Shorten(text)}"),
        };
    }

    private string Send(HttpClient http, HttpMethod method, string relative, out HttpStatusCode status)
    {
        using var request = new HttpRequestMessage(method, $"{_baseUrl}/{relative}");
        using var response = http.Send(request);
        status = response.StatusCode;
        using var reader = new StreamReader(response.Content.ReadAsStream());
        return reader.ReadToEnd();
    }

    private static JsonElement ParseOrThrow(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new SimBackendException($"TSW's reply was not JSON ({ex.Message}): {Shorten(text)}");
        }
    }

    private static string? FindKeyFile()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var games = Path.Combine(documents, "My Games");
        if (!Directory.Exists(games))
            return null;

        return Directory.GetDirectories(games, "TrainSimWorld*")
            .Select(dir => Path.Combine(dir, "Saved", "Config", "CommAPIKey.txt"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string EndpointOf(string controller)
    {
        var dot = controller.LastIndexOf('.');
        return dot < 0 ? string.Empty : controller[(dot + 1)..];
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in element.EnumerateObject())
            {
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static bool TryNumber(JsonElement element, out double value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                return element.TryGetDouble(out value);
            case JsonValueKind.True:
                value = 1;
                return true;
            case JsonValueKind.False:
                value = 0;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    private static string Shorten(string text) => text.Length <= 200 ? text : text[..200] + "...";
}
