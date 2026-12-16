using System.Text;
using Frunner.Core;
using Frunner.Plugins.Exchange;

namespace Frunner.Plugins.Smart;

/// <summary>
/// Doğal kur cümlesini <see cref="ExchangeQuery"/>'nin anlayacağı sade sorguya çevirir: yazım hatalarını düzeltir ("dolr", "eurro", "sterln"),
/// doldurma sözcüklerini atar ("kaç", "bugünkü", "alış satış", "çevir"), eki soyar ("dolara", "avroya", "lirayı"), nitelikleri kodlara bağlar
/// ("kanada doları" → CAD, "isviçre frangı" → CHF). Örnekler:
///   "dolr kaç tl bugun" → "bugun usd" · "250 lirayı avroya cevir" → "250 tl eur" · "15 mayıs 2024 dolar kuru" → "15 mayis 2024 usd"
/// Son söz yine ExchangeQuery'nindir: üretilen sorgu onun katı ayrıştırıcısından geçmezse null döner (cümle kur sorgusu değilmiş).
/// </summary>
public static class RateNormalizer
{
    // temel sözcük → kod (nitelik yoksa varsayılan; null = nitelik şart)
    static readonly Dictionary<string, string?> Bases = new(StringComparer.Ordinal)
    {
        ["dolar"] = "usd", ["euro"] = "eur", ["avro"] = "eur", ["sterlin"] = "gbp", ["pound"] = "gbp", ["frank"] = "chf", ["frang"] = "chf",
        ["yen"] = "jpy", ["ruble"] = "rub", ["rubl"] = "rub", ["riyal"] = "sar", ["dirhem"] = "aed", ["yuan"] = "cny", ["manat"] = "azn",
        ["won"] = "krw", ["rupi"] = "pkr", ["dinar"] = null, ["kron"] = null, ["leyi"] = "ron", ["leva"] = "bgn",
        ["tl"] = "tl", ["tll"] = "tl", ["lira"] = "tl",
    };

    static readonly HashSet<string> Codes = new(StringComparer.Ordinal)
    {
        "usd", "eur", "gbp", "chf", "jpy", "aud", "cad", "dkk", "sek", "nok", "sar", "kwd", "rub", "cny", "ron", "bgn", "pkr", "qar", "krw", "azn", "aed", "try",
    };

    // nitelik + temel → kod
    static readonly Dictionary<(string Qualifier, string Base), string> Qualified = new()
    {
        [("kanada", "dolar")] = "cad", [("avustralya", "dolar")] = "aud", [("amerikan", "dolar")] = "usd", [("abd", "dolar")] = "usd",
        [("isvicre", "frank")] = "chf", [("isvicre", "frang")] = "chf", [("japon", "yen")] = "jpy", [("cin", "yuan")] = "cny", [("rus", "ruble")] = "rub",
        [("suudi", "riyal")] = "sar", [("katar", "riyal")] = "qar", [("kuveyt", "dinar")] = "kwd",
        [("danimarka", "kron")] = "dkk", [("isvec", "kron")] = "sek", [("norvec", "kron")] = "nok",
        [("bae", "dirhem")] = "aed", [("guney", "won")] = "krw", [("kore", "won")] = "krw", [("azerbaycan", "manat")] = "azn", [("pakistan", "rupi")] = "pkr",
        [("ingiliz", "sterlin")] = "gbp", [("turk", "lira")] = "tl",
    };

    // nitelik sözcükleri: atılır, yalnızca bir sonraki temel sözcüğe bakılırken kullanılır
    static readonly HashSet<string> Qualifiers = new(Qualified.Keys.Select(k => k.Qualifier).Concat(["birlesik", "arap", "emirlikleri", "abd", "rumen", "bulgar"]), StringComparer.Ordinal);

    // doldurma sözcükleri (soru kalıpları, "alış satış" gibi ayrıntılar: sağlayıcı ikisini de gösterir)
    static readonly HashSet<string> Fillers = new(StringComparer.Ordinal)
    {
        "kac", "ne", "nekadar", "kadar", "eder", "yapar", "yapiyor", "ediyor", "oldu", "olmus", "etti", "para", "kuru", "kurunu", "kurlari", "fiyati", "fiyat", "degeri", "deger",
        "karsiligi", "karsilik", "alis", "satis", "alim", "satim", "efektif", "banknot", "serbest", "piyasa", "piyasada", "merkez", "bankasi", "tcmb", "guncel", "canli",
        "simdi", "su", "an", "anki", "cevir", "cevirip", "cevirmek", "cevirici", "cevirsem", "bozdursam", "bozdurunca", "bozdurursam", "bak", "bakar", "misin", "mi", "mu",
        "soyler", "goster", "getir", "hesapla", "ogrenmek", "istiyorum", "lazim", "gore", "kurla", "kurdan", "olarak", "cinsinden", "ile", "ve", "bu", "tutar", "tutuyor",
        "parite", "paritesi", "capraz", "doviz", "bankalararasi", "gise", "kacti", "neydi", "idi", "bugunku", "dunku", "simdiki", "acaba", "var", "alirim", "satarsam",
        "elime", "gecer", "liraya", "to", "in", "bozdurma", "dolarla", "kc", "kdr", "nkdr",
        "ye", "ya", "yi", "yu", "e", "a", "ni", "nu", "dur", "dir", "bul", "ara", "sorgula", "sorgulama", "sorgu", "tarihli", "alemde", "gunun", "gunluk", "tum", "listele", "liste",
        "ziraat", "halkbank", "vakifbank", "garanti", "isbank", "akbank", "yapikredi", "denizbank", "kuveytturk", "albaraka", "bbva", "ing", "qnb", "teb", "banka", "bankasi", "bankanin", "bankalarin", "bankalar",
    };

    // sağlayıcının kendi anlayacağı sözcükler: olduğu gibi geçer
    static readonly HashSet<string> Passthrough = new(StringComparer.Ordinal)
    {
        "dun", "bugun", "kur", "kurlar", "dovizler", "ocak", "subat", "mart", "nisan", "mayis", "haziran", "temmuz", "agustos", "eylul", "ekim", "kasim", "aralik",
        "oca", "sub", "mar", "nis", "may", "haz", "tem", "agu", "eyl", "eki", "kas", "ara",
    };

    static readonly string[] Suffixes =
        ["larini", "lerini", "lari", "leri", "dan", "den", "tan", "ten", "nin", "nun", "yi", "yu", "ya", "ye", "ni", "nu", "in", "un", "la", "le", "i", "u", "a", "e"];

    static readonly string[] AllWords = [.. Bases.Keys, .. Fillers, .. Passthrough];

    /// <summary>Kur sorgusu gibi görünen cümleyi sade sorguya çevirir; kur sorgusu değilse null.</summary>
    public static string? Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 120) return null;
        var tokens = Tokenize(TurkishText.Fold(text.Trim()));
        if (tokens.Count == 0) return null;

        var amountAndDates = new List<string>();   // sıraları korunur
        var currencies = new List<string>();
        string? qualifier = null;
        bool sawListWord = false;

        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (char.IsAsciiDigit(token[0])) { amountAndDates.Add(token); continue; }
            if ((token is "bin" or "milyon") && amountAndDates.Count > 0 && TryScale(amountAndDates[^1], token == "bin" ? 1000m : 1_000_000m, out var scaled)) { amountAndDates[^1] = scaled; continue; }                        // tutar, gün, yıl, 03.02.2026
            if (Qualifiers.Contains(token) || Qualifiers.Contains(Stem(token, Qualifiers))) { qualifier = Stem(token, Qualifiers) is { Length: > 0 } q && Qualifiers.Contains(q) ? q : token; continue; }

            var resolved = Resolve(token);
            if (resolved is null) return null;                                                               // tanınmayan sözcük: kur sorgusu değil
            switch (resolved.Kind)
            {
                case Kind.Filler: if (resolved.Word is "kuru" or "kurlari" or "doviz" && Candidates(token).Contains(resolved.Word)) sawListWord = true; break; // yalnızca tam yazılmış liste sözcüğü ("kurabiye" bulanık eşleşip liste sorgusu olmasın)
                case Kind.Pair:
                    foreach (var pairCode in resolved.Word.Split(' '))
                    {
                        var pc = ResolveCode(pairCode, null);
                        if (pc is null) return null;
                        currencies.Add(pc);
                    }
                    break;
                case Kind.Pass: amountAndDates.Add(resolved.Word); break;
                case Kind.Currency:
                    var code = ResolveCode(resolved.Word, qualifier);
                    qualifier = null;
                    if (code is null) return null;
                    currencies.Add(code);
                    break;
            }
        }

        if (currencies.Count == 0)
        {
            // "döviz kurları", "kur": döviz yok ama liste isteği (yalnızca bu sözcüklerle ve tarihle)
            bool list = amountAndDates.Contains("kur") || amountAndDates.Contains("kurlar") || amountAndDates.Contains("dovizler") || sawListWord;
            if (!list) return null;
            amountAndDates.RemoveAll(x => x is "dovizler" or "kurlar");
            if (!amountAndDates.Contains("kur")) amountAndDates.Add("kur");
        }

        // TL yönü: "900 lirayı dolara çevir" → tl kaynak; "dolar kaç tl" → TL hedef (varsayılan, yazılmaz)
        var ordered = new List<string>();
        if (currencies.Count > 0)
        {
            if (currencies[0] == "tl" && currencies.Count > 1) ordered.Add("tl");
            foreach (var code in currencies.Skip(currencies[0] == "tl" && currencies.Count > 1 ? 1 : 0))
                if (code != "tl") ordered.Add(code);
            if (ordered.Count == 0) return null;                                                             // yalnızca "tl": döviz yok
            if (ordered.Count > 2) ordered = ordered.Take(2).ToList();
        }

        var query = string.Join(' ', amountAndDates.Concat(ordered));
        return ExchangeQuery.TryParse(query, out _) ? query : null;
    }

    static bool TryScale(string amount, decimal factor, out string scaled)
    {
        scaled = "";
        if (!decimal.TryParse(amount.Replace(".", "").Replace(",", "."), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var value)) return false;
        scaled = (value * factor).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace(".", ",");
        return true;
    }

    // ---- sözcük çözümleme

    enum Kind { Filler, Pass, Currency, Pair }
    sealed record Resolved(Kind Kind, string Word);

    static Resolved? Resolve(string token)
    {
        if (Codes.Contains(token)) return new Resolved(Kind.Currency, token == "try" ? "tl" : token);
        if (token.Length == 3)
        {
            // 3 harfli kod: yalnızca bitişik iki harfin yer değişimi ("gpb" → gbp) tolere edilir; başka tek harf hatası başka sözcüğe dönüşür
            foreach (var code in Codes)
                if (code[0] == token[0] && Fuzzy.Distance(token, code, 1) == 1 && SameLetters(token, code)) return new Resolved(Kind.Currency, code == "try" ? "tl" : code);
        }
        foreach (var candidate in Candidates(token))
        {
            if (Passthrough.Contains(candidate)) return new Resolved(Kind.Pass, candidate);
            if (Bases.ContainsKey(candidate)) return new Resolved(Kind.Currency, candidate);
            if (Fillers.Contains(candidate)) return new Resolved(Kind.Filler, candidate);
        }
        // bulanık: en yakın bilinen sözcük (para sözcükleri doldurmaya tercih edilir)
        foreach (var candidate in Candidates(token))
        {
            if (candidate.Length < 4) continue;
            var closest = FuzzyWord(candidate, Bases.Keys) ?? FuzzyWord(candidate, Fillers) ?? FuzzyWord(candidate, ["bugun", "dun"]);
            if (closest is null) continue;
            if (Bases.ContainsKey(closest)) return new Resolved(Kind.Currency, closest);
            if (Passthrough.Contains(closest)) return new Resolved(Kind.Pass, closest);
            return new Resolved(Kind.Filler, closest);
        }
        // bitişik yazım: "kactl", "eurokac"
        var glued = Segment(token);
        if (glued is { Count: > 0 })
        {
            Resolved? firstCurrency = null;
            var currencyParts = glued.Where(part => Bases.ContainsKey(part) || Codes.Contains(part)).ToList();
            if (currencyParts.Count >= 2) return new Resolved(Kind.Pair, string.Join(" ", currencyParts.Take(2).Select(c => c == "try" ? "tl" : c)));
            if (currencyParts.Count == 1) firstCurrency = new Resolved(Kind.Currency, currencyParts[0] == "try" ? "tl" : currencyParts[0]);
            return firstCurrency ?? new Resolved(Kind.Filler, glued[0]);
        }
        return null;
    }

    /// <summary>Yazım hatası tolere eder ama ilk harf aynı olmalı (ilk harf hatası nadirdir; "notlar" → "dolar" gibi yanlış eşleşmeleri keser).</summary>
    static string? FuzzyWord(string candidate, IEnumerable<string> words) => Fuzzy.Closest(candidate, words.Where(w => w[0] == candidate[0]));

    /// <summary>Sözcüğün kendisi, sonra ek soyulmuş biçimleri (uzun kök önce, iki tur): "yeni" → "yen", "tlye" → "tl".</summary>
    static IEnumerable<string> Candidates(string token)
    {
        yield return token;
        var collapsed = Collapse(token);
        if (collapsed != token) yield return collapsed;
        foreach (var first in Strips(token))
        {
            yield return first;
            foreach (var second in Strips(first)) yield return second;
        }
    }

    static IEnumerable<string> Strips(string word) =>
        Suffixes.Where(suffix => word.Length - suffix.Length >= 2 && word.EndsWith(suffix, StringComparison.Ordinal))
                .Select(suffix => word[..^suffix.Length]).Distinct().OrderByDescending(stem => stem.Length);
    /// <summary>Art arda tekrar eden aynı harfleri teke indirir ("yenn" → "yen", "dolarr" → "dolar"); hatalı çift harf yaygın bir yazım hatası.</summary>
    static string Collapse(string token)
    {
        var sb = new StringBuilder(token.Length);
        foreach (var c in token) if (sb.Length == 0 || sb[^1] != c) sb.Append(c);
        return sb.ToString();
    }

    static string Stem(string token, HashSet<string> vocabulary)
    {
        foreach (var candidate in Candidates(token)) if (vocabulary.Contains(candidate)) return candidate;
        return token;
    }

    static bool SameLetters(string a, string b) => a.OrderBy(c => c).SequenceEqual(b.OrderBy(c => c));

    static string? ResolveCode(string baseWord, string? qualifier)
    {
        if (baseWord is "usd" or "eur" or "gbp" or "chf" or "jpy" or "aud" or "cad" or "dkk" or "sek" or "nok" or "sar" or "kwd" or "rub" or "cny" or "ron" or "bgn" or "pkr" or "qar" or "krw" or "azn" or "aed" or "tl")
            return baseWord;
        if (qualifier is not null && Qualified.TryGetValue((qualifier, baseWord), out var q)) return q;
        return Bases.TryGetValue(baseWord, out var def) ? def : null;   // dinar/kron: nitelik yoksa belirsiz → null
    }

    /// <summary>Bitişik yazılmış ("dolarkactl") sözcüğü bilinen sözcüklere böler; bölünemezse null.</summary>
    static List<string>? Segment(string token)
    {
        if (token.Length < 5) return null;
        var best = new List<string>?[token.Length + 1];
        best[0] = [];
        for (int end = 1; end <= token.Length; end++)
            for (int start = Math.Max(0, end - 8); start < end; start++)
            {
                if (best[start] is null) continue;
                var part = token[start..end];
                if (part.Length >= 2 && (Bases.ContainsKey(part) || Codes.Contains(part) || Fillers.Contains(part) || Passthrough.Contains(part)))
                {
                    var candidate = new List<string>(best[start]!) { part };
                    if (best[end] is null || candidate.Count < best[end]!.Count) best[end] = candidate;
                }
            }
        return best[token.Length];
    }

    /// <summary>Rakam dizileri ("1.250,50", "03.02.2026"), harf dizileri ve bitişik "375euro" ayrılır; diğer karakterler ayraçtır.</summary>
    static List<string> Tokenize(string folded)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        void Flush() { if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); } }
        for (int i = 0; i < folded.Length; i++)
        {
            char c = folded[i];
            if (char.IsAsciiDigit(c))
            {
                if (sb.Length > 0 && !char.IsAsciiDigit(sb[0])) Flush();
                sb.Append(c);
            }
            else if ((c == '.' || c == ',') && sb.Length > 0 && char.IsAsciiDigit(sb[0]) && i + 1 < folded.Length && char.IsAsciiDigit(folded[i + 1])) sb.Append(c);
            else if (char.IsLetter(c))
            {
                if (sb.Length > 0 && char.IsAsciiDigit(sb[0])) Flush();
                sb.Append(c);
            }
            else Flush();
        }
        Flush();
        return tokens;
    }
}
