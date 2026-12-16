using System.Diagnostics;

namespace Frunner.Launcher;

public static class Launch
{
    /// <summary>Enter: dosya/klasör/uygulama/web adresi varsayılan uygulamayla açılır. Hesap sonucu kopyalanır (arayüzde).</summary>
    public static void Open(LaunchResult r)
    {
        if (r.Kind == ResultKind.Calculation) return;
        if (r.Kind == ResultKind.Mail)
        {
            // Outlook'un kendi komut satırı maili EntryID ile açar; Target boşsa satır yalnızca bilgidir.
            if (r.Target.Length > 0) Process.Start(new ProcessStartInfo("outlook.exe", MailArguments(r.Target)) { UseShellExecute = true });
            return;
        }
        if (r.Target.StartsWith("exec:", StringComparison.Ordinal)) // "exec:rundll32.exe sysdm.cpl,EditEnvironmentVariables": program + argümanlar (sistem araçları)
        {
            var command = r.Target[5..];
            int space = command.IndexOf(' ');
            Process.Start(new ProcessStartInfo(space < 0 ? command : command[..space], space < 0 ? "" : command[(space + 1)..]) { UseShellExecute = true });
            return;
        }
        Process.Start(new ProcessStartInfo(r.Target) { UseShellExecute = true });
    }

    /// <summary>
    /// Shift+Enter: programı ya da kısayolu yönetici olarak başlatır (Windows UAC onayı sorar; Frunner'ın kendisi yetkisiz kalır).
    /// Yalnızca çalıştırılabilir dosyalarda anlamlı; Store uygulaması (shell:), klasör, web, mail, hesap için false döner (bir şey yapılmaz).
    /// UAC'de "Hayır" denirse Win32Exception (hata kodu 1223) fırlar.
    /// </summary>
    public static bool OpenAsAdmin(LaunchResult r)
    {
        if (AdminTarget(r) is not { } target) return false;
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Verb = "runas" });
        return true;
    }

    public static bool CanRunAsAdmin(LaunchResult r) => AdminTarget(r) is not null;

    /// <summary>
    /// Yönetici olarak başlatılacak yol: exe/kısayol/betik olduğu gibi; en sık yönetici gereken iki Store uygulaması (PowerShell 7, Terminal)
    /// WindowsApps takma adı üzerinden (shell:AppsFolder adresine "runas" uygulanamaz). Diğer Store uygulamaları, belgeler, klasörler: null.
    /// </summary>
    public static string? AdminTarget(LaunchResult r)
    {
        if (r.Kind is not (ResultKind.App or ResultKind.File)) return null;
        if (r.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            var alias = StoreAlias(r.Target);
            return alias is not null && File.Exists(alias) ? alias : null;
        }
        return Path.GetExtension(r.Target).ToLowerInvariant() is ".exe" or ".lnk" or ".bat" or ".cmd" or ".msc" or ".cpl" or ".ps1" ? r.Target : null;
    }

    static string? StoreAlias(string shellTarget)
    {
        string? exe = shellTarget switch
        {
            var t when t.Contains("Microsoft.PowerShell_", StringComparison.OrdinalIgnoreCase) => "pwsh.exe",
            var t when t.Contains("Microsoft.WindowsTerminal", StringComparison.OrdinalIgnoreCase) => "wt.exe",
            _ => null,
        };
        return exe is null ? null : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", exe);
    }

    public static string MailArguments(string entryId) => $"/select \"outlook:{entryId}\"";

    /// <summary>Ctrl+Enter: Gezgin'de içeren klasörü açıp öğeyi seçer.</summary>
    public static void ShowInFolder(LaunchResult r)
    {
        if (r.Kind is ResultKind.Calculation or ResultKind.WebSearch or ResultKind.Web or ResultKind.Mail) return;
        if (r.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return; // Store uygulamasının klasörü yok
        if (r.Target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) || r.Target.StartsWith("exec:", StringComparison.Ordinal)) return; // Ayarlar sayfası/komut: klasörü yok
        Process.Start(new ProcessStartInfo("explorer.exe", ExplorerArguments(r.Target)) { UseShellExecute = true });
    }

    public static string ExplorerArguments(string path) => $"/select,\"{path}\"";

    /// <summary>Ctrl+C: yol ya da hesap sonucu (mailde konu); web araması için kopyalanacak bir şey yok.</summary>
    public static string? CopyText(LaunchResult r) => r.Kind switch
    {
        ResultKind.WebSearch => null,
        ResultKind.Mail => r.Title,
        _ => r.Target,
    };
}
