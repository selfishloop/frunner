using Frunner.Core.Content;

namespace Frunner.Launcher.Content;

/// <summary>İçeriği indekslenecek dosyaları seçer.</summary>
public static class ContentFiles
{
    public const long MaxFileBytes = 50L * 1024 * 1024;

    /// <summary>frunner_extract (sdb) desteklediği uzantılar.</summary>
    static readonly HashSet<string> DocumentExtensions = new(
        "txt md markdown csv tsv tex srt vtt docx xlsx pptx pdf".Split(' ').Select(e => "." + e), StringComparer.OrdinalIgnoreCase);

    /// <summary>Kod ve yapılandırma: yalnızca "Kod dosyalarını da ara" açıksa. Üçüncü taraf kütüphane kaynakları indeksi şişirir.</summary>
    static readonly HashSet<string> CodeExtensions = new(
        ("rst html htm ini cfg conf reg cs ts tsx js jsx mjs py rs go java kt swift sql c h cpp hpp cc php rb " +
         "lua pl dart scala fs vb vbs yaml yml toml css scss ps1 sh bat cmd xaml csproj props razor vue svelte cshtml " +
         "proto gradle").Split(' ').Select(e => "." + e), StringComparer.OrdinalIgnoreCase);
    // json/xml bilerek yok: çoğu makine çıktısı (benchmark, yapılandırma, dışa aktarım); indeksi şişirir, sonuçları kirletir.

    /// <summary>Derleme/çıktı klasörleri: kullanıcının dışlama listesine ek olarak içerik aramasında her zaman atlanır.</summary>
    public static readonly IReadOnlySet<string> BuildOutputNames = new HashSet<string>(
        ["target", "dist", "build", "bin", "obj"], StringComparer.OrdinalIgnoreCase);

    // Yalnızca bulutta duran dosya (OneDrive "yalnızca çevrimiçi"): okumak indirmeyi tetikler, dokunulmaz.
    const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    public static bool IsCandidate(FileInfo f, bool includeCode = false) =>
        (DocumentExtensions.Contains(f.Extension) || (includeCode && CodeExtensions.Contains(f.Extension))) && !f.Name.StartsWith("~$", StringComparison.Ordinal)
        && (f.Attributes & (CloudOnly | FileAttributes.Hidden | FileAttributes.System)) == 0
        && f.Length <= MaxFileBytes;

    /// <summary>Gizli/sistem klasörler, bağlantılar (junction/symlink) ve dışlanan adlar taranmaz.</summary>
    static bool SkipDirectory(DirectoryInfo d, IReadOnlySet<string> excluded) =>
        excluded.Contains(d.Name) || BuildOutputNames.Contains(d.Name) || (d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || d.LinkTarget is not null;

    /// <summary>Yol, köklerden birinin altında taranacak bir yerde mi (izleyici olayları için).</summary>
    public static bool IsInScope(string path, IReadOnlyList<string> roots, IReadOnlySet<string> excluded)
    {
        var root = roots.FirstOrDefault(r => path.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
        if (root is null) return false;
        var parts = path[(root.Length + 1)..].Split('\\');
        return !parts.Take(parts.Length - 1).Any(p => excluded.Contains(p) || BuildOutputNames.Contains(p));
    }

    /// <summary>Tek yolun güncel hali; yoksa ya da indekslenmeyecekse null.</summary>
    public static ContentFile? Describe(string path, bool includeCode = false)
    {
        try
        {
            var f = new FileInfo(path);
            return f.Exists && IsCandidate(f, includeCode) ? new ContentFile(f.FullName, f.LastWriteTimeUtc.Ticks, f.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <param name="complete">false: bir kök yok ya da okunamadı; listede olmayan kayıtlar silinmemeli.</param>
    public static List<ContentFile> Enumerate(IReadOnlyList<string> roots, IReadOnlySet<string> excluded, out bool complete, CancellationToken ct, bool includeCode = false)
    {
        complete = true;
        var found = new List<ContentFile>();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        var stack = new Stack<DirectoryInfo>();
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) { complete = false; continue; }
            stack.Push(new DirectoryInfo(root));
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var dir = stack.Pop();
                try
                {
                    foreach (var entry in dir.EnumerateFileSystemInfos("*", options))
                    {
                        if (entry is DirectoryInfo d) { if (!SkipDirectory(d, excluded)) stack.Push(d); }
                        else if (entry is FileInfo f && IsCandidate(f, includeCode)) found.Add(new ContentFile(f.FullName, f.LastWriteTimeUtc.Ticks, f.Length));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { complete = false; }
            }
        }
        return found;
    }
}
