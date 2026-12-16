using Frunner.Core;
using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Plugins.Assistant;

/// <summary>
/// "chatgpt bir şeyler yaz" (ya da "gpt …"): Enter, yazdığın metinle varsayılan tarayıcıda ChatGPT'de yeni bir sohbet başlatır
/// (https://chatgpt.com/?q=…). Metin yalnızca Enter'a basınca, tarayıcı adresi olarak ChatGPT'ye gider; yazarken hiçbir yere
/// gönderilmez. Yalnız önek yazılırsa ChatGPT'nin kendisi açılır. Sonuç kullanım geçmişine yazılmaz (metin gizli kalsın).
/// </summary>
public sealed class AssistantProvider : IResultProvider
{
    public const int Score = 800_000;        // hesap (1.000.000) ve kur (999.000) altında, her dosya/uygulama üstünde
    public const int MaxPromptChars = 4000;  // çok uzun adresleri tarayıcılar ve sunucu kabul etmeyebilir

    const string Home = "https://chatgpt.com/";
    public const string PromptUrlPrefix = Home + "?q=";
    static readonly string[] Prefixes = ["chatgpt", "gpt"];
    static readonly IReadOnlyList<LaunchResult> None = [];

    public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0) return Task.FromResult(None);

        int space = trimmed.IndexOfAny([' ', '\t']);
        var first = TurkishText.Fold(space < 0 ? trimmed : trimmed[..space]);
        if (!Prefixes.Contains(first)) return Task.FromResult(None);

        var text = space < 0 ? "" : trimmed[(space + 1)..].Trim();
        if (text.Length == 0)
            return Task.FromResult<IReadOnlyList<LaunchResult>>(
                [new LaunchResult(ResultKind.Web, Loc.T("ChatGPT'yi aç"), Loc.T("Varsayılan tarayıcıda yeni sohbet · önek yazdıktan sonra soruyu ekle"), Home, Score)]);

        bool cut = text.Length > MaxPromptChars;
        if (cut) text = text[..MaxPromptChars];
        var shown = text.Length > 70 ? text[..70] + "…" : text;
        var subtitle = cut
            ? Loc.F("Metin {0} karaktere kısaltıldı · Enter: ChatGPT'de yeni sohbet", MaxPromptChars)
            : Loc.T("Enter: varsayılan tarayıcıda ChatGPT'de yeni sohbet · metin ChatGPT'ye gönderilir");
        return Task.FromResult<IReadOnlyList<LaunchResult>>(
            [new LaunchResult(ResultKind.Web, Loc.F("ChatGPT'ye sor: {0}", shown), subtitle, PromptUrlPrefix + Uri.EscapeDataString(text), Score)]);
    }
}
