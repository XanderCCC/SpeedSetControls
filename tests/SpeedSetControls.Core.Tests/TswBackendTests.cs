using System.Net;
using System.Net.Http;
using System.Text;
using SpeedSetControls.Core.Sim;
using SpeedSetControls.Core.Sim.Tsw;

namespace SpeedSetControls.Core.Tests;

public class TswBackendTests : IDisposable
{
    private const string Key = "secret-key-123";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "speedsetcontrols-tsw-" + Guid.NewGuid().ToString("N"));
    private readonly string _keyFile;

    public TswBackendTests()
    {
        Directory.CreateDirectory(_dir);
        _keyFile = Path.Combine(_dir, "CommAPIKey.txt");
        File.WriteAllText(_keyFile, Key + Environment.NewLine);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Stands in for the game: answers by method and path, and records every request.</summary>
    private sealed class FakeTsw : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Key)> Requests { get; } = new();
        public Func<HttpMethod, string, (HttpStatusCode Status, string Body)> Respond { get; set; } = (_, _) => (HttpStatusCode.NotFound, "");

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Handle(request);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Handle(request));

        private HttpResponseMessage Handle(HttpRequestMessage request)
        {
            var path = request.RequestUri!.PathAndQuery;
            var key = request.Headers.TryGetValues(TswBackend.KeyHeader, out var values) ? values.First() : null;
            Requests.Add((request.Method, path, key));

            var (status, body) = Respond(request.Method, path);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private const string RootReply = """
        { "Result": "Success", "NodePath": "CurrentDrivableActor", "Nodes": [ { "Name": "Throttle(Lever)" }, { "Name": "Horn" } ], "Endpoints": [] }
        """;

    private const string ThrottleReply = """
        { "Result": "Success", "Nodes": [], "Endpoints": [ { "Name": "InputValue", "Writable": true }, { "Name": "Function.GetCurrentNotchIndex", "Writable": false } ] }
        """;

    private const string HornReply = """
        { "Result": "Success", "Nodes": [], "Endpoints": [ { "Name": "InputValue", "Writable": true } ] }
        """;

    private static FakeTsw GameWithTwoControls()
    {
        var game = new FakeTsw();
        game.Respond = (method, path) => path switch
        {
            "/list/CurrentDrivableActor" => (HttpStatusCode.OK, RootReply),
            "/list/CurrentDrivableActor/Throttle(Lever)" => (HttpStatusCode.OK, ThrottleReply),
            "/list/CurrentDrivableActor/Horn" => (HttpStatusCode.OK, HornReply),
            "/get/CurrentDrivableActor/Throttle(Lever).InputValue" => (HttpStatusCode.OK, """{ "Result": "Success", "Values": { "InputValue": 0.75 } }"""),
            "/get/CurrentDrivableActor/Horn.InputValue" => (HttpStatusCode.OK, """{ "Result": "Success", "Values": { "InputValue": true } }"""),
            _ when method == HttpMethod.Patch && path.StartsWith("/set/", StringComparison.Ordinal) => (HttpStatusCode.OK, """{ "Result": "Success" }"""),
            _ => (HttpStatusCode.NotFound, ""),
        };
        return game;
    }

    private TswBackend Backend(FakeTsw game) => new(keyFile: _keyFile, handler: game);

    [Fact]
    public void Connect_walks_the_tree_and_names_each_endpoint_by_path()
    {
        var game = GameWithTwoControls();
        using var tsw = Backend(game);

        tsw.Connect();

        Assert.True(tsw.IsConnected);
        var names = tsw.Controllers.Select(c => c.Name).ToList();
        Assert.Contains("CurrentDrivableActor/Throttle(Lever).InputValue", names);
        Assert.Contains("CurrentDrivableActor/Horn.InputValue", names);
        Assert.Equal(3, names.Count);
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(game.Requests, r => Assert.Equal(Key, r.Key));
    }

    [Fact]
    public void Connect_lists_only_useful_endpoints_but_everything_on_the_AWS_node()
    {
        var game = new FakeTsw();
        game.Respond = (method, path) => path switch
        {
            "/list/CurrentDrivableActor" => (HttpStatusCode.OK, """{ "Result": "Success", "Nodes": [ { "Name": "Simulation" }, { "Name": "AWS_TPWS" }, { "Name": "Horn" } ], "Endpoints": [ { "Name": "Property.bAlwaysRelevant" } ] }"""),
            "/list/CurrentDrivableActor/AWS_TPWS" => (HttpStatusCode.OK, """{ "Result": "Success", "Nodes": [], "Endpoints": [ { "Name": "Property.AWS_SunflowerState" }, { "Name": "Function.Get_WarningIndicator" } ] }"""),
            "/list/CurrentDrivableActor/Horn" => (HttpStatusCode.OK, """{ "Result": "Success", "Nodes": [], "Endpoints": [ { "Name": "InputValue" }, { "Name": "Property.bReplicates" } ] }"""),
            _ => (HttpStatusCode.NotFound, ""),
        };
        using var tsw = Backend(game);

        tsw.Connect();

        var names = tsw.Controllers.Select(c => c.Name).ToList();
        Assert.Contains("CurrentDrivableActor.Property.bAlwaysRelevant", names);
        Assert.Contains("CurrentDrivableActor/Horn.InputValue", names);
        Assert.Contains("CurrentDrivableActor/AWS_TPWS.Property.AWS_SunflowerState", names);
        Assert.Contains("CurrentDrivableActor/AWS_TPWS.Function.Get_WarningIndicator", names);
        Assert.DoesNotContain("CurrentDrivableActor/Horn.Property.bReplicates", names);
        Assert.DoesNotContain(game.Requests, r => r.Path.Contains("Simulation", StringComparison.Ordinal));
    }

    [Fact]
    public void Read_returns_numbers_and_treats_booleans_as_0_or_1()
    {
        using var tsw = Backend(GameWithTwoControls());
        tsw.Connect();

        Assert.True(tsw.TryRead("CurrentDrivableActor/Throttle(Lever).InputValue", out var throttle));
        Assert.Equal(0.75, throttle, 6);
        Assert.True(tsw.TryRead("CurrentDrivableActor/Horn.InputValue", out var horn));
        Assert.Equal(1, horn);
        Assert.False(tsw.TryRead("CurrentDrivableActor/Nope.InputValue", out _));
    }

    [Fact]
    public void Write_sends_a_patch_with_an_invariant_culture_value()
    {
        var game = GameWithTwoControls();
        using var tsw = Backend(game);
        tsw.Connect();

        Assert.True(tsw.TryWrite("CurrentDrivableActor/Throttle(Lever).InputValue", -0.25));

        var write = game.Requests.Last();
        Assert.Equal(HttpMethod.Patch, write.Method);
        Assert.Equal("/set/CurrentDrivableActor/Throttle(Lever).InputValue?Value=-0.25", write.Path);
    }

    [Fact]
    public void A_refused_write_returns_false()
    {
        var game = GameWithTwoControls();
        using var tsw = Backend(game);
        tsw.Connect();
        game.Respond = (_, _) => (HttpStatusCode.OK, """{ "Result": "Error", "Message": "read only" }""");

        Assert.False(tsw.TryWrite("CurrentDrivableActor/Throttle(Lever).InputValue", 1));
    }

    [Fact]
    public void Nothing_works_before_connect_or_after_disconnect()
    {
        using var tsw = Backend(GameWithTwoControls());

        Assert.False(tsw.TryRead("CurrentDrivableActor/Horn.InputValue", out _));
        Assert.False(tsw.TryWrite("CurrentDrivableActor/Horn.InputValue", 1));

        tsw.Connect();
        tsw.Disconnect();

        Assert.False(tsw.IsConnected);
        Assert.Empty(tsw.Controllers);
        Assert.False(tsw.TryWrite("CurrentDrivableActor/Horn.InputValue", 1));
    }

    [Fact]
    public void Rejected_key_gives_a_readable_error()
    {
        var game = new FakeTsw { Respond = (_, _) => (HttpStatusCode.Forbidden, "") };
        using var tsw = Backend(game);

        var ex = Assert.Throws<SimBackendException>(tsw.Connect);

        Assert.Contains("key", ex.Message);
        Assert.False(tsw.IsConnected);
    }

    [Fact]
    public void No_loco_loaded_gives_a_readable_error()
    {
        var game = new FakeTsw { Respond = (_, _) => (HttpStatusCode.NotFound, "") };
        using var tsw = Backend(game);

        var ex = Assert.Throws<SimBackendException>(tsw.Connect);

        Assert.Contains("cab", ex.Message);
    }

    [Fact]
    public void Missing_key_file_explains_how_to_enable_the_api()
    {
        using var tsw = new TswBackend(keyFile: Path.Combine(_dir, "nope.txt"), handler: GameWithTwoControls());

        var ex = Assert.Throws<SimBackendException>(tsw.Connect);

        Assert.Contains("nope.txt", ex.Message);
    }

    [Fact]
    public void Connect_with_no_controls_in_the_cab_is_an_error()
    {
        var game = new FakeTsw { Respond = (_, _) => (HttpStatusCode.OK, """{ "Result": "Success", "Nodes": [], "Endpoints": [] }""") };
        using var tsw = Backend(game);

        var ex = Assert.Throws<SimBackendException>(tsw.Connect);

        Assert.Contains("no cab controls", ex.Message);
    }

    [Fact]
    public void Full_dump_reads_every_endpoint_including_ones_the_normal_walk_filters_out()
    {
        var game = new FakeTsw();
        game.Respond = (method, path) => path switch
        {
            "/list/CurrentDrivableActor" => (HttpStatusCode.OK, """{ "Nodes": [ { "Name": "Simulation" }, { "Name": "Horn" } ], "Endpoints": [] }"""),
            "/list/CurrentDrivableActor/Horn" => (HttpStatusCode.OK, """{ "Nodes": [], "Endpoints": [ { "Name": "InputValue" }, { "Name": "Lamp.State" } ] }"""),
            "/list/CurrentDrivableActor/Simulation" => (HttpStatusCode.OK, """{ "Nodes": [], "Endpoints": [ { "Name": "MR" } ] }"""),
            "/get/CurrentDrivableActor/Horn.InputValue" => (HttpStatusCode.OK, """{ "Values": { "InputValue": 1 } }"""),
            "/get/CurrentDrivableActor/Horn.Lamp.State" => (HttpStatusCode.OK, """{ "Values": { "Lamp.State": true } }"""),
            "/get/CurrentDrivableActor/Simulation.MR" => (HttpStatusCode.OK, """{ "Values": { "MR": 7.5 } }"""),
            _ => (HttpStatusCode.NotFound, ""),
        };
        using var tsw = Backend(game);
        tsw.Connect();

        var lines = tsw.DumpEverything();

        Assert.Contains("CurrentDrivableActor/Horn.InputValue = 1", lines);
        Assert.Contains("CurrentDrivableActor/Horn.Lamp.State = true", lines);
        Assert.Contains("CurrentDrivableActor/Simulation.MR = 7.5", lines);
        Assert.DoesNotContain(tsw.Controllers, c => c.Name.Contains("Simulation"));
    }

    [Fact]
    public void Full_dump_needs_a_connection()
    {
        using var tsw = Backend(new FakeTsw());
        Assert.Throws<SimBackendException>(() => tsw.DumpEverything());
    }
}
