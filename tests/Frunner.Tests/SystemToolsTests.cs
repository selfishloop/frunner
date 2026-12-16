using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Tests;

public sealed class SystemToolsTests
{
    static async Task<IReadOnlyList<LaunchResult>> Q(string q) => await new SystemToolsProvider().QueryAsync(q, CancellationToken.None);

    [Theory]
    [InlineData("network adapters", "Ağ Bağlantıları")]
    [InlineData("network adaptors", "Ağ Bağlantıları")]       // yazım hatası
    [InlineData("ağ bağdaştırıcıları", "Ağ Bağlantıları")]
    [InlineData("ag baglantilari", "Ağ Bağlantıları")]         // Türkçe karaktersiz
    [InlineData("ncpa", "Ağ Bağlantıları")]
    [InlineData("uninstall a program", "Programlar ve Özellikler")]
    [InlineData("program kaldır", "Programlar ve Özellikler")]
    [InlineData("aygıt yöneticisi", "Aygıt Yöneticisi")]
    [InlineData("device manager", "Aygıt Yöneticisi")]
    [InlineData("environment variables", "Ortam Değişkenleri")]
    [InlineData("disk management", "Disk Yönetimi")]
    [InlineData("wifi", "Wi-Fi ayarları")]
    [InlineData("güvenlik duvarı", "Windows Defender Güvenlik Duvarı")]
    public async Task Finds_ControlPanelAndSettingsItems_InBothLanguages(string query, string title)
    {
        var results = await Q(query);
        Assert.Contains(results, r => r.Title == title);
    }

    [Fact]
    public async Task EmptyOrTooShortQuery_ReturnsNothing()
    {
        Assert.Empty(await Q(""));
        Assert.Empty(await Q("a"));
    }

    [Fact]
    public async Task UnrelatedQuery_ReturnsNothing() => Assert.Empty(await Q("zxqvbn"));

    [Fact]
    public async Task Results_AreAppsShownAfterRealApps_WithEnglishSubtitle()
    {
        var r = Assert.Single(await Q("ncpa"));
        Assert.Equal(ResultKind.App, r.Kind);
        Assert.Equal("Sistem · Network Connections", r.Subtitle);
        Assert.True(r.Score < 900); // tam ad eşleşmesiyle gelen gerçek uygulamaların (≥ ~900) altında
    }

    [Fact]
    public void Targets_Exist_ForFileBasedTools()
    {
        // .cpl/.msc/.exe araçlarının çoğu System32'de; bu makinede olmayanlar (ör. Home sürümde gpedit.msc) kabul edilir ama çoğunluk var olmalı
        var all = new[] { "ncpa", "appwiz", "devmgmt", "diskmgmt", "msinfo", "sysdm" };
        foreach (var q in all)
        {
            var hit = Q(q).GetAwaiter().GetResult().FirstOrDefault();
            Assert.NotNull(hit);
            Assert.True(File.Exists(hit!.Target), hit.Target);
        }
    }
}
