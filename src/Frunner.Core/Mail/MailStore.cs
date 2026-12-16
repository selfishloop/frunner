using System.Text;

namespace Frunner.Core.Mail;

/// <summary>Dosyadaki bir mail kaydı, alanlar ham bayt: eşitleyici kayıtları çözmeden olduğu gibi geri yazar.</summary>
public sealed class MailRecord(long ticks, int folder, byte[] entry, byte[] from, byte[] subject, byte[] search)
{
    public long Ticks = ticks;
    public int Folder = folder;           // MailSnapshot.Folders içindeki sıra
    public byte[] Entry = entry, From = from, Subject = subject, Search = search; // Search: katlanmış gönderen\x01konu\x01gövde

    public string EntryId => Convert.ToHexString(Entry);

    public static MailRecord Create(MailEntry e, int folder) => new(e.Received.Ticks, folder, Convert.FromHexString(e.EntryId),
        Encoding.UTF8.GetBytes(e.From), Encoding.UTF8.GetBytes(e.Subject),
        Encoding.UTF8.GetBytes(TurkishText.Fold(e.From) + (char)1 + TurkishText.Fold(e.Subject) + (char)1 + TurkishText.Fold(e.Body)));
}

/// <summary>Bir posta klasörünün eşitleme durumu: klasörde en son kaç mail vardı (sayı değişince klasör yeniden karşılaştırılır).</summary>
public sealed class MailFolderState(string id, int rowCount, long syncedUtcTicks)
{
    public string Id = id;
    public int RowCount = rowCount;
    public long SyncedUtcTicks = syncedUtcTicks;
}

public sealed record MailSnapshot(List<MailRecord> Records, List<MailFolderState> Folders, DateTime BuiltUtc, DateTime LastFullCheckUtc);

public sealed partial class MailIndex
{
    // Dosya biçimi "FMI3" (düzen FMI2 ile aynı; sürüm, gövde parçasını 200 yerine 255 karakter yapınca eski indeksleri geçersiz kılıp temiz yeniden kurulumu zorlar): başlık = "FMI3", int64 yapım zamanı (UTC ticks), int32 adet, int64 son tam karşılaştırma (UTC ticks), int64 son bilgi ofseti.
    // Sonra kayıtlar: int64 tarih ticks, int32 klasör sırası, 4 alan (7 bit uzunluk + bayt). Dosya sonunda klasör bilgisi:
    // int32 adet, her biri: dizge klasör kimliği, int32 mail sayısı, int64 son eşitleme.
    const int HeaderSize = 32;

    /// <summary>Basit yazım (klasör bilgisi olmadan): testler ve ilk kurulum için.</summary>
    public static void Write(string path, IReadOnlyList<MailEntry> entries, DateTime builtUtc) =>
        WriteRecords(path, entries.Select(e => MailRecord.Create(e, 0)).ToList(), [], builtUtc, builtUtc);

    public static void WriteRecords(string path, IReadOnlyList<MailRecord> records, IReadOnlyList<MailFolderState> folders, DateTime builtUtc, DateTime lastFullCheckUtc)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var w = new BinaryWriter(fs, Encoding.UTF8))
        {
            w.Write(new byte[HeaderSize]);
            foreach (var r in records)
            {
                w.Write(r.Ticks); w.Write(r.Folder);
                Field(w, r.Entry); Field(w, r.From); Field(w, r.Subject); Field(w, r.Search);
            }
            w.Flush();
            long trailer = fs.Position;
            w.Write(folders.Count);
            foreach (var f in folders) { w.Write(f.Id); w.Write(f.RowCount); w.Write(f.SyncedUtcTicks); }
            w.Flush();
            fs.Position = 0;
            w.Write("FMI3"u8); w.Write(builtUtc.Ticks); w.Write(records.Count); w.Write(lastFullCheckUtc.Ticks); w.Write(trailer);
        }
        File.Move(tmp, path, overwrite: true);
    }

    static void Field(BinaryWriter w, byte[] bytes) { w.Write7BitEncodedInt(bytes.Length); w.Write(bytes); }

    /// <summary>Eşitleyici için: kayıtlar ham baytlarıyla + klasör durumları. Dosya yok/bozuksa null (baştan kurulur).</summary>
    public static MailSnapshot? ReadSnapshot(string path)
    {
        var data = ReadFile(path);
        if (data is null) return null;
        try
        {
            var records = new List<MailRecord>(data.Count);
            for (int i = 0; i < data.Count; i++)
                records.Add(new MailRecord(data.Ticks[i], BitConverter.ToInt32(data.Bytes, data.FolderPos[i]),
                    Slice(data, i, 0), Slice(data, i, 1), Slice(data, i, 2), Slice(data, i, 3)));
            using var ms = new MemoryStream(data.Bytes, data.Trailer, data.Bytes.Length - data.Trailer);
            using var r = new BinaryReader(ms, Encoding.UTF8);
            int n = r.ReadInt32();
            var folders = new List<MailFolderState>(n);
            for (int i = 0; i < n; i++) folders.Add(new MailFolderState(r.ReadString(), r.ReadInt32(), r.ReadInt64()));
            return new MailSnapshot(records, folders, new DateTime(data.Built, DateTimeKind.Utc), new DateTime(data.LastFull, DateTimeKind.Utc));
        }
        catch (Exception ex) when (ex is EndOfStreamException or IndexOutOfRangeException or ArgumentException) { return null; }
    }

    static byte[] Slice(RawFile d, int row, int f) => d.Bytes.AsSpan(d.Off[row * Fields + f], d.Len[row * Fields + f]).ToArray();

    /// <summary>Yalnızca başlığı okur (32 bayt): mail sayısı ve yapım zamanı. Dosya yoksa/bozuksa null. İndeksin tamamını belleğe yüklemeden durum göstermek için.</summary>
    public static (int Count, DateTime BuiltUtc)? PeekHeader(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> header = stackalloc byte[HeaderSize];
            if (fs.Read(header) != HeaderSize || !header[..4].SequenceEqual("FMI3"u8)) return null;
            return (BitConverter.ToInt32(header[12..]), new DateTime(BitConverter.ToInt64(header[4..]), DateTimeKind.Utc));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Dosya yoksa ya da bozuksa null (indeks yeniden kurulur).</summary>
    public static MailIndex? Load(string path)
    {
        var d = ReadFile(path);
        return d is null ? null : new MailIndex(d.Bytes, d.Off, d.Len, d.Ticks, new DateTime(d.Built, DateTimeKind.Utc));
    }

    sealed record RawFile(byte[] Bytes, int Count, long Built, long LastFull, int Trailer, int[] Off, int[] Len, long[] Ticks, int[] FolderPos);

    static RawFile? ReadFile(string path)
    {
        try
        {
            var data = File.ReadAllBytes(path);
            if (data.Length < HeaderSize || !data.AsSpan(0, 4).SequenceEqual("FMI3"u8)) return null;
            long built = BitConverter.ToInt64(data, 4);
            int count = BitConverter.ToInt32(data, 12);
            long lastFull = BitConverter.ToInt64(data, 16);
            long trailer = BitConverter.ToInt64(data, 24);
            if (count < 0 || count > 50_000_000 || trailer < HeaderSize || trailer + 4 > data.Length) return null; // bilgi bölümü en az klasör sayısını içerir (kesik dosya)
            var off = new int[count * Fields];
            var len = new int[count * Fields];
            var ticks = new long[count];
            var folderPos = new int[count];
            int p = HeaderSize;
            for (int i = 0; i < count; i++)
            {
                ticks[i] = BitConverter.ToInt64(data, p); p += 8;
                folderPos[i] = p; p += 4;
                for (int f = 0; f < Fields; f++)
                {
                    int n = 0, shift = 0, b;
                    do { b = data[p++]; n |= (b & 0x7F) << shift; shift += 7; } while ((b & 0x80) != 0);
                    off[i * Fields + f] = p; len[i * Fields + f] = n; p += n;
                }
            }
            if (p != trailer) return null;
            return new RawFile(data, count, built, lastFull, (int)trailer, off, len, ticks, folderPos);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or IndexOutOfRangeException or ArgumentException)
        {
            return null;
        }
    }
}
