namespace Frunner.Launcher.Usage;

/// <summary>SearchCoordinator'ın kullanım geçmişinden istedikleri: sonuç başına katkı ve boş sorguda son açılanlar.</summary>
public interface IUsageBoost
{
    int Boost(string target, string query);
    IReadOnlyList<LaunchResult> Recent(int max);
}
