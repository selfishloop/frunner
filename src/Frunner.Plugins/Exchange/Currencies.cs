namespace Frunner.Plugins.Exchange;

/// <summary>TCMB'nin kur yayınladığı dövizler (EVDS TP.DK serileri): Türkçe adı ve kur birimi.</summary>
public static class Currencies
{
    static readonly (string Code, string Name, int Unit)[] Table =
    [
        ("USD", "ABD DOLARI", 1), ("EUR", "EURO", 1), ("GBP", "İNGİLİZ STERLİNİ", 1), ("CHF", "İSVİÇRE FRANGI", 1),
        ("JPY", "JAPON YENİ", 100), ("AUD", "AVUSTRALYA DOLARI", 1), ("CAD", "KANADA DOLARI", 1), ("DKK", "DANİMARKA KRONU", 1),
        ("SEK", "İSVEÇ KRONU", 1), ("NOK", "NORVEÇ KRONU", 1), ("SAR", "SUUDİ ARABİSTAN RİYALİ", 1), ("KWD", "KUVEYT DİNARI", 1),
        ("RUB", "RUS RUBLESİ", 1), ("CNY", "ÇİN YUANI", 1), ("RON", "RUMEN LEYİ", 1), ("BGN", "BULGAR LEVASI", 1),
        ("PKR", "PAKİSTAN RUPİSİ", 1), ("QAR", "KATAR RİYALİ", 1), ("KRW", "GÜNEY KORE WONU", 1), ("AZN", "AZERBAYCAN MANATI", 1),
        ("AED", "BAE DİRHEMİ", 1),
    ];

    public static IReadOnlyList<string> Codes { get; } = [.. Table.Select(t => t.Code)];

    public static string NameOf(string code) => Table.FirstOrDefault(t => t.Code == code).Name ?? code;

    /// <summary>EVDS kurunun kaç birim için olduğu (JPY: 100).</summary>
    public static int UnitOf(string code) => Table.FirstOrDefault(t => t.Code == code) is { Unit: > 0 } t ? t.Unit : 1;
}
