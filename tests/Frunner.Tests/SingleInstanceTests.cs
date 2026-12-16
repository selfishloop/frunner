using Frunner.Launcher.Platform;

namespace Frunner.Tests;

public class SingleInstanceTests
{
    [Fact]
    public async Task SecondInstance_WakesFirst()
    {
        var name = "Frunner.Tests." + Guid.NewGuid().ToString("N");
        var woke = new TaskCompletionSource();
        using var first = new SingleInstance(name, () => woke.TrySetResult());
        using var second = new SingleInstance(name, () => { });

        Assert.True(first.IsFirst);
        Assert.False(second.IsFirst);
        second.WakeFirst();
        await woke.Task.WaitAsync(TimeSpan.FromSeconds(2));
    }
}
