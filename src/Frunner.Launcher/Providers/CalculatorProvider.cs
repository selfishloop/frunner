using Frunner.Core;

namespace Frunner.Launcher.Providers;

/// <summary>İfadeyi hesaplar; sonuç her zaman listenin en üstünde (Score çok yüksek). Enter sonucu kopyalar.</summary>
public sealed class CalculatorProvider : IResultProvider
{
    public const int Score = 1_000_000;
    static readonly IReadOnlyList<LaunchResult> None = [];

    public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        if (!Calculator.LooksLikeExpression(query) || !Calculator.TryEvaluate(query, out var value))
            return Task.FromResult(None);

        var text = Calculator.Format(value);
        string vatLine;
        try
        {
            var withVat = Calculator.Format(Math.Round(value * 1.2m, 2));
            var withoutVat = Calculator.Format(Math.Round(value / 1.2m, 2));
            vatLine = Loc.F("KDV %20 ekle: {0} · KDV'yi çıkar: {1}", withVat, withoutVat);
        }
        catch (OverflowException) { vatLine = Loc.T("Sonucu kopyala"); } // decimal sınırında KDV satırı yok, sonuç kalır
        IReadOnlyList<LaunchResult> result =
            [new LaunchResult(ResultKind.Calculation, "= " + text, vatLine, text, Score)];
        return Task.FromResult(result);
    }
}
