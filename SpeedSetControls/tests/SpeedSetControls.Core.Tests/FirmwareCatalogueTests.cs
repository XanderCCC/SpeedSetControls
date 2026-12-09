using System.Net;
using System.Net.Http;
using SpeedSetControls.Core.Flashing;

namespace SpeedSetControls.Core.Tests;

public class FirmwareCatalogueTests
{
    private const string Json = """
    [
      { "tag_name": "fw-0.3.1", "published_at": "2026-12-09T10:00:00Z", "prerelease": false, "draft": false,
        "assets": [
          { "name": "RIGHT-0.3.1.hex", "size": 100, "browser_download_url": "https://github.com/o/r/releases/download/fw-0.3.1/RIGHT-0.3.1.hex" },
          { "name": "LEFT-0.3.1.hex", "size": 100, "browser_download_url": "https://github.com/o/r/releases/download/fw-0.3.1/LEFT-0.3.1.hex" },
          { "name": "LEFT-0.3.1-bench.hex", "size": 90, "browser_download_url": "https://github.com/o/r/releases/download/fw-0.3.1/LEFT-0.3.1-bench.hex" },
          { "name": "notes.txt", "size": 5, "browser_download_url": "https://github.com/o/r/releases/download/fw-0.3.1/notes.txt" },
          { "name": "evil.hex", "size": 5, "browser_download_url": "https://evil.example.com/evil.hex" },
          { "name": "..\\x.hex", "size": 5, "browser_download_url": "https://github.com/o/r/releases/download/x.hex" }
        ] },
      { "tag_name": "fw-0.3.0", "published_at": "2026-12-01T10:00:00Z", "prerelease": true, "draft": false,
        "assets": [ { "name": "CENTRE-0.3.0.hex", "size": 100, "browser_download_url": "https://github.com/o/r/releases/download/fw-0.3.0/CENTRE-0.3.0.hex" } ] },
      { "tag_name": "fw-draft", "draft": true, "assets": [ { "name": "LEFT-9.hex", "size": 1, "browser_download_url": "https://github.com/o/r/a.hex" } ] }
    ]
    """;

    [Theory]
    [InlineData("LEFT-0.3.1-bench.hex", "bench")]
    [InlineData("LEFT-0.3.1-bench-pot.hex", "pot")]
    [InlineData("CENTRE_0.3.1_BENCH_gauges_sweep.hex", "gauges sweep")]
    public void Bench_builds_get_a_codename(string file, string codename)
    {
        var asset = new FirmwareAsset("fw", null, false, file, 1, "https://github.com/o/r/a.hex");
        Assert.True(asset.IsBench);
        Assert.Equal(codename, asset.Codename);
    }

    private sealed class StubHandler(byte[] body) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    [Fact]
    public void Parser_keeps_only_safe_github_hex_files_newest_first_and_skips_drafts()
    {
        var list = FirmwareCatalogue.ParseReleases(Json);

        Assert.Equal(new[] { "LEFT-0.3.1.hex", "LEFT-0.3.1-bench.hex", "RIGHT-0.3.1.hex", "CENTRE-0.3.0.hex" }, list.Select(a => a.FileName));
        Assert.True(list[1].IsBench);
        Assert.Equal("LEFT", list[0].Panel);
        Assert.True(list[3].PreRelease);
    }

    [Fact]
    public async Task Download_saves_a_checked_hex_file_once()
    {
        var folder = Path.Combine(Path.GetTempPath(), "fw-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var body = System.Text.Encoding.ASCII.GetBytes(":100000000C945C000C946E000C946E000C946E00CA\r\n:00000001FF\r\n");
            var handler = new StubHandler(body);
            var catalogue = new FirmwareCatalogue(new HttpClient(handler));
            var asset = new FirmwareAsset("fw-1", null, false, "LEFT-1.hex", body.Length, "https://github.com/o/r/releases/download/fw-1/LEFT-1.hex");

            Assert.False(FirmwareCatalogue.IsDownloaded(folder, asset));
            var path = await catalogue.DownloadAsync(asset, folder);
            await catalogue.DownloadAsync(asset, folder);

            Assert.True(File.Exists(path));
            Assert.True(FirmwareCatalogue.IsDownloaded(folder, asset));
            Assert.Equal(1, handler.Calls);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task Download_rejects_wrong_size_non_hex_and_foreign_urls()
    {
        var folder = Path.Combine(Path.GetTempPath(), "fw-test-" + Guid.NewGuid().ToString("N"));
        var junk = System.Text.Encoding.ASCII.GetBytes("<html>not firmware at all</html>");
        var catalogue = new FirmwareCatalogue(new HttpClient(new StubHandler(junk)));

        var notHex = new FirmwareAsset("fw-1", null, false, "LEFT-1.hex", junk.Length, "https://github.com/o/r/a/LEFT-1.hex");
        await Assert.ThrowsAsync<IOException>(() => catalogue.DownloadAsync(notHex, folder));

        var wrongSize = notHex with { Size = 5 };
        await Assert.ThrowsAsync<IOException>(() => catalogue.DownloadAsync(wrongSize, folder));

        var foreign = notHex with { Url = "https://evil.example.com/LEFT-1.hex" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalogue.DownloadAsync(foreign, folder));
        Assert.False(Directory.Exists(folder));
    }
}
