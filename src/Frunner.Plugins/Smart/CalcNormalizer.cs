using System.Globalization;
using Frunner.Core;
using Frunner.Launcher;

namespace Frunner.Plugins.Smart;

/// <summary>
/// Konuşma dilindeki işlemi hesap makinesinin anlayacağı ifadeye çevirir:
///   "125 çarpı 8" → "125*8" · "1250 artı 340" → "1250+340" · "450 un yüzde 18 i" → "450*18/100" · "8 üzeri 3" → "8^3" · "1000 bölü 8 kaç" → "1000/8"
/// Katı: tanınmayan sözcük varsa null (cümle işlem değilmiş). Sonuç ayrıca <see cref="Calculator.TryEvaluate"/>'ten geçmelidir.
/// </summary>
public static class CalcNormalizer
{
    static readonly Dictionary<string, string> Operators = new(StringComparer.Ordinal)
    {
        ["arti"] = "+", ["plus"] = "+", ["eksi"] = "-", ["carpi"] = "*", ["kere"] = "*", ["bolu"] = "/", ["uzeri"] = "^", ["mod"] = "%",
    };

    // sayıdan sonra gelen ek/dolgu sözcükleri ("450 un", "4500 nin", "kaç", "hesapla")
    static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "un", "in", "nin", "nun", "si", "i", "u", "su", "kac", "eder", "yapar", "hesapla", "hesap", "nedir", "ne", "sonuc", "kadar", "tl", "lira", "ile", "ve", "ten", "den", "dan", "tan",
    };

    public static string? Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 100) return null;
        var tokens = Tokenize(TurkishText.Fold(text.Trim()));
        if (tokens.Count < 3) return null;

        var parts = new List<string>();
        bool sawOperator = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (char.IsAsciiDigit(t[0]))
            {
                if (parts.Count > 0 && IsNumber(parts[^1])) return null;      // iki sayı yan yana, işlem yok: "12 8 5"
                parts.Add(t);
                continue;
            }
            if (t is "yuzde")
            {
                // "A yüzde B" → A*B/100 ("450 un yüzde 18 i"); "yüzde B" başta ise reddedilir
                if (parts.Count == 0 || !IsNumber(parts[^1]) || i + 1 >= tokens.Count || !char.IsAsciiDigit(tokens[i + 1][0])) return null;
                parts.Add("*" + tokens[++i] + "/100");
                sawOperator = true;
                continue;
            }
            if (Operators.TryGetValue(t, out var op)) { if (parts.Count == 0 || !IsNumber(parts[^1]) && !parts[^1].EndsWith("/100")) return null; parts.Add(op); sawOperator = true; continue; }
            if (t is "+" or "-" or "*" or "/" or "^" or "x") { parts.Add(t == "x" ? "*" : t); sawOperator = true; continue; }
            if (Filler.Contains(t)) continue;
            return null;                                                      // tanınmayan sözcük
        }
        if (!sawOperator || parts.Count < 2) return null;
        if (parts[^1] is "+" or "-" or "*" or "/" or "^" or "%") return null;
        var expression = string.Concat(parts);
        return Calculator.TryEvaluate(expression, out _) ? expression : null;
    }

    static bool IsNumber(string part) => part.Length > 0 && char.IsAsciiDigit(part[^1]);

    /// <summary>Sayılar (1.250,50 dahil), sözcükler ve işlem işaretleri ayrı belirteçlerdir.</summary>
    static List<string> Tokenize(string folded)
    {
        var tokens = new List<string>();
        int i = 0;
        while (i < folded.Length)
        {
            char c = folded[i];
            if (char.IsAsciiDigit(c))
            {
                int start = i;
                while (i < folded.Length && (char.IsAsciiDigit(folded[i]) || ((folded[i] == '.' || folded[i] == ',') && i + 1 < folded.Length && char.IsAsciiDigit(folded[i + 1])))) i++;
                tokens.Add(folded[start..i]);
            }
            else if (char.IsLetter(c))
            {
                int start = i;
                while (i < folded.Length && char.IsLetter(folded[i])) i++;
                tokens.Add(folded[start..i]);
            }
            else
            {
                if (c is '+' or '-' or '*' or '/' or '^') tokens.Add(c.ToString());
                i++;
            }
        }
        return tokens;
    }
}
