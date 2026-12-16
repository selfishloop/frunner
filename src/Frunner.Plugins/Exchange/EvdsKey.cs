using System.Reflection;

namespace Frunner.Plugins.Exchange;

/// <summary>
/// Programa gömülü TCMB EVDS anahtarı (ücretsiz, yalnızca istatistik okur). Kaynak depoya GİRMEZ: derleme sırasında
/// src/Frunner.Plugins/evds-key.txt (git'te yok sayılır) varsa exe'ye gömülür. Dosya yoksa FRUNNER_EVDS_KEY ortam değişkeni
/// denenir; ikisi de yoksa null (kur satırı "anahtar yok" der).
/// </summary>
public static class EvdsKey
{
    public const string ResourceName = "Frunner.Plugins.evds-key.txt";

    public static string? Value { get; } = Load();

    static string? Load()
    {
        using var stream = typeof(EvdsKey).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is not null)
        {
            using var reader = new StreamReader(stream);
            var embedded = reader.ReadToEnd().Trim();
            if (embedded.Length > 0) return embedded;
        }
        var env = Environment.GetEnvironmentVariable("FRUNNER_EVDS_KEY")?.Trim();
        return string.IsNullOrEmpty(env) ? null : env;
    }
}
