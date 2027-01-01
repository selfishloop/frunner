using Frunner.Launcher.Updates;
using Velopack;
using Velopack.Sources;

namespace Frunner.App;

/// <summary>
/// GitHub release'lerinden Velopack güncellemesi. FRUNNER_UPDATE_SOURCE bir klasör gösterirse (vpk çıktısı) oradan okur:
/// yayınlamadan deneme için.
/// </summary>
sealed class VelopackEngine : IUpdateEngine
{
    const string Repository = "https://github.com/selfishloop/frunner";
    readonly UpdateManager _manager;
    UpdateInfo? _found;

    public VelopackEngine()
    {
        _manager = Environment.GetEnvironmentVariable("FRUNNER_UPDATE_SOURCE") is { Length: > 0 } folder
            ? new UpdateManager(new SimpleFileSource(new DirectoryInfo(folder)))
            : new UpdateManager(new GithubSource(Repository, accessToken: null, prerelease: false));
    }

    public bool IsSupported => _manager.IsInstalled;

    public string? PendingVersion => IsSupported ? _manager.UpdatePendingRestart?.Version.ToString() : null;

    public async Task<string?> CheckAsync()
    {
        _found = await _manager.CheckForUpdatesAsync();
        return _found?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadAsync() => _found is null ? Task.CompletedTask : _manager.DownloadUpdatesAsync(_found);

    public void ApplyAfterExit()
    {
        if ((_found?.TargetFullRelease ?? _manager.UpdatePendingRestart) is { } release)
            _manager.WaitExitThenApplyUpdates(release, silent: false, restart: true);
    }
}
