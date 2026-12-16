using Frunner.Launcher;
using Frunner.Launcher.Icons;
using Frunner.Launcher.Usage;
using Frunner.Plugins.Assistant;

namespace Frunner.Tests;

public sealed class AssistantTests
{
    static Task<IReadOnlyList<LaunchResult>> Ask(string q) => new AssistantProvider().QueryAsync(q, CancellationToken.None);

    [Fact]
    public async Task Prefix_StartsNewConversationWithTheText()
    {
        var r = Assert.Single(await Ask("chatgpt merhaba dünya"));
        Assert.Equal(ResultKind.Web, r.Kind);
        Assert.Equal("https://chatgpt.com/?q=merhaba%20d%C3%BCnya", r.Target);
        Assert.Contains("merhaba dünya", r.Title);
        Assert.Contains("ChatGPT", r.Title);
        Assert.Equal(AssistantProvider.Score, r.Score);
    }

    [Theory]
    [InlineData("gpt soru")]
    [InlineData("GPT soru")]
    [InlineData("ChatGPT   soru")]      // fazla boşluk
    [InlineData("  chatgpt soru  ")]    // baştaki/sondaki boşluk
    [InlineData("CHATGPT soru")]
    public async Task Prefix_IsCaseAndSpaceTolerant(string query) =>
        Assert.Equal("https://chatgpt.com/?q=soru", Assert.Single(await Ask(query)).Target);

    [Fact]
    public async Task SpecialCharacters_AreEscaped_SoTheyStayInsideThePrompt()
    {
        const string text = "Excel: =TOPLA(A1:A5) & \"KDV\" %20 #1 + ?";
        var r = Assert.Single(await Ask("chatgpt " + text));
        Assert.Equal("https://chatgpt.com/?q=" + Uri.EscapeDataString(text), r.Target);
        Assert.DoesNotContain("&", r.Target[23..]);   // ikinci parametre doğmamalı
        Assert.DoesNotContain("#", r.Target);
    }

    [Theory]
    [InlineData("chatgpt")]
    [InlineData("chatgpt ")]
    [InlineData("gpt")]
    public async Task OnlyThePrefix_OpensChatGptItself(string query)
    {
        var r = Assert.Single(await Ask(query));
        Assert.Equal("https://chatgpt.com/", r.Target);
        Assert.Equal(ResultKind.Web, r.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("excel")]
    [InlineData("chatgptx merhaba")]     // başka sözcük
    [InlineData("chatgptmerhaba")]
    [InlineData("chat gpt merhaba")]
    [InlineData("merhaba chatgpt")]      // önek başta olmalı
    [InlineData("100 usd")]
    public async Task OtherQueries_GiveNothing(string query) => Assert.Empty(await Ask(query));

    [Fact]
    public async Task VeryLongText_IsShortened_AndSaysSo()
    {
        var r = Assert.Single(await Ask("chatgpt " + new string('a', 5000)));
        Assert.Equal("https://chatgpt.com/?q=" + new string('a', AssistantProvider.MaxPromptChars), r.Target);
        Assert.Contains("kısaltıldı", r.Subtitle);
    }

    [Fact]
    public async Task LongTitle_IsShortenedForDisplay()
    {
        var r = Assert.Single(await Ask("chatgpt " + new string('b', 200)));
        Assert.True(r.Title.Length < 120, r.Title.Length.ToString());
    }

    // ---- otomatik gönderme güvenlik denetimi

    [Theory]
    [InlineData("ChatGPT - Google Chrome", "chrome", true)]
    [InlineData("(2) ChatGPT - Microsoft Edge", "msedge", true)]
    [InlineData("chatgpt | Mozilla Firefox", "Firefox", true)]
    [InlineData("ChatGPT", "Code", false)]                  // tarayıcı değil
    [InlineData("ChatGPT", "notepad", false)]
    [InlineData("Yeni sekme - Google Chrome", "chrome", false)]   // henüz ChatGPT değil
    [InlineData("Frunner", "Frunner", false)]
    [InlineData("", "chrome", false)]
    [InlineData(null, "chrome", false)]
    [InlineData("ChatGPT", null, false)]
    public void AutoSubmitGuard_OnlyBrowserWindowsShowingChatGpt(string? title, string? process, bool expected) =>
        Assert.Equal(expected, BrowserWindow.IsChatGpt(title, process));

    [Fact]
    public async Task AutoSubmit_AppliesOnlyToPromptUrls()
    {
        Assert.True(BrowserWindow.IsPromptUrl(Assert.Single(await Ask("chatgpt merhaba")).Target));
        Assert.False(BrowserWindow.IsPromptUrl(Assert.Single(await Ask("chatgpt")).Target)); // yalnız ChatGPT'yi aç: gönderilecek soru yok
        Assert.False(BrowserWindow.IsPromptUrl("https://www.google.com/search?q=x"));
    }

    [Fact]
    public void AutoSubmit_IsOnByDefault() => Assert.True(new Frunner.Launcher.Settings.AppSettings().ChatGptAutoSend);

    // ---- Web türünün çevresindeki kurallar

    [Fact]
    public async Task Coordinator_DoesNotAddGoogleRow_WhenAssistantRowIsShown()
    {
        var coordinator = new SearchCoordinator([new AssistantProvider()]);
        var results = await coordinator.SearchAsync("chatgpt merhaba", 10, CancellationToken.None);
        Assert.Equal([ResultKind.Web], results.Select(r => r.Kind));
    }

    [Fact]
    public async Task Ranking_KeepsTheRawScore_SoItStaysOnTop()
    {
        var r = Assert.Single(await Ask("chatgpt x"));
        Assert.Equal(r.Score, Ranking.Adjust(r));
    }

    [Fact]
    public async Task Prompt_IsNeverWrittenToUsageHistory()
    {
        using var usage = new UsageStore(null);
        var r = Assert.Single(await Ask("chatgpt gizli bir soru"));
        usage.Record(r, "chatgpt gizli bir soru");
        Assert.Empty(usage.Recent(10));
        Assert.Equal(0, usage.Boost(r.Target, "chatgpt gizli bir soru"));
    }

    [Fact]
    public async Task Web_HasNoFolderAction_AndGlyphIcon()
    {
        var r = Assert.Single(await Ask("chatgpt x"));
        Assert.Null(IconKey.For(r));
        Launch.ShowInFolder(r); // explorer'ı başlatmamalı (fırlatmadan döner)
    }
}
