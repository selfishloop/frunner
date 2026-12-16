namespace Frunner.Plugins.Assistant;

/// <summary>
/// "chatgpt <soru>" sonrası otomatik gönderme için güvenlik denetimi: Enter yalnızca ÖNDEKİ pencere bir tarayıcıysa ve başlığında
/// ChatGPT geçiyorsa gönderilir; aksi hâlde hiçbir tuş basılmaz (yanlış pencereye Enter gitmesin).
/// </summary>
public static class BrowserWindow
{
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium", "arc", "zen" };

    public static bool IsChatGpt(string? windowTitle, string? processName) =>
        !string.IsNullOrEmpty(windowTitle) && !string.IsNullOrEmpty(processName)
        && Browsers.Contains(processName) && windowTitle.Contains("ChatGPT", StringComparison.OrdinalIgnoreCase);

    /// <summary>Asistanın açtığı adres mi (yalnızca bu adresler için otomatik gönderme denenir)?</summary>
    public static bool IsPromptUrl(string target) => target.StartsWith(AssistantProvider.PromptUrlPrefix, StringComparison.Ordinal);
}
