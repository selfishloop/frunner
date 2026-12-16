using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Frunner.Core;

/// <summary>
/// Arayüz dili (Türkçe / English), canlı değişir. Anahtar = Türkçe metnin kendisi: <c>Loc.T("Aç")</c> Türkçede aynen döner, İngilizcede sözlükten
/// ("Open"). Sözlükte olmayan metin Türkçe kalır (testler her çağrının sözlükte karşılığı olduğunu doğrular). Biçimli metin: <c>Loc.F("{0} sonuç", n)</c>.
/// Native AOT uyumlu: yansıma/kaynak çözümleyici yok, düz sözlük.
/// Dil ayarı: "auto" (Windows arayüz dili; Türkçe ise Türkçe, değilse English), "tr", "en".
/// </summary>
public static partial class Loc
{
    static volatile bool _turkish = true;
    static readonly Lock Gate = new();

    public static bool IsTurkish => _turkish;
    public static string Code => _turkish ? "tr" : "en";

    /// <summary>Dil değişince (canlı güncelleme için).</summary>
    public static event Action? Changed;

    /// <summary>Ayar değerini ("auto"/"tr"/"en") çözer ve etkinleştirir; değiştiyse <see cref="Changed"/> tetiklenir.</summary>
    public static void Set(string? setting)
    {
        bool turkish = Resolve(setting) == "tr";
        lock (Gate)
        {
            if (turkish == _turkish) return;
            _turkish = turkish;
        }
        Changed?.Invoke();
    }

    public static string Resolve(string? setting) => setting?.ToLowerInvariant() switch
    {
        "tr" => "tr",
        "en" => "en",
        _ => SystemUiIsTurkish() ? "tr" : "en",
    };

    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();

    static bool SystemUiIsTurkish()
    {
        try { return (GetUserDefaultUILanguage() & 0x3FF) == 0x1F; } // birincil dil kimliği 0x1F = Türkçe
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    // ---- metin

    public static string T(string turkish)
    {
        if (_turkish) return turkish;
        if (English.TryGetValue(turkish, out var en)) return en;
        lock (Gate) return Extra.TryGetValue(turkish, out en) ? en : turkish;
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
        foreach (var (tr, en) in English) map.TryAdd(en, tr);
        return map;
    });

    // ---- sayı ve tarih biçimleri (Türkçe: 1.234,56 · English: 1,234.56)

    /// <summary>Testler için: sözlüğün tamamı.</summary>
    internal static IReadOnlyDictionary<string, string> EnglishTable => English;

    static char GroupSeparator => _turkish ? '.' : ',';
    static char DecimalSeparator => _turkish ? ',' : '.';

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

    /// <summary>Türkçe: 24.09 / 24.09.2026 · English: Sep 24 / Sep 24, 2026 (belirsiz ay-gün sırası yok).</summary>
    public static string ShortDate(DateOnly date, bool withYear) => _turkish
        ? date.ToString(withYear ? "dd.MM.yyyy" : "dd.MM", CultureInfo.InvariantCulture)
        : date.ToString(withYear ? "MMM d, yyyy" : "MMM d", CultureInfo.InvariantCulture);

    /// <summary>Türkçe: 24.09.2026 14:05 · English: 2026-09-24 14:05.</summary>
    public static string DateTimeText(DateTime value) => _turkish
        ? value.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)
        : value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Türkçe: 24.09.2026 · English: 2026-09-24.</summary>
    public static string DateText(DateTime value) => _turkish
        ? value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
        : value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
