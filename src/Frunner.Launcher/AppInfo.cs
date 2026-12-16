using System.Reflection;

namespace Frunner.Launcher;

/// <summary>
/// Sürüm bilgisi (Ayarlar → Hakkında): derlemeye gömülü öznitelikleri okur. Frunner.App.csproj sürümü (Version), git commit hash'ini
/// (InformationalVersion "0.2.0+abc1234"), commit sayısını (BuildNumber) ve derleme zamanını (BuildDateUtc) yazar.
/// </summary>
public sealed record AppInfo(string Product, string Version, string Revision, string BuildNumber, string BuildDateUtc, string Developer)
{
    public static AppInfo From(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var (version, revision) = SplitVersion(informational);
        string Meta(string key) => assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value ?? "";
        return new AppInfo(
            assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "Frunner",
            version.Length > 0 ? version : assembly.GetName().Version?.ToString(3) ?? "0.0.0",
            revision,
            Meta("BuildNumber"),
            Meta("BuildDateUtc"),
            assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "");
    }

    /// <summary>"0.2.0+abc1234" → ("0.2.0", "abc1234"); artı yoksa revizyon boş.</summary>
    public static (string Version, string Revision) SplitVersion(string informational)
    {
        var plus = informational.IndexOf('+');
        return plus < 0 ? (informational, "") : (informational[..plus], informational[(plus + 1)..]);
    }

    /// <summary>Tek satır: "0.2.0 · derleme 187 · abc1234".</summary>
    public string Summary => string.Join(" · ", new[]
    {
        Version,
        BuildNumber.Length > 0 && BuildNumber != "0" ? Frunner.Core.Loc.F("derleme {0}", BuildNumber) : "",
        Revision,
    }.Where(s => s.Length > 0));
}
