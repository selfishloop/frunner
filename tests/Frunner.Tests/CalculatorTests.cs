using System.Globalization;
using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Tests;

public class CalculatorTests
{
    [Theory]
    [InlineData("1250 * 1,2 + 340", "1840")]
    [InlineData("1.250,5+0,5", "1251")]
    [InlineData("1.250*2", "2500")]
    [InlineData("1.5*2", "3")]
    [InlineData("(2+3)*4", "20")]
    [InlineData("-3+5", "2")]
    [InlineData("2^10", "1024")]
    [InlineData("2^-1", "0.5")]
    [InlineData("1000*18%", "180")]
    [InlineData("%50*10", "5")]
    [InlineData("10 × 3 ÷ 2", "15")]
    [InlineData("7/2", "3.5")]
    [InlineData("2^3^2", "512")]
    [InlineData("=0,1+0,2", "0.3")]
    public void TryEvaluate_Computes(string expression, string expected)
    {
        Assert.True(Calculator.TryEvaluate(expression, out var value));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("10/0")]
    [InlineData("2^1000")]
    [InlineData("")]
    [InlineData("=")]
    [InlineData("(1+2")]
    [InlineData("1++")]
    [InlineData("abc")]
    [InlineData("1,2,3")]
    [InlineData("99999999999999999999999999999*99999999999")]
    public void TryEvaluate_Rejects(string expression) =>
        Assert.False(Calculator.TryEvaluate(expression, out _));

    [Fact]
    public void TryEvaluate_TooLong_Rejects() =>
        Assert.False(Calculator.TryEvaluate(string.Join("+", Enumerable.Repeat("1", 150)), out _));

    [Theory]
    [InlineData("1840", "1.840")]
    [InlineData("1533.333333333333", "1.533,3333333333")]
    [InlineData("-1234567.5", "-1.234.567,5")]
    [InlineData("0.5", "0,5")]
    [InlineData("0", "0")]
    public void Format_UsesTurkishSeparators(string value, string expected) =>
        Assert.Equal(expected, Calculator.Format(decimal.Parse(value, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("1+2", true)]
    [InlineData("=5", true)]
    [InlineData("3 - 2", true)]
    [InlineData("2026", false)]
    [InlineData("-5", false)]
    [InlineData("Q4-2026", false)]
    [InlineData("teklif", false)]
    [InlineData("(3)", false)]
    [InlineData("2024-01-15", false)]   // tarih: dosya araması kalmalı
    [InlineData("12-345", false)]       // parça/sipariş numarası
    [InlineData("=12-345", true)]       // = ile zorlanabilir
    [InlineData("12-5*2", true)]
    public void LooksLikeExpression(string query, bool expected) =>
        Assert.Equal(expected, Calculator.LooksLikeExpression(query));

    [Fact]
    public async Task Provider_ReturnsResultWithVatLine()
    {
        var results = await new CalculatorProvider().QueryAsync("1250 * 1,2 + 340", CancellationToken.None);
        var r = Assert.Single(results);
        Assert.Equal(ResultKind.Calculation, r.Kind);
        Assert.Equal("= 1.840", r.Title);
        Assert.Equal("1.840", r.Target);
        Assert.Equal("KDV %20 ekle: 2.208 · KDV'yi çıkar: 1.533,33", r.Subtitle);
    }

    [Theory]
    [InlineData("teklif")]
    [InlineData("10/0")]
    [InlineData("=")]
    public async Task Provider_NoResult(string query) =>
        Assert.Empty(await new CalculatorProvider().QueryAsync(query, CancellationToken.None));

    [Fact]
    public async Task Provider_HugeValue_StillReturnsResult() => // KDV çarpımı taşsa da sonuç kaybolmaz
        Assert.Single(await new CalculatorProvider().QueryAsync("=79228162514264337593543950335", CancellationToken.None));
}
