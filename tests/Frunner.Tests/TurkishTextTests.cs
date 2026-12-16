using System.Text;
using Frunner.Core;

namespace Frunner.Tests;

public class TurkishTextTests
{
    [Theory]
    [InlineData("İSTANBUL", "istanbul")]
    [InlineData("ıIiİ", "iiii")]
    [InlineData("Şartname.docx", "sartname.docx")]
    [InlineData("Ölçüm Ğüç", "olcum guc")]
    [InlineData("VS Code", "vs code")]
    public void Fold_MapsTurkishAndCase(string input, string expected) =>
        Assert.Equal(expected, TurkishText.Fold(input));

    [Fact]
    public void Fold_PreservesLength_ForSurrogatesAndLongNames()
    {
        var input = "😀Rapor_" + new string('Ş', 300);
        var folded = TurkishText.Fold(input);
        Assert.Equal(input.Length, folded.Length);
        Assert.StartsWith("😀rapor_", folded);
    }

    [Fact]
    public void Fold_Span_WritesIntoDestination()
    {
        Span<char> dst = stackalloc char[5];
        TurkishText.Fold("ÇAĞRI", dst);
        Assert.Equal("cagri", dst.ToString());
    }

    [Theory]
    [InlineData("İSTANBUL.TXT", "istanbul.txt")]
    [InlineData("Şartname Ölçüm.docx", "sartname olcum.docx")]
    [InlineData("ÇAĞRI ıI", "cagri ii")]
    [InlineData("😀 Rapor", "😀 rapor")]
    [InlineData("ÆON", "æon")]
    [InlineData("Ⱥ", "Ⱥ")] // küçüğü (U+2C65) 3 bayt, orijinal 2 bayt: olduğu gibi kalır
    public void FoldUtf8_MatchesCharFold(string input, string expected)
    {
        var source = Encoding.UTF8.GetBytes(input);
        var destination = new byte[source.Length];
        int written = TurkishText.FoldUtf8(source, destination);
        Assert.Equal(expected, Encoding.UTF8.GetString(destination, 0, written));
    }

    [Fact]
    public void FoldUtf8_InvalidBytes_CopiedAsIs()
    {
        byte[] source = [0x41, 0xFF, 0x42];
        var destination = new byte[3];
        Assert.Equal(3, TurkishText.FoldUtf8(source, destination));
        Assert.Equal([0x61, 0xFF, 0x62], destination);
    }
}
