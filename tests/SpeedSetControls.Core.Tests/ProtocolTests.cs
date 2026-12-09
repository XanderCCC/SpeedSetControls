using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Tests;

public class ProtocolTests
{
    public static IEnumerable<object[]> ModuleMessages() => new[]
    {
        new object[] { new IdentityMessage(ModuleId.Left, "0.1.0", 1) },
        new object[] { new IdentityMessage(ModuleId.Centre, "1.2.3-beta", 1) },
        new object[] { new IdentityMessage(ModuleId.Right, "0.1.0", 1) },
        new object[] { new InputMessage("MASTER_KEY", 1) },
        new object[] { new InputMessage("HANDLE", 1023) },
        new object[] { new InputMessage("REVERSER", 0) },
        new object[] { new PongMessage() },
        new object[] { new ErrorMessage("UNKNOWN_CONTROL", "FOO_BAR") },
        new object[] { new ErrorMessage("BAD_CMD", "") },
        new object[] { new LogMessage("homing gauge 2 of 4") },
        new object[] { new LogMessage("") },
    };

    public static IEnumerable<object[]> HostMessages() => new[]
    {
        new object[] { new WhoCommand() },
        new object[] { new SyncCommand() },
        new object[] { new PingCommand() },
        new object[] { new AllOffCommand() },
        new object[] { new HomeCommand() },
        new object[] { new LedCommand("LAMP_LINE", 0) },
        new object[] { new LedCommand("LAMP_LINE", 255) },
        new object[] { new GaugeCommand("GAUGE_SPEEDO", 0) },
        new object[] { new GaugeCommand("GAUGE_SPEEDO", 1000) },
    };

    [Theory]
    [MemberData(nameof(ModuleMessages))]
    public void Module_messages_round_trip(Message message)
    {
        var line = ProtocolFormatter.Format(message);
        var result = ProtocolParser.ParseModuleLine(line);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(message, result.Message);
    }

    [Theory]
    [MemberData(nameof(HostMessages))]
    public void Host_messages_round_trip(Message message)
    {
        var line = ProtocolFormatter.Format(message);
        var result = ProtocolParser.ParseHostLine(line);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(message, result.Message);
    }

    [Fact]
    public void Format_produces_documented_wire_text()
    {
        Assert.Equal("ID LEFT 0.1.0 1", ProtocolFormatter.Format(new IdentityMessage(ModuleId.Left, "0.1.0", 1)));
        Assert.Equal("I MASTER_KEY 1", ProtocolFormatter.Format(new InputMessage("MASTER_KEY", 1)));
        Assert.Equal("L LAMP_LINE 255", ProtocolFormatter.Format(new LedCommand("LAMP_LINE", 255)));
        Assert.Equal("G GAUGE_MR 750", ProtocolFormatter.Format(new GaugeCommand("GAUGE_MR", 750)));
        Assert.Equal("PING\n", ProtocolFormatter.FormatLine(new PingCommand()));
    }

    [Theory]
    [InlineData("I MASTER_KEY 1\r")]
    [InlineData("  I   MASTER_KEY    1  ")]
    public void Parser_tolerates_whitespace_and_carriage_return(string line)
    {
        var result = ProtocolParser.ParseModuleLine(line);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new InputMessage("MASTER_KEY", 1), result.Message);
    }

    [Fact]
    public void Parser_accepts_negative_values_on_inputs()
    {
        var result = ProtocolParser.ParseModuleLine("I HANDLE -1");

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new InputMessage("HANDLE", -1), result.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r")]
    [InlineData("# a comment")]
    public void Blank_lines_and_comments_are_ignored(string? line)
    {
        var module = ProtocolParser.ParseModuleLine(line);
        var host = ProtocolParser.ParseHostLine(line);

        Assert.True(module.IsIgnored);
        Assert.True(host.IsIgnored);
        Assert.False(module.IsOk);
        Assert.Null(module.Error);
    }

    [Theory]
    [InlineData("ID LEFT 0.1.0")]            // missing protocol
    [InlineData("ID MIDDLE 0.1.0 1")]        // unknown module
    [InlineData("ID left 0.1.0 1")]          // wire names are upper-case
    [InlineData("ID LEFT 0.1.0 one")]        // protocol not a number
    [InlineData("I MASTER_KEY")]             // missing value
    [InlineData("I master_key 1")]           // lower-case name
    [InlineData("I MASTER_KEY x")]           // value not a number
    [InlineData("I MASTER_KEY 1 2")]         // too many args
    [InlineData("PONG now")]                 // PONG takes no args
    [InlineData("ERR")]                      // no code
    [InlineData("ERR bad-code")]             // illegal code characters
    [InlineData("FOO")]                      // unknown verb
    [InlineData("WHO")]                      // host verb is not a module message
    public void Malformed_module_lines_are_rejected(string line)
    {
        var result = ProtocolParser.ParseModuleLine(line);

        Assert.False(result.IsOk);
        Assert.False(result.IsIgnored);
        Assert.False(string.IsNullOrEmpty(result.Error));
    }

    [Theory]
    [InlineData("L LAMP_LINE 256")]        // above LED range
    [InlineData("L LAMP_LINE -1")]         // below LED range
    [InlineData("G GAUGE_MR 1001")]          // above gauge range
    [InlineData("G GAUGE_MR")]               // missing value
    [InlineData("G GAUGE_MR abc")]           // not a number
    [InlineData("G gauge_mr 5")]             // lower-case name
    [InlineData("WHO now")]                  // WHO takes no args
    [InlineData("who")]                      // verbs are case-sensitive
    [InlineData("PONG")]                     // module verb is not a host command
    public void Malformed_host_lines_are_rejected(string line)
    {
        var result = ProtocolParser.ParseHostLine(line);

        Assert.False(result.IsOk);
        Assert.False(result.IsIgnored);
        Assert.False(string.IsNullOrEmpty(result.Error));
    }

    [Fact]
    public void Overlong_lines_are_rejected()
    {
        var line = "LOG " + new string('x', ProtocolConstants.MaxLineLength);

        var result = ProtocolParser.ParseModuleLine(line);

        Assert.False(result.IsOk);
        Assert.Contains("too long", result.Error);
    }

    [Fact]
    public void Log_text_keeps_internal_spacing_words()
    {
        var result = ProtocolParser.ParseModuleLine("LOG gauge 3 homed ok");

        Assert.Equal(new LogMessage("gauge 3 homed ok"), result.Message);
    }

    [Fact]
    public void Error_detail_is_everything_after_the_code()
    {
        var result = ProtocolParser.ParseModuleLine("ERR RANGE GAUGE_MR 5000 too big");

        Assert.Equal(new ErrorMessage("RANGE", "GAUGE_MR 5000 too big"), result.Message);
    }

    [Fact]
    public void Formatter_keeps_free_text_on_one_line()
    {
        var line = ProtocolFormatter.Format(new LogMessage("two\r\nlines"));

        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
    }

    [Theory]
    [InlineData("LEFT", ModuleId.Left)]
    [InlineData("CENTRE", ModuleId.Centre)]
    [InlineData("RIGHT", ModuleId.Right)]
    [InlineData("PBC", ModuleId.Pbc)]
    public void Module_wire_names_round_trip(string wire, ModuleId id)
    {
        Assert.True(ModuleIdExtensions.TryParseWire(wire, out var parsed));
        Assert.Equal(id, parsed);
        Assert.Equal(wire, id.ToWire());
    }

    [Theory]
    [InlineData("MASTER_KEY", true)]
    [InlineData("LAMP_TPWS_BRAKE", true)]
    [InlineData("A", true)]
    [InlineData("", false)]
    [InlineData("lower", false)]
    [InlineData("HAS SPACE", false)]
    [InlineData("HAS-DASH", false)]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXY", false)] // 25 chars
    public void Name_validation(string name, bool expected)
    {
        Assert.Equal(expected, ProtocolParser.IsValidName(name));
    }
}
