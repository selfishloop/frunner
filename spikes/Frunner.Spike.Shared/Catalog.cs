using System.Diagnostics;

namespace Frunner.Spike.Shared;

public sealed record LaunchItem(string Name, string Path, string Kind)
{
    public string Folded { get; } = TurkishText.Fold(Name);
}

public static class Catalog
{
    static readonly string[] LaunchableExtensions = [".lnk", ".url", ".appref-ms"];

    /// <summary>
    /// Başlat menüsü kısayollarını toplar. stress &gt; 0 ise liste ve arama yükünü
    /// ölçmek için o kadar sahte dosya adı ekler.
    /// </summary>
    public static List<LaunchItem> Load(int stress)
    {
        var items = new List<LaunchItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };

        foreach (var folder in new[] { Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.StartMenu })
        {
            var root = Environment.GetFolderPath(folder);
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.EnumerateFiles(root, "*", options))
            {
                if (!LaunchableExtensions.Contains(System.IO.Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
                var name = System.IO.Path.GetFileNameWithoutExtension(file);
                if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("kaldır", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(name)) items.Add(new LaunchItem(name, file, "app"));
            }
        }
        items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));

        if (stress > 0) items.AddRange(Synthetic(stress));
        return items;
    }

    static IEnumerable<LaunchItem> Synthetic(int count)
    {
        string[] a = ["Rapor", "Fatura", "Sipariş", "Teklif", "Şartname", "Çizim", "Ölçü", "İrsaliye", "Kargo", "Stok", "Malzeme", "Güncel", "Özet", "Talep"];
        string[] b = ["Alüminyum", "Bakır", "Profil", "Levha", "Cıvata", "Kablo", "Boya", "Ambalaj", "Makine", "Yedek", "Parça"];
        string[] ext = [".xlsx", ".pdf", ".docx", ".dwg", ".txt"];
        var rnd = new Random(42);
        for (int i = 0; i < count; i++)
        {
            var name = $"{a[rnd.Next(a.Length)]}_{b[rnd.Next(b.Length)]}_{2010 + rnd.Next(17)}_{i:D5}{ext[rnd.Next(ext.Length)]}";
            yield return new LaunchItem(name, $@"C:\Stress\{a[rnd.Next(a.Length)]}\{name}", "file");
        }
    }

    public static void Launch(LaunchItem item)
    {
        if (item.Kind == "file" && item.Path.StartsWith(@"C:\Stress\", StringComparison.Ordinal))
            return; // sahte yük verisi, açılacak bir şey yok
        Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true });
    }
}
