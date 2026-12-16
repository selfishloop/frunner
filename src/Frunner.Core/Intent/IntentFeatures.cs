namespace Frunner.Core.Intent;

/// <summary>
/// Cümleden özellik (feature) listesi çıkarır; hazır kütüphane yok, her şey burada. Türkçe katlama (<see cref="TurkishText"/>) sonrası:
/// - sözcükler ("w:fatura"), rakam dizileri "#" olur (her sayı aynı özellik),
/// - ardışık sözcük çiftleri ("b:gelen_fatura"),
/// - sözcük başı ("p4:fatu", "p5:fatur"): Türkçe ekler (faturaları, faturadan) kökü değiştirmez, ön ek eşleşir,
/// - sözcük içi karakter parçaları 3-5 ("c:atu"): yazım hatasına ve ek farklarına dayanıklılık,
/// - işaret ve biçim bayrakları: işlem işareti, para simgesi, '@', yüzde, dosya uzantısı, ünlem/soru, kısa/uzun cümle.
/// Aynı özellik bir cümlede bir kez sayılır.
/// </summary>
public static class IntentFeatures
{
    public static HashSet<string> Extract(string text)
    {
        var features = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return features;

        var folded = TurkishText.Fold(text.Trim());
        var words = new List<string>();
        int i = 0;
        while (i < folded.Length)
        {
            char c = folded[i];
            if (char.IsLetterOrDigit(c))
            {
                int start = i;
                bool allDigits = true;
                while (i < folded.Length && char.IsLetterOrDigit(folded[i])) { allDigits &= char.IsDigit(folded[i]); i++; }
                var word = allDigits ? "#" : folded.Substring(start, i - start);
                // "2026xlsx" gibi bitişik: yine tek sözcük; yalnızca saf rakam dizisi "#"
                if (i < folded.Length && (folded[i] == ',' || folded[i] == '.') && i + 1 < folded.Length && char.IsDigit(folded[i + 1]) && allDigits)
                {
                    // 1.250,50 / 3,14: sayının devamı, tek "#" kalsın
                    while (i < folded.Length && (char.IsDigit(folded[i]) || ((folded[i] == ',' || folded[i] == '.') && i + 1 < folded.Length && char.IsDigit(folded[i + 1])))) i++;
                }
                if (start > 0 && folded[start - 1] == '.' && !allDigits && word.Length is >= 2 and <= 4) features.Add("f:ext");
                words.Add(word);
                continue;
            }
            switch (c)
            {
                case '+' or '-' or '*' or '/' or '^' or '=': features.Add("f:op"); break;
                case '$' or '€' or '₺' or '£': features.Add("f:cur"); break;
                case '@': features.Add("f:at"); break;
                case '%': features.Add("f:pct"); break;
                case '?': features.Add("f:q"); break;
                case '!': features.Add("f:excl"); break;
                case '(' or ')': features.Add("f:paren"); break;
            }
            i++;
        }

        for (int w = 0; w < words.Count; w++)
        {
            var word = words[w];
            features.Add("w:" + word);
            if (w > 0) features.Add("b:" + words[w - 1] + "_" + word);
            if (word == "#") continue;
            if (word.Length >= 4) features.Add("p4:" + word[..4]);
            if (word.Length >= 5) features.Add("p5:" + word[..5]);
            var marked = "^" + word + "$";
            for (int n = 3; n <= 5; n++)
                for (int s = 0; s + n <= marked.Length; s++)
                    features.Add("c:" + marked.Substring(s, n));
        }
        features.Add("len:" + Math.Min(words.Count, 8));
        if (words.Count > 0 && words.All(x => x == "#")) features.Add("f:onlynum");
        return features;
    }
}
