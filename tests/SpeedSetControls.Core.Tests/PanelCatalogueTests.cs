using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Tests;

public class PanelCatalogueTests
{
    private static readonly PanelCatalogue Catalogue = PanelCatalogue.LoadDefault();

    [Fact]
    public void Default_catalogue_loads_with_unique_valid_names()
    {
        Assert.NotEmpty(Catalogue.Controls);
        Assert.Equal(Catalogue.Controls.Count, Catalogue.Controls.Select(c => c.Name).Distinct().Count());
        Assert.All(Catalogue.Controls, c => Assert.True(ProtocolParser.IsValidName(c.Name), c.Name));
    }

    [Fact]
    public void Every_module_has_controls()
    {
        foreach (var module in Enum.GetValues<ModuleId>())
            Assert.NotEmpty(Catalogue.ForModule(module));
    }

    [Fact]
    public void Handle_notches_are_printed_markings_so_there_are_no_notch_leds()
    {
        Assert.DoesNotContain(Catalogue.Controls, c => c.Name.Contains("NOTCH", StringComparison.Ordinal));
    }

    [Fact]
    public void Centre_panel_has_three_gauges()
    {
        var gauges = Catalogue.ForModule(ModuleId.Centre).Where(c => c.Kind == ControlKind.Gauge).ToList();

        Assert.Equal(3, gauges.Count);
        Assert.All(gauges, g =>
        {
            Assert.Equal(ProtocolConstants.GaugeMin, g.Min);
            Assert.Equal(ProtocolConstants.GaugeMax, g.Max);
            Assert.True(g.IsOutput);
        });
    }

    [Fact]
    public void Handle_is_a_ten_bit_analogue_input()
    {
        var handle = Catalogue.Find("HANDLE");

        Assert.NotNull(handle);
        Assert.Equal(ModuleId.Left, handle!.Module);
        Assert.Equal(ControlKind.Analog, handle.Kind);
        Assert.Equal(0, handle.Min);
        Assert.Equal(1023, handle.Max);
        Assert.True(handle.IsInput);
    }

    [Fact]
    public void Reverser_range_comes_from_its_position_labels()
    {
        var reverser = Catalogue.Find("REVERSER");

        Assert.NotNull(reverser);
        Assert.Equal(new[] { "OFF", "F", "N", "R" }, reverser!.Positions!.ToArray());
        Assert.Equal(0, reverser.Min);
        Assert.Equal(3, reverser.Max);
    }

    [Fact]
    public void Find_returns_null_for_unknown_names()
    {
        Assert.Null(Catalogue.Find("NOPE"));
        Assert.False(Catalogue.Contains("NOPE"));
    }

    [Fact]
    public void Duplicate_names_are_rejected()
    {
        const string json = """
            { "controls": [
              { "module": "LEFT",  "name": "X", "kind": "Button" },
              { "module": "RIGHT", "name": "X", "kind": "Button" } ] }
            """;

        var ex = Assert.Throws<InvalidDataException>(() => PanelCatalogue.FromJson(json));
        Assert.Contains("duplicate", ex.Message);
    }

    [Theory]
    [InlineData("""{ "controls": [ { "module": "MIDDLE", "name": "X", "kind": "Button" } ] }""")]
    [InlineData("""{ "controls": [ { "module": "LEFT", "name": "x", "kind": "Button" } ] }""")]
    [InlineData("""{ "controls": [ { "module": "LEFT", "name": "X", "kind": "Dial" } ] }""")]
    [InlineData("""{ "controls": [ { "module": "LEFT", "name": "X", "kind": "Selector" } ] }""")]
    [InlineData("""{ "controls": [ { "module": "LEFT", "name": "X", "kind": "Selector", "positions": ["A","B"], "max": 5 } ] }""")]
    [InlineData("""{ "controls": [] }""")]
    [InlineData("not json")]
    public void Invalid_catalogues_are_rejected(string json)
    {
        Assert.Throws<InvalidDataException>(() => PanelCatalogue.FromJson(json));
    }
}
