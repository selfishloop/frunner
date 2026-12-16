using Frunner.Core.Intent;

namespace Frunner.IntentLab;

static class Evaluate
{
    public static void Report(string title, IntentModel model, IReadOnlyList<IntentExample> data)
    {
        Console.WriteLine();
        Console.WriteLine($"=== {title} ({data.Count} cümle) ===");
        var predictions = data.Select(e => (Example: e, Scores: model.Predict(e.Text))).ToList();
        int correct = predictions.Count(p => p.Scores[0].Label == p.Example.Label);
        Console.WriteLine($"Doğruluk: {correct * 100.0 / data.Count:F1}% ({correct}/{data.Count})");

        var labels = model.Labels.ToList();
        Console.WriteLine();
        Console.WriteLine("Etiket    kesinlik  duyarlılık  (karışıklık: gerçek → tahmin)");
        foreach (var label in labels)
        {
            int tp = predictions.Count(p => p.Example.Label == label && p.Scores[0].Label == label);
            int predicted = predictions.Count(p => p.Scores[0].Label == label);
            int actual = predictions.Count(p => p.Example.Label == label);
            var confused = predictions.Where(p => p.Example.Label == label && p.Scores[0].Label != label)
                .GroupBy(p => p.Scores[0].Label).OrderByDescending(g => g.Count()).Take(2).Select(g => $"{g.Key}:{g.Count()}");
            Console.WriteLine($"{label,-9} {(predicted == 0 ? 0 : tp * 100.0 / predicted),7:F0}%  {(actual == 0 ? 0 : tp * 100.0 / actual),9:F0}%   {string.Join(" ", confused)}");
        }

        Console.WriteLine();
        Console.WriteLine("Güven eşiği: eşiğin altında 'emin değilim' denir (normal arama kalır)");
        foreach (var threshold in new[] { 0.0, 0.5, 0.6, 0.7, 0.8, 0.9 })
        {
            var answered = predictions.Where(p => p.Scores[0].Probability >= threshold).ToList();
            int ok = answered.Count(p => p.Scores[0].Label == p.Example.Label);
            Console.WriteLine($"  eşik {threshold:F1}: cevap verilen {answered.Count * 100.0 / data.Count,5:F0}% · bunların doğruluğu {(answered.Count == 0 ? 0 : ok * 100.0 / answered.Count),5:F1}%");
        }

        var wrong = predictions.Where(p => p.Scores[0].Label != p.Example.Label).Take(14).ToList();
        if (wrong.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Yanlışlardan örnekler (gerçek → tahmin %güven):");
            foreach (var p in wrong) Console.WriteLine($"  {p.Example.Label,-5} → {p.Scores[0].Label,-5} {p.Scores[0].Probability * 100:F0}%  \"{p.Example.Text}\"");
        }
    }

    /// <summary>Kısa özet: doğruluk, etiket başına duyarlılık, güven eşiği 0,7 ve en sık karışıklıklar.</summary>
    public static void Summary(string title, IntentModel model, IReadOnlyList<IntentExample> data)
    {
        Console.WriteLine();
        Console.WriteLine($"=== {title} ({data.Count} cümle) ===");
        var predictions = data.Select(e => (Example: e, Scores: model.Predict(e.Text))).ToList();
        int correct = predictions.Count(p => p.Scores[0].Label == p.Example.Label);
        Console.WriteLine($"Doğruluk: {correct * 100.0 / data.Count:F1}% ({correct}/{data.Count})");
        Console.WriteLine("Etiket duyarlılığı: " + string.Join(" · ", model.Labels.Select(l =>
        {
            var actual = predictions.Where(p => p.Example.Label == l).ToList();
            return $"{l} {(actual.Count == 0 ? 0 : actual.Count(p => p.Scores[0].Label == l) * 100.0 / actual.Count):F0}%";
        })));
        foreach (var threshold in new[] { 0.5, 0.7, 0.9 })
        {
            var answered = predictions.Where(p => p.Scores[0].Probability >= threshold).ToList();
            int ok = answered.Count(p => p.Scores[0].Label == p.Example.Label);
            Console.WriteLine($"  eşik {threshold:F1}: cevap {answered.Count * 100.0 / data.Count:F0}% · doğruluk {(answered.Count == 0 ? 0 : ok * 100.0 / answered.Count):F1}%");
        }
        var pairs = predictions.Where(p => p.Scores[0].Label != p.Example.Label)
            .GroupBy(p => $"{p.Example.Label}→{p.Scores[0].Label}").OrderByDescending(g => g.Count()).Take(6);
        Console.WriteLine("En sık karışıklık: " + string.Join(" · ", pairs.Select(g => $"{g.Key} {g.Count()}")));
    }
}
