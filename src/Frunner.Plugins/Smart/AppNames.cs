using Frunner.Core;

namespace Frunner.Plugins.Smart;

/// <summary>
/// "excel ac", "outlooku baslat", "hesap makinesini aç lütfen" → uygulama adı ("excel", "outlooku", "hesap makinesini"). Katlanmış döner. Durum eklerini
/// ("-u", "-ini") SOYMAZ: bulanık eşleştirme (AppCatalogProvider.QueryFuzzyAsync) 1-2 harf farkı zaten tolere eder, soymak ("makinesi" → "makines") yanlış keser.
/// </summary>
public static class AppNames
{
    static readonly string[] Verbs = ["ac", "acar", "baslat", "calistir", "calistirir", "getir", "goster", "git", "acin", "acsana", "acarmisin", "baslatir"];

    static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "uygulama", "uygulamasi", "uygulamasini", "uygulamayi", "uygulamasina", "programi", "program", "programini", "programina", "lutfen", "benim", "icin", "hemen", "bana", "bir", "bakalim",
        "misin", "mi", "mu", "yeni", "pencerede", "pencere", "penceresi", "ekrani", "ekranini", "sayfasi", "sayfasini", "yazilimi", "arayuzu", "bilgisayarda", "bilgisayardaki", "masaustu", "istemcisi",
    };

    public static string? Extract(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 80) return null;
        var kept = new List<string>();
        foreach (var token in TurkishText.Fold(text.Trim()).Split([' ', '\t', ',', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Filler.Contains(token) || IsVerb(token)) continue;
            kept.Add(token);
        }
        if (kept.Count == 0) return null;
        return string.Join(' ', kept);
    }

    static bool IsVerb(string token)
    {
        foreach (var verb in Verbs)
            if (token == verb || (token.Length >= 4 && verb.Length >= 4 && token[0] == verb[0] && Fuzzy.IsClose(token, verb))) return true;
        return false;
    }
}
