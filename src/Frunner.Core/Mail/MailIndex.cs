using System.Text;

namespace Frunner.Core.Mail;

/// <summary>Outlook'tan okunan bir mail (yalnızca arama için gereken alanlar). Body: gövdenin ilk bölümü.</summary>
public sealed record MailEntry(string EntryId, DateTime Received, string From, string Subject, string Body);

public readonly record struct MailHit(string EntryId, DateTime Received, string From, string Subject, int Score);

/// <summary>
/// Bellekte duran mail indeksi: dosyanın baytları olduğu gibi tutulur, her kaydın alanları (EntryID, gönderen, konu, katlanmış arama metni)
/// ofset/uzunlukla gösterilir; mail başına dizge nesnesi yoktur. Arama kelime başı eşleştirir (Türkçe katlamalı); tüm sözcükler
/// konu/gönderen/gövdeden birinde bulunmalı. Konu eşleşmesi gönderen eşleşmesinden, o da gövdeden önce; eşitlikte yeni mail önde.
/// </summary>
public sealed partial class MailIndex
{
    const int Fields = 4; // 0 EntryID (ikili), 1 gönderen, 2 konu, 3 arama metni (katlanmış: gönderen\x01konu\x01gövde)
    const byte Sep = 1;

    readonly byte[] _data;
    readonly int[] _off, _len;
    readonly long[] _ticks;

    public int Count => _ticks.Length;
    public DateTime BuiltUtc { get; }

    MailIndex(byte[] data, int[] off, int[] len, long[] ticks, DateTime builtUtc)
    {
        _data = data; _off = off; _len = len; _ticks = ticks; BuiltUtc = builtUtc;
    }

    // ---- arama

    public IReadOnlyList<MailHit> Search(string query, int max = 8)
    {
        var tokens = query.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => Encoding.UTF8.GetBytes(TurkishText.Fold(t))).ToArray();
        if (tokens.Length == 0 || tokens.Sum(t => t.Length) < 2) return [];

        // En iyi `max` sonuç: eşleşen binlerce mail olsa da tam sıralama yok, küçük dizide araya ekleme
        var top = new (int Score, long Ticks, int Row)[max];
        int n = 0;
        for (int i = 0; i < _ticks.Length; i++)
        {
            int score = Match(i, tokens);
            if (score == 0) continue;
            if (n == max && !Better(score, _ticks[i], top[n - 1])) continue;
            int pos = n < max ? n++ : n - 1;
            while (pos > 0 && Better(score, _ticks[i], top[pos - 1])) { top[pos] = top[pos - 1]; pos--; }
            top[pos] = (score, _ticks[i], i);
        }

        var hits = new List<MailHit>(n);
        for (int k = 0; k < n; k++)
        {
            var (score, ticks, row) = top[k];
            hits.Add(new MailHit(Convert.ToHexString(Field(row, 0)), new DateTime(ticks), Utf8(row, 1), Utf8(row, 2), score));
        }
        return hits;
    }

    static bool Better(int score, long ticks, (int Score, long Ticks, int Row) other) =>
        score != other.Score ? score > other.Score : ticks > other.Ticks;

    ReadOnlySpan<byte> Field(int row, int f) => _data.AsSpan(_off[row * Fields + f], _len[row * Fields + f]);
    string Utf8(int row, int f) => Encoding.UTF8.GetString(Field(row, f));

    /// <summary>0: eşleşmedi. Aksi: sözcük başına konu 30, gönderen 20, gövde 10 puan (tüm sözcükler bulunmalı).</summary>
    int Match(int row, byte[][] tokens)
    {
        var text = Field(row, 3);
        int s1 = text.IndexOf(Sep);
        if (s1 < 0) return 0;
        int s2 = text[(s1 + 1)..].IndexOf(Sep);
        if (s2 < 0) return 0;
        s2 += s1 + 1;
        var from = text[..s1];
        var subject = text[(s1 + 1)..s2];
        var body = text[(s2 + 1)..];

        int score = 0;
        foreach (var t in tokens)
        {
            if (WordStart(subject, t)) score += 30;
            else if (WordStart(from, t)) score += 20;
            else if (WordStart(body, t)) score += 10;
            else return 0;
        }
        return score;
    }

    static bool WordStart(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> token)
    {
        int from = 0;
        while (from <= haystack.Length - token.Length)
        {
            int i = haystack[from..].IndexOf(token);
            if (i < 0) return false;
            i += from;
            if (i == 0 || !IsWordByte(haystack[i - 1])) return true;
            from = i + 1;
        }
        return false;
    }

    static bool IsWordByte(byte b) => b >= 0x80 || (b >= (byte)'0' && b <= (byte)'9') || (b >= (byte)'a' && b <= (byte)'z') || (b >= (byte)'A' && b <= (byte)'Z');
}
