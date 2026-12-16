using Frunner.Core;

namespace Frunner.Launcher;

/// <summary>
/// Ad eşleştirme puanı (uygulama kataloğu ve kısa listeler için; dosya indeksi kendi puanını IndexSearcher'da üretir,
/// kurallar aynı ölçekte). Eşleşme yoksa -1.
/// </summary>
public static class Scoring
{
    public static int Score(string name, string query) =>
        Score(name, TurkishText.Fold(name), TurkishText.Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Katlanmış ad ve sorgu terimleri hazırsa (ön hesaplı listeler: her tuşta yeniden katlama yok).</summary>
    public static int Score(string name, string folded, string[] terms)
    {
        if (terms.Length == 0) return -1;
        for (int t = 1; t < terms.Length; t++)
            if (!folded.Contains(terms[t], StringComparison.Ordinal)) return -1;

        var first = terms[0];
        int idx = folded.IndexOf(first, StringComparison.Ordinal);
        if (idx == 0) return 1000 - (folded.Length - first.Length);
        if (idx > 0) return (IsWordStart(name, idx) ? 800 : 600) - idx;
        if (terms.Length == 1 && first.Length >= 2 && Initials(name, folded).StartsWith(first, StringComparison.Ordinal)) return 700;
        return -1;
    }

    static string Initials(string name, string folded)
    {
        var chars = new List<char>();
        for (int i = 0; i < name.Length; i++)
            if (char.IsLetterOrDigit(name[i]) && IsWordStart(name, i)) chars.Add(folded[i]);
        return new string([.. chars]);
    }

    internal static bool IsWordStart(string s, int i) =>
        i == 0
        || !char.IsLetterOrDigit(s[i - 1])
        || (char.IsUpper(s[i]) && char.IsLower(s[i - 1]))
        || (char.IsDigit(s[i]) != char.IsDigit(s[i - 1]));
}
