using SpeedSetControls.Core.Sim;

namespace SpeedSetControls.Core.Tests;

public class RecordingNoiseTests
{
    [Theory]
    [InlineData("CurrentDrivableActor.Function.HUD_GetTime")]
    [InlineData("CurrentDrivableActor/Clock.Function.GetCurrentOutputValue")]
    [InlineData("TimeOfDay")]
    [InlineData("AUD_VCB")]
    [InlineData("MySpeedometerMPH")]
    public void Self_moving_controllers_are_left_out_of_recordings(string name) =>
        Assert.True(RecordingNoise.IsNoise(name));

    [Theory]
    [InlineData("MyHorn")]
    [InlineData("CurrentDrivableActor/Horn.InputValue")]
    [InlineData("CurrentDrivableActor/DoorClose_L.InputValue")]
    [InlineData("CurrentDrivableActor/AWS_Isolation.InputValue")]
    [InlineData("CurrentDrivableActor/TPWS_TemporaryIsolation.InputValue")]
    public void Operated_controllers_are_kept(string name) =>
        Assert.False(RecordingNoise.IsNoise(name));

    [Theory]
    [InlineData("AUD_VCB")]
    [InlineData("MySpeedometerMPH")]
    [InlineData("IDU1_Page")]
    public void No_filter_mode_keeps_audio_and_meters(string name) =>
        Assert.False(RecordingNoise.IsNoise(name, noFilter: true));

    [Theory]
    [InlineData("CurrentDrivableActor.Function.HUD_GetTime")]
    [InlineData("TimeOfDay")]
    public void No_filter_mode_still_leaves_the_clock_out(string name) =>
        Assert.True(RecordingNoise.IsNoise(name, noFilter: true));

    [Theory]
    [InlineData("CurrentDrivableActor.Function.HandleIncomingParameterChanged (PanUp/MCB_Close)")]
    [InlineData("CurrentDrivableActor.Function.SetOverrideLocation")]
    [InlineData("CurrentDrivableActor/CurrentCollector_F.Function.AddedTag")]
    public void Functions_that_act_when_called_are_never_read(string name)
    {
        Assert.True(RecordingNoise.IsAction(name));
        Assert.True(RecordingNoise.IsNoise(name, noFilter: true));
    }

    [Theory]
    [InlineData("CurrentDrivableActor/Horn.Function.GetCurrentOutputValue")]
    [InlineData("CurrentDrivableActor.Function.IsTractionLocked")]
    [InlineData("CurrentDrivableActor/Horn.InputValue")]
    public void Reading_functions_are_still_read(string name) =>
        Assert.False(RecordingNoise.IsAction(name));
}
