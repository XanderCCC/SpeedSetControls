using SpeedSetControls.Core.Settings;

namespace SpeedSetControls.Core.Tests;

public class EngineerAccessTests
{
    [Theory]
    [InlineData("134", true)]
    [InlineData(" 134 ", true)]
    [InlineData("135", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_right_code_unlocks(string? entered, bool valid) =>
        Assert.Equal(valid, EngineerAccess.IsValid(entered));

    [Fact]
    public void Engineer_needs_developer_mode_and_the_code()
    {
        Assert.False(new AppSettings { DeveloperMode = true }.Engineer);
        Assert.False(new AppSettings { EngineerUnlocked = true }.Engineer);
        Assert.True(new AppSettings { DeveloperMode = true, EngineerUnlocked = true }.Engineer);
    }

    [Fact]
    public void The_unlock_is_remembered_but_the_computed_flag_is_not_written()
    {
        var path = Path.Combine(Path.GetTempPath(), "eng-" + Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            Assert.True(new AppSettings { DeveloperMode = true, EngineerUnlocked = true }.Save(path));
            var text = File.ReadAllText(path);
            Assert.DoesNotContain("\"Engineer\"", text);
            Assert.True(AppSettings.Load(path).Engineer);
        }
        finally
        {
            var dir = Path.GetDirectoryName(path)!;
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
