using System.Text;

namespace Frunner.Core.Intent;

public readonly record struct IntentScore(string Label, float Probability);

/// <summary>
/// Eğitilmiş sınıflandırıcı: her özellik için etiket başına bir ağırlık (Naive Bayes log olasılığı). Tahmin = önsel + ilgili özelliklerin
/// ağırlık toplamı, sıcaklıkla yumuşatılıp softmax ile olasılığa çevrilir. Dosya biçimi "FIM1" (kendi ikili biçimimiz, bkz. Save/Load).
/// Bellekte yalnızca düz diziler ve bir sözlük; hazır ML kütüphanesi yok.
/// </summary>
public sealed class IntentModel
{
    readonly string[] _labels;
    readonly Dictionary<string, int> _index;
    readonly float[] _weights;   // [özellik * etiket sayısı + etiket]
    readonly float[] _prior;     // etiket başına log önsel

    /// <summary>Olasılıkları yumuşatır: büyük değer = daha az aşırı güvenli (FitTemperature seçer).</summary>
    public float Temperature { get; }

    public IReadOnlyList<string> Labels => _labels;
    public int FeatureCount => _index.Count;

    public IntentModel(string[] labels, Dictionary<string, int> index, float[] weights, float[] prior, float temperature)
    {
        _labels = labels; _index = index; _weights = weights; _prior = prior; Temperature = temperature;
    }

    public IntentModel WithTemperature(float temperature) => new(_labels, _index, _weights, _prior, temperature);

    /// <summary>Etiketleri olasılığa göre azalan sırada döndürür; hiç tanıdık özellik yoksa önsellere düşer.</summary>
    public IReadOnlyList<IntentScore> Predict(string text)
    {
        int labelCount = _labels.Length;
        var score = new double[labelCount];
        for (int l = 0; l < labelCount; l++) score[l] = _prior[l];

        int known = 0;
        foreach (var feature in IntentFeatures.Extract(text))
        {
            if (!_index.TryGetValue(feature, out var f)) continue;
            known++;
            int baseIndex = f * labelCount;
            for (int l = 0; l < labelCount; l++) score[l] += _weights[baseIndex + l];
        }

        // Toplam özellik sayısıyla ölçeklenir: uzun cümle kısa cümleden daha "kesin" çıkmasın.
        double scale = 1.0 / (Temperature * Math.Sqrt(Math.Max(1, known)));
        double max = double.NegativeInfinity;
        for (int l = 0; l < labelCount; l++) { score[l] *= scale; max = Math.Max(max, score[l]); }
        double sum = 0;
        for (int l = 0; l < labelCount; l++) { score[l] = Math.Exp(score[l] - max); sum += score[l]; }

        var result = new IntentScore[labelCount];
        for (int l = 0; l < labelCount; l++) result[l] = new IntentScore(_labels[l], (float)(score[l] / sum));
        Array.Sort(result, static (a, b) => b.Probability.CompareTo(a.Probability));
        return result;
    }

    // ---- dosya biçimi: "FIM1", float sıcaklık, int etiket sayısı, etiket dizgeleri, float önseller, int özellik sayısı, (dizge + etiket başına float) ...

    public void Save(Stream stream)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write("FIM1"u8);
        w.Write(Temperature);
        w.Write(_labels.Length);
        foreach (var label in _labels) w.Write(label);
        foreach (var p in _prior) w.Write(p);
        w.Write(_index.Count);
        foreach (var (feature, f) in _index.OrderBy(x => x.Value))
        {
            w.Write(feature);
            for (int l = 0; l < _labels.Length; l++) w.Write(_weights[f * _labels.Length + l]);
        }
    }

    public static IntentModel Load(Stream stream)
    {
        using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        Span<byte> magic = stackalloc byte[4];
        if (r.Read(magic) != 4 || !magic.SequenceEqual("FIM1"u8)) throw new InvalidDataException("Geçersiz sınıflandırıcı dosyası.");
        float temperature = r.ReadSingle();
        int labelCount = r.ReadInt32();
        if (labelCount is < 1 or > 1000) throw new InvalidDataException("Etiket sayısı geçersiz.");
        var labels = new string[labelCount];
        for (int l = 0; l < labelCount; l++) labels[l] = r.ReadString();
        var prior = new float[labelCount];
        for (int l = 0; l < labelCount; l++) prior[l] = r.ReadSingle();
        int featureCount = r.ReadInt32();
        if (featureCount is < 0 or > 50_000_000) throw new InvalidDataException("Özellik sayısı geçersiz.");
        var index = new Dictionary<string, int>(featureCount, StringComparer.Ordinal);
        var weights = new float[featureCount * labelCount];
        for (int f = 0; f < featureCount; f++)
        {
            index[r.ReadString()] = f;
            for (int l = 0; l < labelCount; l++) weights[f * labelCount + l] = r.ReadSingle();
        }
        return new IntentModel(labels, index, weights, prior, temperature);
    }
}
