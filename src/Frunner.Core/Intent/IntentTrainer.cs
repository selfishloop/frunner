namespace Frunner.Core.Intent;

public sealed record IntentExample(string Text, string Label);

/// <summary>
/// Naive Bayes eğitimi (çok terimli, ikili özellik: bir özellik bir cümlede bir kez sayılır, Laplace düzgünleştirmesi).
/// Eğitim saniyeler sürer; sonuç <see cref="IntentModel"/> olarak dosyaya yazılır, uygulama yalnızca çıkarım yapar.
/// </summary>
public static class IntentTrainer
{
    /// <param name="minDocFreq">Bu kadar cümleden az geçen özellik atılır (gürültü ve boyut).</param>
    /// <param name="alpha">Düzgünleştirme: küçük = veriye daha çok güven.</param>
    public static IntentModel Train(IReadOnlyList<IntentExample> examples, int minDocFreq = 2, double alpha = 0.3)
    {
        if (examples.Count == 0) throw new ArgumentException("Eğitim verisi boş.", nameof(examples));
        var labels = examples.Select(e => e.Label).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var labelIndex = labels.Select((label, i) => (label, i)).ToDictionary(x => x.label, x => x.i, StringComparer.Ordinal);
        int labelCount = labels.Length;

        var docsPerLabel = new int[labelCount];
        var counts = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (var example in examples)
        {
            int l = labelIndex[example.Label];
            docsPerLabel[l]++;
            foreach (var feature in IntentFeatures.Extract(example.Text))
            {
                if (!counts.TryGetValue(feature, out var perLabel)) counts[feature] = perLabel = new int[labelCount];
                perLabel[l]++;
            }
        }

        var kept = counts.Where(kv => kv.Value.Sum() >= minDocFreq).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        var totals = new double[labelCount];
        foreach (var (_, perLabel) in kept)
            for (int l = 0; l < labelCount; l++) totals[l] += perLabel[l];

        int vocabulary = kept.Count;
        var weights = new float[vocabulary * labelCount];
        var index = new Dictionary<string, int>(vocabulary, StringComparer.Ordinal);
        for (int f = 0; f < vocabulary; f++)
        {
            index[kept[f].Key] = f;
            for (int l = 0; l < labelCount; l++)
                weights[f * labelCount + l] = (float)Math.Log((kept[f].Value[l] + alpha) / (totals[l] + alpha * vocabulary));
        }

        var prior = new float[labelCount];
        for (int l = 0; l < labelCount; l++) prior[l] = (float)Math.Log(docsPerLabel[l] / (double)examples.Count);
        return new IntentModel(labels, index, weights, prior, temperature: 1f);
    }

    /// <summary>
    /// Sıcaklığı ayrı bir doğrulama kümesinde (eğitimde görülmemiş) log kaybını en aza indirecek şekilde seçer: olasılıklar gerçek
    /// doğruluğa uysun ("%90 emin" dediğinde gerçekten ~%90 doğru çıksın).
    /// </summary>
    public static IntentModel FitTemperature(IntentModel model, IReadOnlyList<IntentExample> validation)
    {
        float best = 1f;
        double bestLoss = double.MaxValue;
        for (float t = 0.2f; t <= 12f; t += t < 2f ? 0.1f : 0.5f)
        {
            var candidate = model.WithTemperature(t);
            double loss = 0;
            foreach (var example in validation)
            {
                var p = candidate.Predict(example.Text).First(s => s.Label == example.Label).Probability;
                loss -= Math.Log(Math.Max(p, 1e-6));
            }
            if (loss < bestLoss) { bestLoss = loss; best = t; }
        }
        return model.WithTemperature(best);
    }
}
