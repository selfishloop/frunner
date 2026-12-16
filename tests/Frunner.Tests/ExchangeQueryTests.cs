using Frunner.Plugins.Exchange;

namespace Frunner.Tests;

public class ExchangeQueryTests
{
    // ---- ExchangeQuery

    [Theory]
    [InlineData("usd", null, "USD", "TRY", false)]
    [InlineData("USD", null, "USD", "TRY", false)]
    [InlineData("100 usd", "100", "USD", "TRY", false)]
    [InlineData("100usd", "100", "USD", "TRY", false)]
    [InlineData("100 dolar", "100", "USD", "TRY", false)]
    [InlineData("1.234,50 euro", "1234.50", "EUR", "TRY", false)]
    [InlineData("1,5 eur", "1.5", "EUR", "TRY", false)]
    [InlineData("1234.5 gbp", "1234.5", "GBP", "TRY", false)]
    [InlineData("100 usd eur", "100", "USD", "EUR", false)]
    [InlineData("100 usd to eur", "100", "USD", "EUR", false)]
    [InlineData("100 usd -> tl", "100", "USD", "TRY", false)]
    [InlineData("100 tl usd", "100", "TRY", "USD", false)]
    [InlineData("100 try dolar", "100", "TRY", "USD", false)]
    [InlineData("$", null, "USD", "TRY", false)]
    [InlineData("50 €", "50", "EUR", "TRY", false)]
    [InlineData("sterlin", null, "GBP", "TRY", false)]
    [InlineData("kur", null, null, null, true)]
    [InlineData("Döviz", null, null, null, true)]
    public void TryParse_Accepts(string text, string? amount, string? from, string? to, bool list)
    {
        Assert.True(ExchangeQuery.TryParse(text, out var q));
        Assert.Equal(amount is null ? null : decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), q.Amount);
        Assert.Equal(from, q.From);
        Assert.Equal(to, q.To);
        Assert.Equal(list, q.List);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("excel")]
    [InlineData("hello world")]
    [InlineData("100")]
    [InlineData("100 tl")]            // TL'yi TL'ye çevirmenin anlamı yok
    [InlineData("usd usd usd")]
    [InlineData("100 usd xxxx")]
    [InlineData("12 + 3")]
    [InlineData("100 usd eur gbp")]
    [InlineData("kur 100")]
    [InlineData("1.2.3 usd")]
    public void TryParse_Rejects(string text) => Assert.False(ExchangeQuery.TryParse(text, out _));

    // ---- tarihli sorgu (bugün = 30.09.2026)

    static readonly DateOnly Today = new(2026, 9, 30);

    [Theory]
    [InlineData("29 eylül usd", 2026, 9, 29)]
    [InlineData("29 Eylül 2026 usd", 2026, 9, 29)]
    [InlineData("usd 29 eylül", 2026, 9, 29)]
    [InlineData("29.09.2026 usd", 2026, 9, 29)]
    [InlineData("29/09/2026 usd", 2026, 9, 29)]
    [InlineData("2026-09-29 usd", 2026, 9, 29)]
    [InlineData("29 eyl usd", 2026, 9, 29)]
    [InlineData("dün usd", 2026, 9, 29)]
    [InlineData("15 ekim usd", 2025, 10, 15)]          // yılsız ve bu yıl henüz gelmedi: geçen yıl
    [InlineData("1 ocak 2025 usd", 2025, 1, 1)]
    [InlineData("30 eylül usd kur", 2026, 9, 30)]      // bugün de tarihli sorgu: o gün GEÇERLİ kur
    public void TryParse_Dates(string text, int? year, int month, int day)
    {
        Assert.True(ExchangeQuery.TryParse(text, Today, out var q));
        Assert.Equal(year is null ? null : new DateOnly(year.Value, month, day), q.Date);
        Assert.Equal("USD", q.From);
    }

    [Fact]
    public void TryParse_DateWithAmountAndPair()
    {
        Assert.True(ExchangeQuery.TryParse("100 usd eur 29 eylül", Today, out var q));
        Assert.Equal((100m, "USD", "EUR", new DateOnly(2026, 9, 29)), (q.Amount, q.From, q.To, q.Date));
        Assert.True(ExchangeQuery.TryParse("29 eylül 100 usd", Today, out q)); // 29 gün, 100 tutar
        Assert.Equal((100m, new DateOnly(2026, 9, 29)), (q.Amount, q.Date));
    }

    [Fact]
    public void TryParse_ListWithDate()
    {
        Assert.True(ExchangeQuery.TryParse("kur 15 eylül", Today, out var q));
        Assert.True(q.List);
        Assert.Equal(new DateOnly(2026, 9, 15), q.Date);
    }

    [Theory]
    [InlineData("1 ekim 2026 usd")]     // yarın: henüz yayınlanmamış
    [InlineData("30 şubat usd")]        // geçersiz gün
    [InlineData("31.04.2026 usd")]
    [InlineData("29 eylül")]            // döviz yok
    [InlineData("29 eylül 29 ekim usd")]
    [InlineData("29.09.2026 29.08.2026 usd")]
    public void TryParse_RejectsBadDates(string text) => Assert.False(ExchangeQuery.TryParse(text, Today, out _));
}

public class ExchangeQueryDayMonthTests
{
    static readonly DateOnly Today = new(2026, 10, 5);

    [Theory]
    [InlineData("euro 23.03", 2026, 3, 23)]            // gün.ay: bu yıl
    [InlineData("23.03 euro", 2026, 3, 23)]            // sıra fark etmez
    [InlineData("usd 23/03", 2026, 3, 23)]
    [InlineData("dolar 1.12", 2025, 12, 1)]           // bu yıl henüz gelmemiş tarih: geçen yıl
    [InlineData("eur 05.10", 2026, 10, 5)]            // bugün
    public void DayMonthWithoutYear_IsADate(string input, int year, int month, int day)
    {
        Assert.True(ExchangeQuery.TryParse(input, Today, out var q));
        Assert.Equal(new DateOnly(year, month, day), q.Date);
        Assert.Null(q.Amount);
    }

    [Theory]
    [InlineData("12.50 euro", "12.50")]               // ay 50 geçersiz: tutar
    [InlineData("1.5 usd", "1.5")]                    // ay tek hane: tutar
    [InlineData("100.25 usd", "100.25")]              // gün 100 geçersiz: tutar
    [InlineData("5.75 eur", "5.75")]
    public void DecimalLikeNumbers_StayAmounts(string input, string amount)
    {
        Assert.True(ExchangeQuery.TryParse(input, Today, out var q));
        Assert.Equal(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), q.Amount);
        Assert.Null(q.Date);
    }

    [Fact]
    public void InvalidDayMonth_FallsBackToAmount()
    {
        Assert.True(ExchangeQuery.TryParse("euro 31.02", Today, out var q));   // 31 Şubat yok: tarih olamaz, uluslararası ondalık tutar olarak kalır
        Assert.Equal(31.02m, q.Amount);
        Assert.Null(q.Date);
    }
}
