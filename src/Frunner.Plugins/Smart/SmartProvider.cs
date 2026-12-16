using Frunner.Core;
using Frunner.Launcher;
using Frunner.Launcher.Providers;
using Frunner.Plugins.Mail;

namespace Frunner.Plugins.Smart;

/// <summary>
/// Akıllı arama: kullanıcı önek yazmadan, doğal ve yazım hatalı cümleyle de doğru aracı bulur. Her sorguda:
///  - Kur: <see cref="RateNormalizer"/> cümleyi düzeltip kur sağlayıcısına verir ("dolr kaç tl" → "usd"). Kendi içinde doğrular: kur sorgusu değilse null.
///  - Hesap: <see cref="CalcNormalizer"/> ("125 çarpı 8" → "125*8").
///  - Mail: niyet sınıflandırıcısı mail diyorsa (olasılık ≥ eşik) cümleden içerik terimleri çıkarılıp mail araması yapılır ("ahmeten gelen maili bul" → "mail ahmet").
///  - Uygulama: kısa ad bulanık eşleştirilir ("excell", "outlok aç"); yalnızca gerçekten kurulu bir uygulama adına yakınsa sonuç verir.
/// Dosya ve "diğer" (web, sohbet) için bir şey yapılmaz: dosya araması zaten her sorguda çalışır, web satırı da koordinatörden gelir.
/// Üretilen sorgu orijinalle aynıysa o yolu atlar (zaten normal sağlayıcı cevap veriyor).
/// </summary>
public sealed class SmartProvider(
    IntentRouter router, IResultProvider rates, IResultProvider mail, AppCatalogProvider apps, IResultProvider calc,
    Func<bool>? enabled = null) : IResultProvider
{
    public const float MailThreshold = 0.6f;
    public const float AppThreshold = 0.5f;
    static readonly IReadOnlyList<LaunchResult> None = [];

    public async Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        if (enabled is not null && !enabled()) return None;
        var q = query.Trim();
        if (q.Length < 3 || q.Length > 160) return None;
        var folded = TurkishText.Fold(q);

        var results = new List<LaunchResult>();

        if (RateNormalizer.Normalize(q) is { } rateQuery && rateQuery != folded)
            results.AddRange(await rates.QueryAsync(rateQuery, ct));

        if (CalcNormalizer.Normalize(q) is { } expression && expression != q)
            results.AddRange(await calc.QueryAsync(expression, ct));

        var top = router.Top(q);
        if (top is { } t)
        {
            // mail: sınıflandırıcı mail diyor VE cümlede mail/arama sözcüğü var ("ahmet" tek başına değil, "ahmetten gelen mail"); "hazır değil/eşleşen yok" bilgi satırları taşınmaz
            var (terms, mailWord) = MailTerms.Analyze(q);
            if (t.Label == "mail" && t.Probability >= MailThreshold && mailWord && terms is not null && !MailProvider.IsMailQuery(q))
                results.AddRange((await mail.QueryAsync("mail " + terms, ct)).Where(r => r.Target.Length > 0));

            // uygulama: kısa ad ve kur/hesap değilse yazım hatalı ad aranır ("outlok", "excell"); "outlook" gibi adlar sınıflandırıcıda mail de sayıldığı için etikete bağlı değil
            if (t.Label is not ("rate" or "calc") && AppNames.Extract(q) is { Length: >= 4 } name && name.Split(' ').Length <= 3)
                results.AddRange(await apps.QueryFuzzyAsync(name, ct));
        }
        return results;
    }
}
