using Frunner.Launcher.Updates;

namespace Frunner.Tests;

public sealed class UpdateCoordinatorTests
{
    sealed class Fake : IUpdateEngine
    {
        public bool IsSupported { get; init; } = true;
        public string? PendingVersion { get; init; }
        public string? Latest;
        public Exception? Error;
        public int Checks, Downloads, Applies;

        public Task<string?> CheckAsync() { Checks++; return Error is null ? Task.FromResult(Latest) : Task.FromException<string?>(Error); }
        public Task DownloadAsync() { Downloads++; return Task.CompletedTask; }
        public void ApplyAfterExit() => Applies++;
    }

    static UpdateCoordinator Make(Fake engine) => new(engine, () => true);

    [Fact]
    public async Task NewVersionIsDownloadedButNotAppliedUntilAsked()
    {
        var engine = new Fake { Latest = "0.6.0" };
        var updates = Make(engine);
        await updates.CheckAsync();
        Assert.Equal(new UpdateStatus(UpdateState.Ready, "0.6.0"), updates.Status);
        Assert.Equal((1, 0), (engine.Downloads, engine.Applies));
        Assert.True(updates.ApplyAfterExit());
        Assert.Equal(1, engine.Applies);
    }

    [Fact]
    public async Task NoNewVersion()
    {
        var engine = new Fake();
        var updates = Make(engine);
        await updates.CheckAsync();
        Assert.Equal(UpdateState.UpToDate, updates.Status.State);
        Assert.False(updates.ApplyAfterExit());
        Assert.Equal((0, 0), (engine.Downloads, engine.Applies));
    }

    [Fact]
    public async Task NetworkErrorIsReportedAndTheNextCheckRuns()
    {
        var engine = new Fake { Error = new HttpRequestException("offline") };
        var updates = Make(engine);
        await updates.CheckAsync();
        Assert.Equal(UpdateState.Failed, updates.Status.State);
        engine.Error = null;
        await updates.CheckAsync();
        Assert.Equal(UpdateState.UpToDate, updates.Status.State);
    }

    [Fact]
    public async Task PortableCopyNeverChecks()
    {
        var engine = new Fake { IsSupported = false, Latest = "0.6.0" };
        var updates = Make(engine);
        updates.Start(TimeSpan.Zero);
        await updates.CheckAsync();
        Assert.Equal(UpdateState.Unsupported, updates.Status.State);
        Assert.Equal(0, engine.Checks);
    }

    [Fact]
    public void DownloadFromAnEarlierRunIsOfferedAtStart() =>
        Assert.Equal(new UpdateStatus(UpdateState.Ready, "0.6.0"), Make(new Fake { PendingVersion = "0.6.0" }).Status);
}
