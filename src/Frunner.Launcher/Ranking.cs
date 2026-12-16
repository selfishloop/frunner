namespace Frunner.Launcher;

/// <summary>
/// Sağlayıcıların ham puanlarını tek ölçeğe getirir. Uygulamalar öne alınır; sistemin kopya/geçici/çöp
/// klasörlerindeki dosyalar geriye itilir (ör. C:\Windows\explorer.exe, WinSxS'teki sabit bağlantı kopyalarının önüne geçer).
/// Kullanım sıklığı (frecency) sonraki planda buraya eklenecek.
/// </summary>
public static class Ranking
{
    public const int AppBoost = 400; // kelime başı eşleşen uygulama (≥ ~780) her dosya önekinin (≤ 1000) önüne geçer

    static readonly (string Fragment, int Penalty)[] PathPenalties =
    [
        (@"\Windows\WinSxS\", 400),
        (@"\Windows\SysWOW64\", 50),   // 32 bit kopya: aynı adlı C:\Windows / System32 dosyası önde kalsın
        (@"\$Recycle.Bin\", 600),
        (@"\AppData\Local\Temp\", 300),
        (@"\Windows\Installer\", 300),
        (@"\Windows\servicing\", 300),
        (@"\Windows\SoftwareDistribution\", 300),
        (@"\node_modules\", 200),
        (@"\.git\", 300),
    ];

    /// <summary>Klasör: çalıştırılabilir dosyaların (exe, lnk, bat ...) gerisinde; aranan çoğunlukla açılacak program/dosyadır.</summary>
    public const int FolderPenalty = 40;

    /// <summary>Çalıştırılabilir dosya (.exe .lnk .bat .cmd .msc .cpl .ps1): aynı ada sahip klasör ve yan dosyaların önünde.</summary>
    public const int ExecutableBoost = 40;

    static readonly string[] ExecutableSuffixes = [".exe", ".lnk", ".bat", ".cmd", ".msc", ".cpl", ".ps1"];

    /// <summary>Derleme/yan dosyaları (.dll, .pdb, ...): aynı adlı asıl dosyanın (exe, belge) arkasında kalsın.</summary>
    public const int SideFilePenalty = 80;

    static readonly string[] SideFileSuffixes =
        [".pdb", ".dll", ".obj", ".ilk", ".exp", ".cache", ".deps.json", ".runtimeconfig.json", ".tlog"];

    /// <param name="query">Verilirse ve yan dosya uzantısını (ör. "dll", "pdb") içeriyorsa ceza uygulanmaz: kullanıcı onu arıyordur.</param>
    public static int Adjust(LaunchResult r, string query = "") => r.Kind switch
    {
        ResultKind.Calculation or ResultKind.Web or ResultKind.Mail => r.Score,
        ResultKind.App => r.Score + AppBoost,
        ResultKind.WebSearch => int.MinValue,
        ResultKind.Folder => r.Score - FolderPenalty - Penalty(r.Target),
        _ => r.Score - Penalty(r.Target) - SidePenalty(r.Target, query) + (IsExecutable(r.Target) ? ExecutableBoost : 0),
    };

    static bool IsExecutable(string path) => ExecutableSuffixes.Any(s => path.EndsWith(s, StringComparison.OrdinalIgnoreCase));

    static int SidePenalty(string path, string query)
    {
        foreach (var suffix in SideFileSuffixes)
        {
            if (!path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            // "foo.dll", "pdb" gibi sorgu uzantıyı içeriyorsa kullanıcı yan dosyayı arıyor.
            return query.Contains(suffix[1..], StringComparison.OrdinalIgnoreCase) ? 0 : SideFilePenalty;
        }
        return 0;
    }

    static int Penalty(string path)
    {
        int total = 0;
        foreach (var (fragment, penalty) in PathPenalties)
            if (path.Contains(fragment, StringComparison.OrdinalIgnoreCase)) total += penalty;
        return total;
    }
}
