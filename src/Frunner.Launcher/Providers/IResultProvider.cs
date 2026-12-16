namespace Frunner.Launcher.Providers;

public interface IResultProvider
{
    Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct);
}
