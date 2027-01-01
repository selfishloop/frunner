namespace Frunner.Launcher.Icons;

public enum IconSource { Extension, Directory, File, ShellItem }

/// <summary>Yüklenecek ikon: önbellek anahtarı + nereden yükleneceği.</summary>
public sealed record IconRequest(string Key, IconSource Source, string Path);

/// <summary>Önceden çarpılmış BGRA ikon pikselleri (satırlar yukarıdan aşağı); iş parçacığından bağımsız.</summary>
public sealed record IconPixels(int Width, int Height, byte[] Bgra);

/// <summary>
/// Sonuç → ikon isteği. Çoğu dosya uzantısının ikonunu paylaşır (50 PDF tek ikon, diske gidilmez); kendi ikonunu
/// taşıyanlar (exe, kısayol…) yolundan yüklenir. Hesap ve web araması glif ikonla kalır (null).
/// </summary>
public static class IconKey
{
    static readonly HashSet<string> PerFile = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".msc", ".cpl", ".scr" };

    public static IconRequest? For(LaunchResult r)
    {
        if (r.Kind == ResultKind.App && Providers.SystemToolsProvider.ShellIconFor(r.Target) is { } shell)
            return new IconRequest("path:" + shell.ToUpperInvariant(), IconSource.ShellItem, shell);
        switch (r.Kind)
        {
            case ResultKind.Calculation or ResultKind.WebSearch or ResultKind.Web or ResultKind.Mail:
                return null;
            case ResultKind.Folder:
                return new IconRequest("dir:", IconSource.Directory, "");
            case ResultKind.App when r.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase):
                return new IconRequest("path:" + r.Target.ToUpperInvariant(), IconSource.ShellItem, r.Target);
        }
        var ext = Path.GetExtension(r.Target);
        if (r.Kind == ResultKind.App || PerFile.Contains(ext))
            return new IconRequest("path:" + r.Target.ToUpperInvariant(), IconSource.File, r.Target);
        var lower = ext.ToLowerInvariant();
        return new IconRequest("ext:" + lower, IconSource.Extension, lower);
    }
}
