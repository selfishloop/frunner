using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Frunner.Core;

/// <summary>
/// Arayüz dili, canlı değişir. Anahtar = Türkçe metnin kendisi: <c>Loc.T("Aç")</c> Türkçede aynen döner, diğer dillerde o dilin sözlüğünden
/// gelir; orada yoksa English, o da yoksa Türkçe kalır (testler her çağrının her sözlükte karşılığı olduğunu doğrular). Biçimli metin:
/// <c>Loc.F("{0} sonuç", n)</c>. Native AOT uyumlu: yansıma/kaynak çözümleyici yok, düz sözlük (yalnız kullanılan dil kurulur).
/// Dil ayarı: "auto" (Windows arayüz dili; desteklenmiyorsa English) ya da <see cref="Languages"/> kodlarından biri.
/// </summary>
public static partial class Loc
{
    static volatile string _code = "tr";
    static readonly Lock Gate = new();

    /// <summary>Seçilebilen diller, kendi adlarıyla; LangId = Windows birincil dil kimliği.</summary>
    public static readonly IReadOnlyList<(string Code, string Name, int LangId)> Languages =
    [
        ("tr", "Türkçe", 0x1F), ("en", "English", 0x09), ("de", "Deutsch", 0x07), ("fr", "Français", 0x0C),
        ("es", "Español", 0x0A), ("it", "Italiano", 0x10), ("pt", "Português", 0x16), ("ru", "Русский", 0x19),
    ];

    public static bool IsTurkish => _code == "tr";
    public static string Code => _code;

    /// <summary>Dil değişince (canlı güncelleme için).</summary>
    public static event Action? Changed;

    /// <summary>Ayar değerini ("auto" ya da dil kodu) çözer ve etkinleştirir; değiştiyse <see cref="Changed"/> tetiklenir.</summary>
    public static void Set(string? setting)
    {
        var code = Resolve(setting);
        lock (Gate)
        {
            if (code == _code) return;
            _code = code;
        }
        Changed?.Invoke();
    }

    public static string Resolve(string? setting)
    {
        var wanted = setting?.ToLowerInvariant();
        foreach (var l in Languages)
            if (l.Code == wanted) return l.Code;
        return SystemUiLanguage();
    }

    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();

    static string SystemUiLanguage()
    {
        try
        {
            int primary = GetUserDefaultUILanguage() & 0x3FF;
            foreach (var l in Languages)
                if (l.LangId == primary) return l.Code;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return "en";
    }

    static Dictionary<string, string> TableFor(string code) => code switch
    {
        "de" => German,
        "fr" => French,
        "es" => Spanish,
        "it" => Italian,
        "pt" => Portuguese,
        "ru" => Russian,
        _ => English,
    };

    // ---- metin

    public static string T(string turkish)
    {
        var code = _code;
        if (code == "tr") return turkish;
        if (TableFor(code).TryGetValue(turkish, out var text) || English.TryGetValue(turkish, out text)) return text;
        lock (Gate) return Extra.TryGetValue(turkish, out text) ? text : turkish;
    }

    // Çalışma zamanında kaydedilen çiftler (veri tablolarındaki adlar: sistem araçları gibi); Retranslate saklı başlıkları çevirebilsin diye.
    static readonly Dictionary<string, string> Extra = new(StringComparer.Ordinal);
    static readonly Dictionary<string, string> ExtraReverse = new(StringComparer.Ordinal);

    public static void Register(string turkish, string english)
    {
        lock (Gate) { Extra[turkish] = english; ExtraReverse[english] = turkish; }
    }

    public static string F(string turkishFormat, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(turkishFormat), args);

    /// <summary>
    /// Saklanmış (başka dilde yazılmış olabilecek) bir metni şimdiki dile çevirir: kullanım geçmişindeki "Uygulama" / "App" gibi.
    /// " · " ile ayrılmış parçalar tek tek ele alınır; tanınmayan parça olduğu gibi kalır.
    /// </summary>
    public static string Retranslate(string stored)
    {
        if (string.IsNullOrEmpty(stored)) return stored;
        var parts = stored.Split(" · ");
        for (int i = 0; i < parts.Length; i++)
        {
            string? turkish;
            if (English.ContainsKey(parts[i])) parts[i] = T(parts[i]);
            else if (Reverse.Value.TryGetValue(parts[i], out turkish)) parts[i] = T(turkish);
            else
            {
                lock (Gate) turkish = Extra.ContainsKey(parts[i]) ? parts[i] : ExtraReverse.GetValueOrDefault(parts[i]);
                if (turkish is not null) parts[i] = T(turkish);
            }
        }
        return string.Join(" · ", parts);
    }

    static readonly Lazy<Dictionary<string, string>> Reverse = new(() =>
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var language in Languages) // saklı metin herhangi bir dilde yazılmış olabilir
            if (language.Code != "tr")
                foreach (var (tr, text) in TableFor(language.Code)) map.TryAdd(text, tr);
        return map;
    });

    // ---- sayı ve tarih biçimleri (Türkçe: 1.234,56 · English: 1,234.56 · Français/Русский: 1 234,56)

    /// <summary>Testler için: bir dilin sözlüğünün tamamı.</summary>
    internal static IReadOnlyDictionary<string, string> Table(string code) => TableFor(code);
    internal static IReadOnlyDictionary<string, string> EnglishTable => English;

    static char GroupSeparator => _code switch { "en" => ',', "fr" or "ru" => '\u00A0', _ => '.' };
    static char DecimalSeparator => _code == "en" ? '.' : ',';
    static string DayMonthPattern => _code is "fr" or "es" or "it" or "pt" ? "dd'/'MM" : "dd.MM";
    static string FullDatePattern => _code == "en" ? "yyyy-MM-dd" : DayMonthPattern + (_code is "fr" or "es" or "it" or "pt" ? "'/'yyyy" : ".yyyy");

    public static string Integer(long value)
    {
        var digits = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
        var grouped = Group(digits);
        return value < 0 ? "-" + grouped : grouped;
    }

    /// <summary>En çok 10 ondalık, sondaki sıfırlar atılır, binlik ayıraçlı.</summary>
    public static string Number(decimal value)
    {
        var invariant = Math.Round(value, 10).ToString("0.##########", CultureInfo.InvariantCulture);
        bool negative = invariant.StartsWith('-');
        if (negative) invariant = invariant[1..];
        var parts = invariant.Split('.');
        var result = parts.Length > 1 ? Group(parts[0]) + DecimalSeparator + parts[1] : Group(parts[0]);
        return negative ? "-" + result : result;
    }

    /// <summary>Sabit ondalık; group=false: bu dilin yapıştırılabilir biçimi (binlik yok).</summary>
    public static string Fixed(decimal value, int decimals, bool group)
    {
        var text = Math.Round(value, decimals, MidpointRounding.AwayFromZero).ToString("F" + decimals, CultureInfo.InvariantCulture);
        var parts = text.Split('.');
        var integer = group ? Group(parts[0].TrimStart('-')) : parts[0].TrimStart('-');
        var sign = parts[0].StartsWith('-') ? "-" : "";
        return sign + (parts.Length > 1 ? integer + DecimalSeparator + parts[1] : integer);
    }

    static string Group(string digits)
    {
        var sb = new StringBuilder(digits.Length + digits.Length / 3);
        for (int i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % 3 == 0) sb.Append(GroupSeparator);
            sb.Append(digits[i]);
        }
        return sb.ToString();
    }

    /// <summary>Türkçe: 24.09 / 24.09.2026 · English: Sep 24 / Sep 24, 2026 (belirsiz ay-gün sırası yok) · Français: 24/09.</summary>
    public static string ShortDate(DateOnly date, bool withYear) =>
        date.ToString(_code == "en" ? (withYear ? "MMM d, yyyy" : "MMM d") : (withYear ? FullDatePattern : DayMonthPattern), CultureInfo.InvariantCulture);

    /// <summary>Türkçe: 24.09.2026 14:05 · English: 2026-09-24 14:05.</summary>
    public static string DateTimeText(DateTime value) => value.ToString(FullDatePattern + " HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Türkçe: 24.09.2026 · English: 2026-09-24.</summary>
    public static string DateText(DateTime value) => value.ToString(FullDatePattern, CultureInfo.InvariantCulture);
}
