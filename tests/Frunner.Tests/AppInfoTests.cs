using Frunner.Launcher;

namespace Frunner.Tests;

public sealed class AppInfoTests
{
    [Theory]
    [InlineData("0.2.0+abc1234", "0.2.0", "abc1234")]
    [InlineData("0.2.0", "0.2.0", "")]
    [InlineData("", "", "")]
    [InlineData("1.0.0-beta+deadbee", "1.0.0-beta", "deadbee")]
    public void SplitVersion_SeparatesRevision(string input, string version, string revision) =>
        Assert.Equal((version, revision), AppInfo.SplitVersion(input));

    [Fact]
    public void Summary_SkipsEmptyParts()
    {
        Assert.Equal("0.2.0 · derleme 187 · abc1234", new AppInfo("Frunner", "0.2.0", "abc1234", "187", "2026-10-03 10:00", "Selfishloop").Summary);
        Assert.Equal("0.2.0", new AppInfo("Frunner", "0.2.0", "", "0", "", "").Summary);
    }

    [Fact]
    public void From_ReadsAssemblyWithoutThrowing_EvenWithoutMetadata()
    {
        var info = AppInfo.From(typeof(AppInfoTests).Assembly); // test derlemesinde Frunner'ın özel öznitelikleri yok
        Assert.False(string.IsNullOrEmpty(info.Version));
        Assert.Equal("", info.BuildNumber);
    }
}
