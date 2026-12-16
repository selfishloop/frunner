namespace Frunner.Spike.Shared;

public static class TurkishText
{
    /// <summary>
    /// Kültürden bağımsız katlama: küçük harfe çevirir ve Türkçe karakterleri aksansız
    /// karşılığına indirir (İ/I/ı/i → i, ş → s, ğ → g, ç → c, ö → o, ü → u).
    /// Karakter sayısı değişmez, bu yüzden orijinal adla indeks indekse eşleşir.
    /// </summary>
    public static string Fold(string s) => string.Create(s.Length, s, static (span, src) =>
    {
        for (int i = 0; i < src.Length; i++) span[i] = Fold(src[i]);
    });

    public static char Fold(char c) => c switch
    {
        'İ' or 'I' or 'ı' or 'i' => 'i',
        'Ş' or 'ş' => 's',
        'Ğ' or 'ğ' => 'g',
        'Ç' or 'ç' => 'c',
        'Ö' or 'ö' => 'o',
        'Ü' or 'ü' => 'u',
        _ => char.ToLowerInvariant(c),
    };
}

/// <summary>
/// Spike için basit puanlama: önek &gt; kelime başı &gt; ardışık alt dizi &gt; bulanık (fzf tarzı).
/// Asıl arama motoru v0.1'de ayrı yazılacak; burada amaç iki arayüze aynı yükü vermek.
/// </summary>
public static class Matcher
{
    public static List<LaunchItem> Filter(IReadOnlyList<LaunchItem> items, string query, int max = 50)
    {
        var q = TurkishText.Fold(query.Trim());
        if (q.Length == 0) return items.Take(max).ToList();

        var hits = new List<(LaunchItem Item, int Score)>();
        foreach (var item in items)
        {
            var s = Score(item.Name, item.Folded, q);
            if (s < 0) continue;
            if (item.Kind == "app") s += 50;
            hits.Add((item, s));
        }
        hits.Sort((x, y) => y.Score != x.Score ? y.Score.CompareTo(x.Score) : x.Item.Name.Length.CompareTo(y.Item.Name.Length));
        return hits.Take(max).Select(h => h.Item).ToList();
    }

    public static int Score(string original, string folded, string q)
    {
        if (folded.StartsWith(q, StringComparison.Ordinal)) return 1000 - (folded.Length - q.Length);

        int idx = folded.IndexOf(q, StringComparison.Ordinal);
        if (idx > 0) return (IsWordStart(original, idx) ? 800 : 600) - idx;

        // Bulanık: sorgu harfleri sırayla ama aralıklı. Kelime başı ve ardışıklık ödüllenir.
        int score = 300, qi = 0, last = -2;
        for (int i = 0; i < folded.Length && qi < q.Length; i++)
        {
            if (folded[i] != q[qi]) continue;
            if (IsWordStart(original, i)) score += 15;
            if (i == last + 1) score += 10; else score -= Math.Min(i - last, 10);
            last = i;
            qi++;
        }
        return qi == q.Length ? score : -1;
    }

    static bool IsWordStart(string s, int i) =>
        i == 0
        || !char.IsLetterOrDigit(s[i - 1])
        || (char.IsUpper(s[i]) && char.IsLower(s[i - 1]))
        || (char.IsDigit(s[i]) != char.IsDigit(s[i - 1]));
}

public sealed record AppOptions(HotkeySpec Hotkey, int Stress, bool Pin)
{
    /// <summary>--hotkey "Ctrl+Alt+Space"  --stress 50000  --pin (odak kaybında gizlenme)</summary>
    public static AppOptions Parse(string[] args)
    {
        var hotkey = "Ctrl+Alt+Space";
        int stress = 0;
        bool pin = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--hotkey" when i + 1 < args.Length: hotkey = args[++i]; break;
                case "--stress" when i + 1 < args.Length: int.TryParse(args[++i], out stress); break;
                case "--pin": pin = true; break;
            }
        }
        return new AppOptions(HotkeySpec.Parse(hotkey), stress, pin);
    }
}
