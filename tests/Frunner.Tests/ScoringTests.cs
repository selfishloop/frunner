using Frunner.Launcher;

namespace Frunner.Tests;

public class ScoringTests
{
    [Theory]
    [InlineData("Excel", "exc", 998)]                    // önek: 1000 - (5 - 3)
    [InlineData("Microsoft Edge", "edge", 790)]          // kelime başı: 800 - 10
    [InlineData("Notepad++", "pad", 596)]                // ortada: 600 - 4
    [InlineData("Visual Studio Code", "vsc", 700)]       // baş harfler
    [InlineData("Şartname_CNC.docx", "SART", 987)]       // Türkçe katlama + önek: 1000 - (17 - 4)
    [InlineData("Teklif_Karşılaştırma.xlsx", "teklif karsi", 981)] // 1000 - (25 - 6)
    public void Score_Matches(string name, string query, int expected) =>
        Assert.Equal(expected, Scoring.Score(name, query));

    [Theory]
    [InlineData("Excel", "word")]
    [InlineData("Excel", "")]
    [InlineData("Excel", "   ")]
    [InlineData("Teklif.xlsx", "teklif pdf")]            // ikinci terim yok
    [InlineData("Visual Studio Code", "xq")]             // ne içerir ne baş harf
    public void Score_NoMatch_IsMinusOne(string name, string query) =>
        Assert.Equal(-1, Scoring.Score(name, query));

    [Fact]
    public void Score_CamelCaseIsWordStart() =>
        Assert.Equal(800 - 2, Scoring.Score("MyReport", "report"));
}
