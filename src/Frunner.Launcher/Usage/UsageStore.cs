using Frunner.Core;
using Microsoft.Data.Sqlite;

namespace Frunner.Launcher.Usage;

/// <summary>
/// Kullanım geçmişi (frecency): neyi, kaç kez, en son ne zaman ve hangi sorguyla açtın. SQLite'ta kalıcı, bellekte
/// aynası var: her tuşta veritabanına gidilmez. Katkılar 14 günlük yarı ömürle söner. Veri yalnızca yereldedir.
/// </summary>
public sealed class UsageStore : IUsageBoost, IDisposable
{
    public const int MaxTargetBoost = 250;
    public const int QueryChoiceBoost = 300;
    const double HalfLifeDays = 14;

    sealed class Item
    {
        public required LaunchResult Result;
        public int Count;
        public DateTimeOffset LastUsed;
    }

    sealed class Use
    {
        public int Count;
        public DateTimeOffset LastUsed;
    }

    readonly SqliteConnection? _db;
    readonly TimeProvider _time;
    readonly Lock _gate = new();
    readonly Dictionary<string, Item> _items = [];
    readonly Dictionary<string, Dictionary<string, Use>> _choices = [];

    public static string DefaultPath => Path.Combine(
        Frunner.Core.FrunnerPaths.LocalAppData, "Frunner", "usage.db");

    /// <param name="path">null: yalnızca bellekte (ör. SQLite yerel kitaplığı yüklenemedi).</param>
    public UsageStore(string? path, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        if (path is not null) _db = OpenAndLoad(path);
    }

    /// <summary>
    /// Yalnızca gerçek bozulmada (SQLITE_CORRUPT, SQLITE_NOTADB; açarken ya da okurken) dosya ".bozuk" adıyla kenara
    /// alınıp yenisi açılır. Kilitli/geçici hatada (antivirüs, DB görüntüleyici) geçmişe dokunulmaz, bu oturum bellekte çalışır.
    /// </summary>
    SqliteConnection? OpenAndLoad(string path)
    {
        var db = Open(path, out var error);
        if (db is null && !IsCorruption(error)) return null;
        if (db is not null)
        {
            if (!IsCorruption(Load(db))) return db;
            db.Dispose();
            _items.Clear();
            _choices.Clear();
        }
        return MoveAside(path) ? Open(path, out _) : null;
    }

    static bool IsCorruption(SqliteException? error) => error is { SqliteErrorCode: 11 /* CORRUPT */ or 26 /* NOTADB */ };

    public void Record(LaunchResult result, string query)
    {
        if (result.Kind is ResultKind.Calculation or ResultKind.WebSearch or ResultKind.Web or ResultKind.Mail) return; // yazılan soru geçmişe girmez
        var now = _time.GetUtcNow();
        var key = Key(result.Target);
        var q = FoldQuery(query);
        lock (_gate)
        {
            if (!_items.TryGetValue(key, out var item)) _items[key] = item = new Item { Result = result with { Score = 0 } };
            else item.Result = result with { Score = 0 }; // başlık/alt başlık güncel kalsın
            item.Count++;
            item.LastUsed = now;

            Use? use = null;
            if (q.Length > 0)
            {
                if (!_choices.TryGetValue(key, out var byQuery)) _choices[key] = byQuery = [];
                if (!byQuery.TryGetValue(q, out use)) byQuery[q] = use = new Use();
                use.Count++;
                use.LastUsed = now;
            }
            Save(item, q, use);
        }
    }

    public int Boost(string target, string query)
    {
        var now = _time.GetUtcNow();
        var key = Key(target);
        var q = FoldQuery(query);
        lock (_gate)
        {
            double boost = 0;
            if (_items.TryGetValue(key, out var item))
                boost += Math.Min(MaxTargetBoost, 60 * Math.Log2(1 + item.Count)) * Decay(item.LastUsed, now);

            if (q.Length > 0 && _choices.TryGetValue(key, out var byQuery))
            {
                double best = 0;
                foreach (var (stored, use) in byQuery)
                {
                    double weight = stored == q ? 1
                        : stored.StartsWith(q, StringComparison.Ordinal) || (stored.Length >= 2 && q.StartsWith(stored, StringComparison.Ordinal)) ? 2.0 / 3
                        : 0;
                    best = Math.Max(best, weight * QueryChoiceBoost * Decay(use.LastUsed, now));
                }
                boost += best;
            }
            return (int)Math.Round(boost);
        }
    }

    public IReadOnlyList<LaunchResult> Recent(int max)
    {
        var now = _time.GetUtcNow();
        List<Item> ranked;
        lock (_gate)
            ranked = [.. _items.Values
                .OrderByDescending(i => Math.Log2(1 + i.Count) * Decay(i.LastUsed, now))
                .ThenByDescending(i => i.LastUsed)];

        var list = new List<LaunchResult>();
        foreach (var item in ranked)
        {
            if (list.Count >= max) break;
            // Başlık/altyazı geçmişe hangi dilde yazıldıysa şimdiki dile çevrilir (dil canlı değişebilir)
            if (Exists(item.Result.Target)) list.Add(item.Result with { Title = Loc.Retranslate(item.Result.Title), Subtitle = Loc.Retranslate(item.Result.Subtitle) });
        }
        return list;
    }

    /// <summary>Tüm kullanım geçmişini siler (ayarlar penceresi → Geçmişi temizle).</summary>
    /// <returns>Dosyadan da silindiyse true; kilitliyse bu oturumda bellekte temiz ama yeniden başlatınca geri gelir.</returns>
    public bool Clear()
    {
        lock (_gate)
        {
            _items.Clear();
            _choices.Clear();
            if (_db is null) return true;
            try
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "DELETE FROM usage; DELETE FROM query_choice;";
                cmd.ExecuteNonQuery();
                return true;
            }
            catch (SqliteException) { return false; }
        }
    }
    public void Dispose() => _db?.Dispose();

    static bool Exists(string target) =>
        target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
        || target.StartsWith(@"\\", StringComparison.Ordinal) // ağ yolunda denetim saniyelerce takılabilir
        || IsNetworkDrive(target)                             // eşlenmiş ağ sürücüsü (Z:\) de öyle
        || File.Exists(target) || Directory.Exists(target);

    static bool IsNetworkDrive(string target)
    {
        if (target.Length < 3 || target[1] != ':' || !char.IsAsciiLetter(target[0])) return false;
        try { return new DriveInfo(target[..1]).DriveType == DriveType.Network; } // GetDriveType: ağa gitmez
        catch (ArgumentException) { return false; }
    }

    static double Decay(DateTimeOffset lastUsed, DateTimeOffset now) =>
        Math.Pow(0.5, Math.Max(0, (now - lastUsed).TotalDays) / HalfLifeDays);

    static string Key(string target) => target.ToUpperInvariant(); // yol kimliği (eşleştirme değil): kültürsüz büyük harf

    static string FoldQuery(string query) => TurkishText.Fold(query.Trim());

    static SqliteConnection? Open(string path, out SqliteException? error)
    {
        error = null;
        SqliteConnection? db = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS usage(
                    target TEXT PRIMARY KEY COLLATE NOCASE, kind INTEGER NOT NULL, title TEXT NOT NULL,
                    subtitle TEXT NOT NULL, count INTEGER NOT NULL, last_used INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS query_choice(
                    query TEXT NOT NULL, target TEXT NOT NULL COLLATE NOCASE, count INTEGER NOT NULL,
                    last_used INTEGER NOT NULL, PRIMARY KEY(query, target));
                """;
            cmd.ExecuteNonQuery();
            return db;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            error = ex as SqliteException;
            db?.Dispose();
            return null;
        }
    }

    static bool MoveAside(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Move(path, path + ".bozuk", overwrite: true);
            foreach (var extra in new[] { path + "-wal", path + "-shm" })
                if (File.Exists(extra)) File.Delete(extra);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Geçmişi belleğe okur; okunamazsa hatayı döndürür (bozulmaysa çağıran dosyayı kenara alır).</summary>
    SqliteException? Load(SqliteConnection db)
    {
        try
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT target, kind, title, subtitle, count, last_used FROM usage";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var target = r.GetString(0);
                    _items[Key(target)] = new Item
                    {
                        Result = new LaunchResult((ResultKind)r.GetInt32(1), r.GetString(2), r.GetString(3), target, 0),
                        Count = r.GetInt32(4),
                        LastUsed = DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(5)),
                    };
                }
            }
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT query, target, count, last_used FROM query_choice";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var key = Key(r.GetString(1));
                    if (!_choices.TryGetValue(key, out var byQuery)) _choices[key] = byQuery = [];
                    byQuery[r.GetString(0)] = new Use { Count = r.GetInt32(2), LastUsed = DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(3)) };
                }
            }
        }
        catch (SqliteException ex) { return ex; }
        return null;
    }

    void Save(Item item, string query, Use? use)
    {
        if (_db is null) return;
        try
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO usage(target, kind, title, subtitle, count, last_used) VALUES($target, $kind, $title, $subtitle, $count, $last)
                ON CONFLICT(target) DO UPDATE SET kind = $kind, title = $title, subtitle = $subtitle, count = $count, last_used = $last;
                """;
            cmd.Parameters.AddWithValue("$target", item.Result.Target);
            cmd.Parameters.AddWithValue("$kind", (int)item.Result.Kind);
            cmd.Parameters.AddWithValue("$title", item.Result.Title);
            cmd.Parameters.AddWithValue("$subtitle", item.Result.Subtitle);
            cmd.Parameters.AddWithValue("$count", item.Count);
            cmd.Parameters.AddWithValue("$last", item.LastUsed.ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();

            if (use is null) return;
            using var choice = _db.CreateCommand();
            choice.CommandText = """
                INSERT INTO query_choice(query, target, count, last_used) VALUES($query, $target, $count, $last)
                ON CONFLICT(query, target) DO UPDATE SET count = $count, last_used = $last;
                """;
            choice.Parameters.AddWithValue("$query", query);
            choice.Parameters.AddWithValue("$target", item.Result.Target);
            choice.Parameters.AddWithValue("$count", use.Count);
            choice.Parameters.AddWithValue("$last", use.LastUsed.ToUnixTimeSeconds());
            choice.ExecuteNonQuery();
        }
        catch (SqliteException) { } // disk dolu / kilitli: bu oturumda bellekte kalır
    }
}
