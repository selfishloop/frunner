using System.Globalization;
using System.Text;
using Frunner.Core;

namespace Frunner.Plugins.Exchange;

/// <summary>
/// Kur sorgusu: "usd", "100 usd", "100 dolar", "1.234,50 euro", "100 usd eur", "100 tl usd", "kur";
/// geçmiş tarihle: "29 eylül usd", "100 usd 29.09.2026", "dün usd", "kur 15 ekim 2025".
/// Katı: tanınmayan her sözcükte sorgu reddedilir; böylece dosya adı yazarken kur satırı çıkmaz.
/// Tek döviz verilirse hedef TL. Kodun tabloda olup olmadığına sağlayıcı bakar.
/// Date: tarih verildiyse dolu (bugün dahil: o gün GEÇERLİ kur); tarihsiz = en son yayınlanan kur; gelecek tarih reddedilir.
/// </summary>
public readonly record struct ExchangeQuery(decimal? Amount, string? From, string? To, bool List, DateOnly? Date = null)
{
    public const string Lira = "TRY";

    static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["dolar"] = "USD", ["euro"] = "EUR", ["sterlin"] = "GBP", ["pound"] = "GBP", ["frank"] = "CHF", ["yen"] = "JPY",
        ["tl"] = Lira, ["lira"] = Lira,
    };

    static readonly Dictionary<string, int> Months = new(StringComparer.Ordinal)
    {
        ["ocak"] = 1, ["subat"] = 2, ["mart"] = 3, ["nisan"] = 4, ["mayis"] = 5, ["haziran"] = 6,
        ["temmuz"] = 7, ["agustos"] = 8, ["eylul"] = 9, ["ekim"] = 10, ["kasim"] = 11, ["aralik"] = 12,
        ["oca"] = 1, ["sub"] = 2, ["mar"] = 3, ["nis"] = 4, ["may"] = 5, ["haz"] = 6,
        ["tem"] = 7, ["agu"] = 8, ["eyl"] = 9, ["eki"] = 10, ["kas"] = 11, ["ara"] = 12,
    };

    static readonly HashSet<string> Connectors = new(StringComparer.Ordinal) { "to", "in", "ile" };
    static readonly HashSet<string> ListWords = new(StringComparer.Ordinal) { "kur", "kurlar", "doviz" };

    public static bool TryParse(string text, out ExchangeQuery query) => TryParse(text, DateOnly.FromDateTime(DateTime.Now), out query);

    public static bool TryParse(string text, DateOnly today, out ExchangeQuery query)
    {
        query = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 64) return false;
        var tokens = Tokenize(text);
        if (tokens is null || tokens.Count == 0) return false;

        decimal? amount = null;
        DateOnly? date = null;
        bool list = false;
        var codes = new List<string>();

        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (Connectors.Contains(t)) continue;

            if (date is null && t == "dun") { date = today.AddDays(-1); continue; }
            if (date is null && t == "bugun") { date = today; continue; }
            if (date is null && TryDateToken(t, today, out var whole)) { date = whole; continue; }

            if (char.IsAsciiDigit(t[0]))
            {
                // "29 eylül [2026]": gün + ay adı (+ yıl); yoksa tutar
                if (date is null && i + 1 < tokens.Count && Months.TryGetValue(tokens[i + 1], out var month) && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var day))
                {
                    int year = today.Year, used = 1;
                    if (i + 2 < tokens.Count && tokens[i + 2].Length == 4 && int.TryParse(tokens[i + 2], NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 1990 and <= 2100)
                    {
                        (year, used) = (y, 2);
                        if (!TryDate(year, month, day, out var explicitDate)) return false;
                        date = explicitDate;
                    }
                    else
                    {
                        if (!TryDate(year, month, day, out var inferred)) return false;
                        if (inferred > today && !TryDate(year - 1, month, day, out inferred)) return false; // yılsız: en yakın geçmiş tarih
                        date = inferred;
                    }
                    i += used;
                    continue;
                }
                if (amount is not null || !TryAmount(t, out var a) || a <= 0) return false;
                amount = a;
                continue;
            }

            if (ListWords.Contains(t)) { list = true; continue; }
            var code = CodeOf(t);
            if (code is null) return false;
            codes.Add(code);
        }

        if (date is { } d)
        {
            if (d > today) return false; // henüz yayınlanmamış kur yok
        }

        if (list && codes.Count == 0) // "usd kur" = usd kuru; yalnız "kur" = liste
        {
            if (amount is not null) return false;
            query = new ExchangeQuery(null, null, null, true, date);
            return true;
        }
        switch (codes.Count)
        {
            case 1 when codes[0] != Lira:
                query = new ExchangeQuery(amount, codes[0], Lira, false, date);
                return true;
            case 2 when codes[0] != codes[1]:
                query = new ExchangeQuery(amount, codes[0], codes[1], false, date);
                return true;
            default:
                return false;
        }
    }

    static bool TryDate(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year < 1990 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
        date = new DateOnly(year, month, day);
        return true;
    }

    /// <summary>
    /// "29.09.2026", "29/09/2026", "2026-09-29" ve yılsız "23.03" / "23/03" (gün.ay; yıl bu yıl, gelecekteyse geçen yıl). Geçersiz gün/ay (30.02) → false.
    /// Yılsız biçim yalnızca iki haneli ay ve geçerli bir gün/ay çiftiyse tarihtir: "23.03" 23 Mart; "12.50" (ay 50) ve "1.5" tutar kalır. Türkçede ondalık
    /// virgüldür, "." binlik/tarih ayracıdır, bu yüzden "23.03" bir tutar olamaz.
    /// </summary>
    static bool TryDateToken(string token, DateOnly today, out DateOnly date)
    {
        date = default;
        var parts = token.Split('.', '/', '-');
        if (parts.Length == 2 && parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit)) && parts[0].Length <= 2 && parts[1].Length == 2
            && TryDate(today.Year, int.Parse(parts[1]), int.Parse(parts[0]), out var thisYear))
        {
            date = thisYear > today && TryDate(today.Year - 1, int.Parse(parts[1]), int.Parse(parts[0]), out var lastYear) ? lastYear : thisYear;
            return true;
        }
        if (parts.Length != 3 || parts.Any(p => p.Length == 0 || !p.All(char.IsAsciiDigit))) return false;
        if (parts[2].Length == 4 && parts[0].Length <= 2 && parts[1].Length <= 2)
            return TryDate(int.Parse(parts[2]), int.Parse(parts[1]), int.Parse(parts[0]), out date);
        if (parts[0].Length == 4 && parts[1].Length <= 2 && parts[2].Length <= 2)
            return TryDate(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), out date);
        return false;
    }

    static string? CodeOf(string token)
    {
        if (Aliases.TryGetValue(token, out var alias)) return alias;
        if (token.Length == 3 && token.All(char.IsAsciiLetterLower)) return token.ToUpperInvariant();
        return null;
    }

    /// <summary>
    /// Boşluk, sayı/harf geçişi ve simgelerde (€ $ £ ₺) böler; "->", "=>", "=", ">" ayraçtır. Sayı sözcüğünde '.', ',', '/'
    /// ve rakamlar arasındaki '-' (2026-09-29) kalır. Başka simge varsa null.
    /// </summary>
    static List<string>? Tokenize(string text)
    {
        var s = TurkishText.Fold(text.Trim()).Replace("->", " ").Replace("=>", " ").Replace('=', ' ').Replace('>', ' ');
        var tokens = new List<string>();
        var current = new StringBuilder();
        int kind = 0; // 1 sayı, 2 harf

        void Flush()
        {
            if (current.Length > 0) tokens.Add(current.ToString());
            current.Clear();
            kind = 0;
        }

        for (int i = 0; i < s.Length; i++)
        {
            var c = s[i];
            bool dashInNumber = c == '-' && i > 0 && i + 1 < s.Length && char.IsAsciiDigit(s[i - 1]) && char.IsAsciiDigit(s[i + 1]);
            int k = char.IsAsciiDigit(c) || c is '.' or ',' or '/' || dashInNumber ? 1 : char.IsAsciiLetterLower(c) ? 2 : 0;
            if (k != 0)
            {
                if (k != kind) Flush();
                kind = k;
                current.Append(c);
                continue;
            }
            Flush();
            if (char.IsWhiteSpace(c)) continue;
            var symbol = c switch { '$' => "usd", '€' => "eur", '£' => "gbp", '₺' => "try", _ => null };
            if (symbol is null) return null;
            tokens.Add(symbol);
        }
        Flush();
        return tokens;
    }

    /// <summary>"1.234,50" (Türkçe), "1234.5", "1,5", "1.234" (binlik) → sayı.</summary>
    static bool TryAmount(string token, out decimal value)
    {
        value = 0;
        if (token.Contains(','))
        {
            var normal = token.Replace(".", "").Replace(',', '.');
            return normal.Count(c => c == '.') == 1 && decimal.TryParse(normal, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
        }
        var parts = token.Split('.');
        if (parts.Length > 2 || parts.Length == 2 && parts[1].Length == 3 && parts[0].Length is >= 1 and <= 3)
            return parts.Skip(1).All(p => p.Length == 3) && decimal.TryParse(token.Replace(".", ""), NumberStyles.None, CultureInfo.InvariantCulture, out value);
        return decimal.TryParse(token, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }
}
