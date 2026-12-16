using System.Diagnostics;
using System.Runtime.InteropServices;
using Frunner.Core;
using Frunner.Core.Mail;

// Frunner mail eşitleyici — SALT OKUNUR: Outlook'taki mailleri okuyup %LOCALAPPDATA%\Frunner\mail-index.bin dosyasına yazar.
// Mail göndermez, silmez, değiştirmez; internete bağlanmaz. Outlook kapalıysa HİÇBİR ŞEY yapmaz (Outlook'u kendisi başlatmaz).
//
// ARTIMLI: ilk çalışmada her klasörü okur. Sonraki çalışmalarda her klasörün yalnızca mail SAYISINA bakar (milisaniyeler);
// sayısı değişen klasörde mail kimliklerini karşılaştırır: yeni gelenleri ekler, silinen/taşınanları çıkarır. Hiçbir şey
// değişmediyse dosyaya dokunmaz. 24 saatte bir (ya da --full ile) tüm klasörlerde kimlik karşılaştırması yapılır
// (sayıyı değiştirmeyen taşıma/silme+gelme çiftlerini yakalamak için).
// Çıkış kodu: 0 tamam · 3 Outlook çalışmıyor · 4 başka eşitleme sürüyor · 1 hata. Yalnızca sayılar yazdırır.
//
// Kullanım:  frunner-mailsync.exe [--out yol] [--body 255] [--full] [--quiet]

string outPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Frunner", "mail-index.bin");
int bodyChars = 255; // Outlook tablo yolu (textdescription) gövdeden en fazla 255 karakter verir; daha fazlası maili tek tek açmayı gerektirir (ölçüldü: 3,6 ms/mail)
bool quiet = false, forceFull = false;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--out" && i + 1 < args.Length) outPath = args[++i];
    else if (args[i] == "--body" && i + 1 < args.Length) int.TryParse(args[++i], out bodyChars);
    else if (args[i] == "--quiet") quiet = true;
    else if (args[i] == "--full") forceFull = true;
}
void Say(string s) { if (!quiet) Console.WriteLine(s); }
Console.OutputEncoding = System.Text.Encoding.UTF8;

if (Process.GetProcessesByName("OUTLOOK").Length == 0) { Say("Outlook çalışmıyor; bir şey yapılmadı."); return 3; }
var type = Type.GetTypeFromProgID("Outlook.Application");
if (type is null) { Say("Klasik Outlook yok."); return 3; }
using var mutex = new Mutex(false, @"Local\FrunnerMailSync");
if (!mutex.WaitOne(0)) { Say("Başka bir eşitleme sürüyor."); return 4; }

try
{
    var clock = Stopwatch.StartNew();
    dynamic app = Activator.CreateInstance(type)!;
    dynamic ns = app.GetNamespace("MAPI");
    DateTime now = DateTime.UtcNow;

    var prev = MailIndex.ReadSnapshot(outPath);
    var records = prev?.Records ?? [];
    var states = prev?.Folders ?? [];
    bool diffAll = forceFull || prev is null || now - prev.LastFullCheckUtc > TimeSpan.FromHours(24);
    var live = new HashSet<int>();
    bool changed = prev is null;
    int folders = 0, skipped = 0, touched = 0, added = 0, removed = 0;

    foreach (dynamic store in ns.Stores)
        Walk(store.GetRootFolder());

    // artık olmayan/atlanan klasörlerin kayıtları ve durumları çıkar, sıra numaralarını sıkıştır
    var map = new Dictionary<int, int>();
    var newStates = new List<MailFolderState>();
    for (int i = 0; i < states.Count; i++) if (live.Contains(i)) { map[i] = newStates.Count; newStates.Add(states[i]); }
    if (newStates.Count != states.Count) changed = true;
    int before = records.Count;
    records = records.Where(r => map.ContainsKey(r.Folder)).Select(r => { r.Folder = map[r.Folder]; return r; }).ToList();
    if (records.Count != before) changed = true;

    if (changed || diffAll)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        MailIndex.WriteRecords(outPath, records, newStates, now, diffAll ? now : prev!.LastFullCheckUtc);
    }
    Say($"Mail: {records.Count:N0} · klasör: {folders} (atlanan: {skipped}, işlenen: {touched}) · eklenen: {added} · çıkarılan: {removed}"
        + $" · {(changed || diffAll ? "dosya yazıldı" : "değişiklik yok")} · süre: {clock.Elapsed.TotalSeconds:F1} sn");
    return 0;

    void Walk(dynamic folder)
    {
        string name = Safe(() => (string)folder.Name) ?? "";
        if (Skipped(name)) { skipped++; return; }
        if (Safe(() => (int)folder.DefaultItemType, -1) == 0) { folders++; SyncFolder(folder); }
        foreach (dynamic sub in folder.Folders) Walk(sub);
    }

    void SyncFolder(dynamic folder)
    {
        try
        {
            string fid = Safe(() => (string)folder.EntryID) ?? "";
            if (fid.Length == 0) return;
            int rows = (int)folder.GetTable().GetRowCount();
            int idx = states.FindIndex(s => s.Id == fid);
            bool isNew = idx < 0;
            if (isNew) { states.Add(new MailFolderState(fid, -1, 0)); idx = states.Count - 1; }
            live.Add(idx);
            var state = states[idx];
            if (state.RowCount == rows && !diffAll) return; // sayı aynı: bu klasörde yapılacak bir şey yok

            touched++;
            if (isNew) added += ReadRows(folder, idx, null);
            else
            {
                var actual = ReadIds(folder);
                var mine = new HashSet<string>();
                int gone = records.RemoveAll(r =>
                {
                    if (r.Folder != idx) return false;
                    var id = r.EntryId;
                    if (actual.Contains(id)) { mine.Add(id); return false; }
                    return true;
                });
                removed += gone;
                var missing = actual.Where(id => !mine.Contains(id)).ToHashSet();
                if (missing.Count > 300) added += ReadRows(folder, idx, missing);
                else foreach (var id in missing) if (ReadItem(ns, id, idx)) added++;
                if (gone > 0 || missing.Count > 0) changed = true;
            }
            state.RowCount = rows;
            state.SyncedUtcTicks = now.Ticks;
            if (isNew) changed = true;
        }
        catch (COMException ex) { Say($"Klasör atlandı: {ex.Message}"); }
    }

    HashSet<string> ReadIds(dynamic folder)
    {
        var ids = new HashSet<string>();
        dynamic table = folder.GetTable();
        table.Columns.RemoveAll();
        table.Columns.Add("EntryID");
        while (!table.EndOfTable)
        {
            object[,]? block = table.GetArray(2000);
            if (block is null) break;
            int lo = block.GetLowerBound(0), clo = block.GetLowerBound(1);
            for (int r = lo; r <= block.GetUpperBound(0); r++) if (block[r, clo] is string id && id.Length > 0) ids.Add(id);
        }
        return ids;
    }

    // Klasörün tüm satırlarını okur; wanted verilmişse yalnızca o kimlikleri ekler. Eklenen sayıyı döner.
    int ReadRows(dynamic folder, int idx, HashSet<string>? wanted)
    {
        int count = 0;
        dynamic table = folder.GetTable();
        table.Columns.RemoveAll();
        foreach (var c in new[] { "EntryID", "urn:schemas:httpmail:subject", "urn:schemas:httpmail:datereceived", "urn:schemas:httpmail:fromname", "urn:schemas:httpmail:textdescription" })
            table.Columns.Add(c);
        while (!table.EndOfTable)
        {
            object[,]? block = table.GetArray(500);
            if (block is null) break;
            int lo = block.GetLowerBound(0), clo = block.GetLowerBound(1);
            for (int r = lo; r <= block.GetUpperBound(0); r++)
            {
                string id = block[r, clo] as string ?? "";
                if (id.Length == 0 || id.Length % 2 != 0 || (wanted is not null && !wanted.Contains(id))) continue;
                records.Add(MailRecord.Create(new MailEntry(id,
                    block[r, clo + 2] is DateTime d ? d : DateTime.MinValue,
                    Clean(block[r, clo + 3] as string, 120), Clean(block[r, clo + 1] as string, 300), Clean(block[r, clo + 4] as string, bodyChars)), idx));
                count++;
            }
        }
        return count;
    }

    // Tek mail (az sayıda yeni gelen için): Outlook'un kimlikle getirmesi
    bool ReadItem(dynamic session, string id, int idx)
    {
        try
        {
            dynamic item = session.GetItemFromID(id);
            string body = Clean(Safe(() => (string)item.Body), bodyChars);
            DateTime received = Safe(() => (DateTime)item.ReceivedTime, DateTime.MinValue);
            records.Add(MailRecord.Create(new MailEntry(id, received, Clean(Safe(() => (string)item.SenderName), 120), Clean(Safe(() => (string)item.Subject), 300), body), idx));
            return true;
        }
        catch (COMException) { return false; }
    }
}
catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or IOException)
{
    Say($"HATA: {ex.Message}");
    return 1;
}

// Çöp, taslak, giden kutusu ve Gmail'in "Tüm Postalar"ı (her maili tekrar eder) indekse girmez.
static bool Skipped(string name)
{
    var f = TurkishText.Fold(name.Trim());
    return f is "deleted items" or "silinmis ogeler" or "junk email" or "junk e-mail" or "gereksiz e-posta" or "onemsiz e-posta" or "spam"
        or "trash" or "cop kutusu" or "drafts" or "taslaklar" or "outbox" or "giden kutusu" or "all mail" or "tum postalar"
        || f.EndsWith("/all mail") || f.EndsWith("/tum postalar");
}

static string Clean(string? s, int max)
{
    if (string.IsNullOrEmpty(s)) return "";
    var chars = new char[Math.Min(s.Length, max)];
    int n = 0; bool space = false;
    foreach (var c in s)
    {
        if (n >= chars.Length) break;
        if (char.IsWhiteSpace(c) || char.IsControl(c)) { if (n > 0) space = true; continue; }
        if (space && n < chars.Length) { chars[n++] = ' '; space = false; if (n >= chars.Length) break; }
        chars[n++] = c;
    }
    return new string(chars, 0, n);
}

static T? Safe<T>(Func<T> read, T? fallback = default)
{
    try { return read(); }
    catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return fallback; }
}
