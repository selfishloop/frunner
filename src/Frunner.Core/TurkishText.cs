using System.Buffers;
using System.Text;

namespace Frunner.Core;

/// <summary>
/// Kültürden bağımsız katlama: küçük harfe çevirir ve Türkçe karakterleri aksansız
/// karşılığına indirir (İ/I/ı/i → i, ş → s, ğ → g, ç → c, ö → o, ü → u).
/// Karakter sayısı değişmez, bu yüzden katlanmış addaki konum orijinal adda da geçerlidir.
/// </summary>
public static class TurkishText
{
    public static string Fold(string s) => string.Create(s.Length, s, static (span, src) => Fold(src, span));

    public static void Fold(ReadOnlySpan<char> source, Span<char> destination)
    {
        for (int i = 0; i < source.Length; i++) destination[i] = Fold(source[i]);
    }

    public static char Fold(char c) => c switch
    {
        'İ' or 'I' or 'ı' or 'i' => 'i',
        'Ş' or 'ş' => 's',
        'Ğ' or 'ğ' => 'g',
        'Ç' or 'ç' => 'c',
        'Ö' or 'ö' => 'o',
        'Ü' or 'ü' => 'u',
        _ => char.ToLowerInvariant(c),
    };

    /// <summary>
    /// UTF-8 adı Fold(char) kurallarıyla katlar ve destination'a yazar; yazılan bayt sayısını döner.
    /// ASCII baytlar tabloyla, çok baytlı karakterler çözülüp katlanır. Katlanmış hâli orijinalinden
    /// uzun olan nadir karakterler ve geçersiz baytlar olduğu gibi kopyalanır: çıktı girdiden uzun olmaz.
    /// </summary>
    public static int FoldUtf8(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        int written = 0, i = 0;
        while (i < source.Length)
        {
            byte b = source[i];
            if (b < 0x80)
            {
                destination[written++] = AsciiFold[b];
                i++;
                continue;
            }
            if (Rune.DecodeFromUtf8(source[i..], out var rune, out int consumed) != OperationStatus.Done)
            {
                destination[written++] = b;
                i++;
                continue;
            }
            if (rune.IsBmp)
            {
                var folded = new Rune(Fold((char)rune.Value));
                if (folded.Utf8SequenceLength <= consumed)
                {
                    written += folded.EncodeToUtf8(destination[written..]);
                    i += consumed;
                    continue;
                }
            }
            source.Slice(i, consumed).CopyTo(destination[written..]);
            written += consumed;
            i += consumed;
        }
        return written;
    }

    static readonly byte[] AsciiFold = BuildAsciiFold();

    static byte[] BuildAsciiFold()
    {
        var table = new byte[128];
        for (int c = 0; c < 128; c++) table[c] = (byte)Fold((char)c);
        return table;
    }
}
