using Frunner.Core.Intent;

namespace Frunner.IntentLab;

/// <summary>
/// Eğitim cümlelerinden gerçekçi yazım hatalı kopyalar üretir (yalnızca eğitimde; sınama kümelerine dokunulmaz):
/// harf düşmesi, yer değiştirme, harf tekrarı, Türkçe Q klavyede komşu tuşa kayma, sözcükleri bitiştirme.
/// Her etiket için uygulanır; yoksa model "yazım hatası = araç" gibi yanlış bir ipucu öğrenirdi.
/// </summary>
static class Typos
{
    // Türkçe Q klavye satırları; komşuluk: aynı satırda ±1 ve alt/üst satırda aynı hizadaki tuşlar
    static readonly string[] Rows = ["qwertyuıopğü", "asdfghjklşi", "zxcvbnmöç"];
    static readonly Dictionary<char, string> Neighbors = BuildNeighbors();

    static Dictionary<char, string> BuildNeighbors()
    {
        var map = new Dictionary<char, HashSet<char>>();
        for (int r = 0; r < Rows.Length; r++)
            for (int c = 0; c < Rows[r].Length; c++)
            {
                var set = new HashSet<char>();
                if (c > 0) set.Add(Rows[r][c - 1]);
                if (c + 1 < Rows[r].Length) set.Add(Rows[r][c + 1]);
                foreach (int rr in new[] { r - 1, r + 1 })
                    if (rr >= 0 && rr < Rows.Length)
                        foreach (int cc in new[] { c, c + 1 })
                            if (cc < Rows[rr].Length) set.Add(Rows[rr][cc]);
                map[Rows[r][c]] = set;
            }
        return map.ToDictionary(kv => kv.Key, kv => new string(kv.Value.ToArray()));
    }

    /// <summary>Her örnek için `variants` kadar hatalı kopya; hata üretilemeyen (kısa/rakamlı) cümleler atlanır.</summary>
    public static List<IntentExample> Augment(IReadOnlyList<IntentExample> source, Random rng, Func<string, int> variantsFor)
    {
        var result = new List<IntentExample>();
        foreach (var example in source)
        {
            for (int v = 0; v < variantsFor(example.Label); v++)
            {
                var typo = Corrupt(example.Text, rng);
                if (typo != example.Text) result.Add(new IntentExample(typo, example.Label));
            }
        }
        return result;
    }

    public static string Corrupt(string text, Random rng)
    {
        var words = text.Split(' ');
        var candidates = Enumerable.Range(0, words.Length).Where(i => words[i].Length >= 4 && words[i].Any(char.IsLetter)).ToList();
        if (candidates.Count == 0) return text;

        int errors = rng.NextDouble() < 0.35 ? 2 : 1;
        for (int e = 0; e < errors; e++)
        {
            int index = candidates[rng.Next(candidates.Count)];
            var word = words[index];
            int p = rng.Next(1, word.Length - 1);
            switch (rng.Next(6))
            {
                case 0: word = word.Remove(p, 1); break;                                                  // harf düşmesi
                case 1: word = word[..p] + word[p + 1] + word[p] + word[(p + 2)..]; break;                // yer değiştirme (p+1 < Length)
                case 2: word = word.Insert(p, word[p].ToString()); break;                                 // harf tekrarı
                case 3: word = Neighbor(word, p, rng); break;                                             // komşu tuş
                case 4: word = word.Remove(word.Length - 1); break;                                       // son harf yok
                default: word = word.Insert(word.Length, word[^1].ToString()); break;                     // son harf tekrarı
            }
            words[index] = word;
        }
        var corrupted = string.Join(' ', words);
        if (rng.NextDouble() < 0.12 && corrupted.Contains(' ') && !corrupted.Any(char.IsDigit))
        {
            int space = rng.Next(corrupted.Count(c => c == ' '));
            int at = -1;
            for (int i = 0, seen = 0; i < corrupted.Length; i++)
                if (corrupted[i] == ' ' && seen++ == space) { at = i; break; }
            if (at > 0) corrupted = corrupted.Remove(at, 1);                                              // iki sözcük bitişik
        }
        return corrupted;
    }

    static string Neighbor(string word, int p, Random rng)
    {
        var lower = char.ToLowerInvariant(word[p]);
        if (!Neighbors.TryGetValue(lower, out var options) || options.Length == 0) return word;
        return word[..p] + options[rng.Next(options.Length)] + word[(p + 1)..];
    }
}
