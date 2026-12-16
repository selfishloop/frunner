namespace Frunner.Core;

/// <summary>
/// Yazım hatası toleransı: Damerau-Levenshtein (OSA) uzaklığı; bitişik iki harfin yer değişimi tek hata sayılır ("doalr" → "dolar" = 1).
/// Girdiler <see cref="TurkishText.Fold"/> ile katlanmış (küçük harf, Türkçe karaktersiz) olmalıdır.
/// </summary>
public static class Fuzzy
{
    /// <summary>
    /// İzin verilen hata sayısı uzunluğa göre: 3 harfe kadar tam eşleşme (kısa sözcükte tek hata başka sözcüğe dönüşür),
    /// 4-5 harfte 1, 6 ve üstünde 2.
    /// </summary>
    public static int Allowed(int length) => length <= 3 ? 0 : length <= 5 ? 1 : 2;

    /// <summary>a ile b arasındaki OSA uzaklığı; max'ı aşarsa max + 1 döner (erken çıkış).</summary>
    public static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b, int max = 3)
    {
        if (Math.Abs(a.Length - b.Length) > max) return max + 1;
        if (a.SequenceEqual(b)) return 0;
        int n = a.Length, m = b.Length;
        Span<int> prev2 = stackalloc int[m + 1];
        Span<int> prev = stackalloc int[m + 1];
        Span<int> cur = stackalloc int[m + 1];
        for (int j = 0; j <= m; j++) prev[j] = j;
        for (int i = 1; i <= n; i++)
        {
            cur[0] = i;
            int rowMin = cur[0];
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, prev2[j - 2] + 1);
                cur[j] = v;
                if (v < rowMin) rowMin = v;
            }
            if (rowMin > max) return max + 1;
            prev.CopyTo(prev2);
            cur.CopyTo(prev);
        }
        return prev[m];
    }

    /// <summary>Token, hedefe izin verilen hata sayısı içinde yakın mı? 3 harf ve altı yalnızca tam eşleşir.</summary>
    public static bool IsClose(string token, string target)
    {
        if (token == target) return true;
        if (token.Length <= 3 || target.Length <= 3) return false;
        int allowed = Allowed(Math.Max(token.Length, target.Length));
        return Distance(token, target, allowed) <= allowed;
    }
    /// <summary>Adaylar içinde en yakın olanı (en küçük uzaklık) döndürür; yakın olan yoksa null. Eşitlikte ilk aday.</summary>
    public static string? Closest(string token, IEnumerable<string> candidates)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        foreach (var candidate in candidates)
        {
            if (!IsClose(token, candidate)) continue;
            int d = Distance(token, candidate, Allowed(Math.Max(token.Length, candidate.Length)));
            if (d < bestDistance) { best = candidate; bestDistance = d; }
        }
        return best;
    }
}
