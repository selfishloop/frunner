using Frunner.Launcher;

namespace Frunner.Tests;

public class PathDisplayTests
{
    [Theory]
    [InlineData(@"C:\Users\Serkan\Downloads", 40, @"C:\Users\Serkan\Downloads")]
    [InlineData(@"C:\Users\Serkan\Belgeler\Satınalma\2026", 30, @"C:\…\Belgeler\Satınalma\2026")]
    [InlineData(@"C:\Users\Serkan\Belgeler\Satınalma\2026", 12, @"C:\…\2026")]
    [InlineData(@"\\sunucu\pay\Satınalma\Arşiv\2026\Q4", 28, @"\\sunucu\pay\…\Arşiv\2026\Q4")]
    [InlineData(@"C:\Users\Serkan\Çok_uzun_bir_klasör_adı_burada", 20, @"C:\…lasör_adı_burada")] // son parça sığmaz: son 16 karakter
    public void Shorten(string path, int max, string expected) =>
        Assert.Equal(expected, PathDisplay.Shorten(path, max));

    [Fact]
    public void Shorten_NeverExceedsMax()
    {
        var path = @"C:\" + string.Join('\\', Enumerable.Repeat("klasör", 40));
        for (int max = 8; max < 120; max++) Assert.True(PathDisplay.Shorten(path, max).Length <= max, $"max {max}");
    }
}
