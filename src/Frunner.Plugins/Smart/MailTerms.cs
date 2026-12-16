using Frunner.Core;

namespace Frunner.Plugins.Smart;

/// <summary>
/// Doğal mail cümlesinden mail araması için içerik terimlerini çıkarır: "ahmetten gelen son maili bul" → "ahmet".
/// Mail/arama/zaman sözcükleri atılır ("gelen", "maili", "bul", "dün", "okunmamış"), kalan içerik sözcükleri (kişi, konu) ek soyularak
/// kök önekine çevrilir. MailIndex kelime BAŞI eşleştirdiği için fazla soyma zararsızdır ("fatur" yine "faturası"yla eşleşir).
/// Hiç içerik terimi kalmazsa (ör. "okunmamış mailler") null: indeks tarihe/okundu bilgisine göre süzemez.
/// </summary>
public static class MailTerms
{
    // mail / arama / zaman / soru sözcükleri: içerik değil
    static readonly string[] Noise =
    [
        "mail", "mailler", "mailleri", "maillerim", "maili", "mailim", "mailimi", "maile", "mailde", "mailden", "mailin", "mailimde", "mailerim", "email", "emailler", "emaili",
        "eposta", "epostalar", "epostasi", "epostalari", "epostam", "epostayi", "epostada", "posta", "postasi", "postalar", "postam", "iletiler", "ileti", "iletileri", "mesaj", "mesajlar",
        "outlook", "outlookta", "outlooktan", "outlookun", "yazisma", "yazismalar", "yazismam", "yazismalarim", "yazismayi", "yazismalari", "kutusu", "kutusunda", "kutuda", "kutum", "kutumda",
        "gelen", "gelenler", "gelenlerde", "giden", "gidenler", "gidenlerde", "gonderilen", "gonderilenler", "gonderilenlerde", "gonderdigim", "gonderdigi", "gonderdikleri", "gonderdi", "gondermis",
        "gelmis", "geldi", "gelir", "atti", "attim", "attigim", "attigi", "atmis", "atan", "atilan", "yolladi", "yollamis", "yazdi", "yazmis", "yaziyor", "yazan", "cevap", "yanit", "yaniti", "cevabi",
        "okunmamis", "okunmamislar", "okunmus", "okundu", "okuduğum", "okudugum", "yildizli", "yildiza", "bul", "bulun", "ara", "arama", "arayin", "goster", "getir", "listele", "sirala", "ver", "bana", "benim", "benimle",
        "var", "mi", "mu", "kim", "kimden", "kime", "nerede", "hangi", "hangisi", "ne", "zaman", "son", "en", "tum", "butun", "hepsi", "bugun", "dun", "gecen", "hafta", "haftaki", "ay", "ayki", "yil", "bu",
        "aksam", "sabah", "gece", "ilk", "ikinci", "icin", "ile", "olan", "olanlar", "ekli", "ekinde", "ek", "eki", "konulu", "konusu", "konusunda", "konu", "ici", "icinde", "lazim", "bakar", "misin",
        "mi", "miyim", "attimi", "gonderdimi", "geldimi", "yazdimi", "var", "yok", "arsivde", "arsiv", "taslak", "taslakta", "taslaklar",
    ];

    static readonly HashSet<string> NoiseSet = new(Noise, StringComparer.Ordinal);

    // uzundan kısaya: en uzun eşleşen ek soyulur
    static readonly string[] Suffixes =
        ["lerinden", "larindan", "lerine", "larina", "lerini", "larini", "lerin", "larin", "leri", "lari", "dan", "den", "tan", "ten", "nin", "nun", "yla", "yle", "yi", "yu", "ya", "ye", "ni", "nu", "in", "un", "la", "le", "li", "i", "u", "a", "e"];

    /// <summary>İçerik terimleri (boşlukla ayrılmış, katlanmış) ya da hiç yoksa null.</summary>
    public static string? Extract(string text) => Analyze(text).Terms;

    /// <summary>
    /// Terimler + cümlede mail/arama niyeti sözcüğü ("mail", "gelen", "bul", "outlook"...) olup olmadığı. Tek başına yazılmış bir ad ("ahmet") mail niyeti
    /// taşımaz: sınıflandırıcı onu da mail sanabilir, bu yüzden akıllı yol mail aramasını yalnızca niyet sözcüğü varken yapar.
    /// </summary>
    public static (string? Terms, bool MailWord) Analyze(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 160) return (null, false);
        var terms = new List<string>();
        bool mailWord = false;
        foreach (var raw in Split(TurkishText.Fold(text.Trim())))
        {
            if (IsNoise(raw)) { mailWord = true; continue; }
            if (raw.Length < 3) continue;                       // "a", "ve", "ile": tek başına anlamsız
            terms.Add(Stem(raw));
        }
        return (terms.Count == 0 ? null : string.Join(' ', terms.Distinct()), mailWord);
    }

    static bool IsNoise(string token)
    {
        if (NoiseSet.Contains(token)) return true;
        var collapsed = Collapse(token);
        if (NoiseSet.Contains(collapsed)) return true;
        // yazım hatası: aynı harfle başlayan, 4+ harfli gürültü sözcüğüne yakın ("meil", "maiil", "gleen")
        if (token.Length >= 4)
            foreach (var word in Noise)
                if (word.Length >= 4 && word[0] == token[0] && Fuzzy.IsClose(token, word)) return true;
        return false;
    }

    /// <summary>
    /// Hâl/iyelik ekini bir kez soyar (en uzun ek önce, en az 3 harf kalır); 1-2 harfli ekler yalnızca 6+ harfli sözcükte ("ayse", "ihale" bozulmasın).
    /// "ahmetten" → "ahmet", "faturaları" → "fatura". Kök zaten kelime başı eşleşir, fazla soyma güvenli ama gereksiz kısaltma yanlış eşleşmeye açar.
    /// </summary>
    static string Stem(string word)
    {
        foreach (var suffix in Suffixes)
        {
            if (suffix.Length <= 2 && word.Length < 6) continue; // kısa ekler yalnızca 6+ harfli sözcükte: "ihale" (-le), "onayi" (-yi), "ayse" bozulmasın
            if (word.Length - suffix.Length >= 3 && word.EndsWith(suffix, StringComparison.Ordinal)) return word[..^suffix.Length];
        }
        return word;
    }
    static string Collapse(string token)
    {
        var chars = new List<char>(token.Length);
        foreach (var c in token) if (chars.Count == 0 || chars[^1] != c) chars.Add(c);
        return new string([.. chars]);
    }

    static IEnumerable<string> Split(string folded)
    {
        int start = -1;
        for (int i = 0; i <= folded.Length; i++)
        {
            bool word = i < folded.Length && (char.IsLetterOrDigit(folded[i]));
            if (word && start < 0) start = i;
            else if (!word && start >= 0) { yield return folded[start..i]; start = -1; }
        }
    }
}
