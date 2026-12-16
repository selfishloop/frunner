using System.Reflection;
using Frunner.Core.Intent;

namespace Frunner.Plugins.Smart;

/// <summary>
/// Niyet sınıflandırıcısını (assets/intent/intent-model.bin, exe'ye gömülü) tembel yükler ve her sorguya en olası etiketi verir.
/// Etiketler: file, mail, rate, calc, app, other. Tahmin cümle başına ~5 mikrosaniye: her tuşta çağrılabilir.
/// </summary>
public sealed class IntentRouter
{
    const string ResourceName = "Frunner.Plugins.intent-model.bin";
    readonly Lazy<IntentModel?> _model;

    public IntentRouter(Func<IntentModel?>? loader = null) => _model = new Lazy<IntentModel?>(loader ?? LoadEmbedded);

    /// <summary>En olası etiket ve olasılığı; model yüklenemezse (kaynak yok/bozuk) null.</summary>
    public IntentScore? Top(string query)
    {
        var model = _model.Value;
        return model is null || string.IsNullOrWhiteSpace(query) ? null : model.Predict(query)[0];
    }

    public static IntentModel? LoadEmbedded()
    {
        try
        {
            using var stream = typeof(IntentRouter).Assembly.GetManifestResourceStream(ResourceName);
            return stream is null ? null : IntentModel.Load(stream);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IOException)
        {
            return null; // bozuk model: akıllı arama sessizce kapalı kalır, normal arama etkilenmez
        }
    }
}
