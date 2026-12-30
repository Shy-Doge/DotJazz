using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// Mouse TOML validation: the LED fields land in single flash bytes, so an
/// out-of-range value must fail loudly at parse time — before the cast in
/// MouseTask.Project could silently wrap it (speed 300 → 44).
/// </summary>
public class MouseConfigTests
{
    private const string MouseHeader = "[mice.1234567890.light]\n";

    [Theory]
    [InlineData("speed = 20", "light.speed")]
    [InlineData("speed = -1", "light.speed")]
    [InlineData("brightness = 999", "light.brightness")]
    [InlineData("mode = 300", "light.mode")]
    public void OutOfRangeLightField_IsRejectedAtParse(string field, string expectedInMessage)
    {
        var ex = Assert.Throws<FormatException>(() =>
            AppConfig.ParseToml(MouseHeader + field + "\n"));
        Assert.Contains(expectedInMessage, ex.Message);
    }

    [Fact]
    public void ValidLightSection_Parses()
    {
        var cfg = AppConfig.ParseToml(
            MouseHeader + "on = true\nmode = 1\ncolor = \"#7f44ff\"\nspeed = 4\nbrightness = 7\n");

        var light = cfg.Mice[1234567890].Light;
        Assert.True(light.On);
        Assert.Equal(1, light.Mode);
        Assert.Equal(4, light.Speed);
        Assert.Equal(7, light.Brightness);
    }

    [Fact]
    public void BoundaryValues_AreAccepted()
    {
        var cfg = AppConfig.ParseToml(
            MouseHeader + "mode = 255\nspeed = 9\nbrightness = 0\n");
        var light = cfg.Mice[1234567890].Light;
        Assert.Equal(255, light.Mode);
        Assert.Equal(9, light.Speed);
        Assert.Equal(0, light.Brightness);
    }
}
