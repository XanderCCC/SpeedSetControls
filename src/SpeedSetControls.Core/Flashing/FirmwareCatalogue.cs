using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace SpeedSetControls.Core.Flashing;

/// <summary>One firmware file attached to a GitHub release.</summary>
public sealed record FirmwareAsset(string Release, DateTimeOffset? Published, bool PreRelease, string FileName, long Size, string Url)
{
    /// <summary>"LEFT", "CENTRE", "RIGHT", "PBC", or null if the file name doesn't say.</summary>
    public string? Panel => FlashChecks.PanelInName(FileName);

    public bool IsBench => FlashChecks.IsBenchName(FileName);

    /// <summary>
    /// For a bench build, the code name after "bench" in the file name ("LEFT-0.3.1-bench-pot.hex" gives "pot"), or just "bench".
    /// </summary>
    public string Codename
    {
        get
        {
            var parts = Path.GetFileNameWithoutExtension(FileName).Split('-', '_', ' ');
            var i = Array.FindIndex(parts, x => x.Equals("bench", StringComparison.OrdinalIgnoreCase));
            var rest = i < 0 ? Array.Empty<string>() : parts.Skip(i + 1).Where(x => x.Length > 0).ToArray();
            return rest.Length == 0 ? "bench" : string.Join(' ', rest);
        }
    }
}

/// <summary>
/// Lists and downloads firmware .hex files from the project's GitHub releases. Only github.com over HTTPS is used, only
/// .hex files are kept, and files go in a folder per release so names never clash.
/// </summary>
public sealed class FirmwareCatalogue
{
    public const string DefaultRepo = "XanderCCC/SpeedSetControls";

    private readonly HttpClient _http;
    private readonly string _repo;

    public FirmwareCatalogue(HttpClient http, string repo = DefaultRepo)
    {
        _http = http;
        _repo = repo;
    }

    public static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SpeedSetControls");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public async Task<IReadOnlyList<FirmwareAsset>> ListAsync(CancellationToken ct = default)
    {
        var json = await _http.GetStringAsync($"https://api.github.com/repos/{_repo}/releases?per_page=10", ct);
        return ParseReleases(json);
    }

    /// <summary>Hex files from the releases JSON, newest release first, drafts ignored. Throws <see cref="JsonException"/> on bad JSON.</summary>
    public static IReadOnlyList<FirmwareAsset> ParseReleases(string json)
    {
        var result = new List<FirmwareAsset>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (Bool(release, "draft") || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                continue;

            var tag = Text(release, "tag_name") ?? Text(release, "name") ?? "?";
            DateTimeOffset? published = DateTimeOffset.TryParse(Text(release, "published_at"), out var d) ? d : null;
            var pre = Bool(release, "prerelease");

            foreach (var asset in assets.EnumerateArray())
            {
                var name = Text(asset, "name");
                var url = Text(asset, "browser_download_url");
                if (name is null || url is null || !IsSafeHexName(name) || !IsAllowedUrl(url))
                    continue;

                var size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                result.Add(new FirmwareAsset(tag, published, pre, name, size, url));
            }
        }

        return result
            .OrderByDescending(a => a.Published ?? DateTimeOffset.MinValue)
            .ThenBy(a => a.Panel ?? "~", StringComparer.Ordinal)
            .ThenBy(a => a.IsBench)
            .ThenBy(a => a.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>A plain file name ending in .hex, nothing that could climb out of the folder.</summary>
    public static bool IsSafeHexName(string name) =>
        name.EndsWith(".hex", StringComparison.OrdinalIgnoreCase)
        && name.IndexOfAny(new[] { '/', '\\', ':', '\0' }) < 0
        && !name.Contains("..", StringComparison.Ordinal)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public static bool IsAllowedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>Where an asset lives (or will live) under the firmware folder.</summary>
    public static string LocalPath(string folder, FirmwareAsset asset) =>
        Path.Combine(folder, SafeFolderName(asset.Release), asset.FileName);

    public static bool IsDownloaded(string folder, FirmwareAsset asset) => File.Exists(LocalPath(folder, asset));

    /// <summary>Downloads the file (unless already there) and returns its path. Checks it looks like an Intel hex file.</summary>
    public async Task<string> DownloadAsync(FirmwareAsset asset, string folder, CancellationToken ct = default)
    {
        if (!IsSafeHexName(asset.FileName) || !IsAllowedUrl(asset.Url))
            throw new InvalidOperationException("That firmware file is not from github.com or has an odd name.");

        var path = LocalPath(folder, asset);
        if (File.Exists(path))
            return path;

        var bytes = await _http.GetByteArrayAsync(asset.Url, ct);
        if (asset.Size > 0 && bytes.Length != asset.Size)
            throw new IOException($"The download was {bytes.Length} bytes but GitHub says {asset.Size}. Try again.");
        if (!LooksLikeIntelHex(bytes))
            throw new IOException("The download is not a firmware .hex file.");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        await File.WriteAllBytesAsync(temp, bytes, ct);
        File.Move(temp, path, true);
        return path;
    }

    public static bool LooksLikeIntelHex(byte[] bytes) =>
        bytes.Length > 10 && bytes[0] == (byte)':' && bytes.Take(64).All(b => b == (byte)'\r' || b == (byte)'\n' || (b >= 0x20 && b < 0x7f));

    private static string SafeFolderName(string tag) =>
        string.Concat(tag.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '.' && tag.StartsWith('.') ? '_' : c));

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
