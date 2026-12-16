using System.Runtime.InteropServices;
using System.Text;

namespace Frunner.Core.Content;

/// <summary>Siftwake'in döndürdüğü beklenmeyen hata; Code C ABI durum kodudur (siftwake_capi.h).</summary>
public sealed class ContentIndexException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;

    /// <summary>İndeks klasörü silinip yeniden kurulmalı.</summary>
    public bool RebuildRequired => Code is NativeContentIndex.RebuildRequiredCode or NativeContentIndex.PoisonedCode;
}

/// <summary>
/// Siftwake C ABI v2 (siftwake_capi.dll) üzerinden içerik indeksi. Yol indekste saklanmaz: çağıran, belge
/// kimliğinden (ContentIndexer.DocIdOf) yola kendi eşler. İndeks klasörü yalnızca bu indekse ayrılmalıdır.
/// </summary>
public sealed unsafe partial class NativeContentIndex : IContentIndex
{
    private const string Dll = "siftwake_capi";
    private const uint AbiVersion = 2;
    private const uint MatchPrefix = 1 << 1, OrderMtimeDesc = 1 << 3;
    private const int Ok = 0, BufferTooSmall = -4, NotFound = -8;
    internal const int RebuildRequiredCode = -6, PoisonedCode = -14;
    private const uint TickIdle = 0, TickProgressed = 1;
    private const int MaxHitsLimit = 200;

    [StructLayout(LayoutKind.Sequential)]
    private struct Hit
    {
        public ulong DocId;
        public int Score;
        public uint Position;
    }

    private ulong _handle;

    private NativeContentIndex(ulong handle) => _handle = handle;

    /// <summary>DLL yanında ve beklenen ABI sürümünde mi.</summary>
    public static bool IsAvailable()
    {
        try { return sw_abi_version() == AbiVersion; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
    }

    /// <exception cref="ContentIndexException">Açılamadı; RebuildRequired ise klasör silinip yeniden denenmeli.</exception>
    public static NativeContentIndex Open(string directory)
    {
        if (!IsAvailable()) throw new ContentIndexException(-1, "siftwake_capi.dll yok ya da sürümü uymuyor");
        Directory.CreateDirectory(directory);
        var path = Encoding.UTF8.GetBytes(Path.GetFullPath(directory));
        ulong handle;
        int status;
        fixed (byte* p = path) status = sw_content_open(p, (uint)path.Length, &handle);
        if (status != Ok) throw Error(0, status);
        return new NativeContentIndex(handle);
    }

    public void Upsert(ulong docId, string path, long mtimeTicks, long size, string text)
    {
        // Boş dizinin işaretçisi null olur; ABI sıfır uzunlukta null kabul eder.
        var body = Encoding.UTF8.GetBytes(text);
        fixed (byte* t = body)
            Check(sw_content_upsert(_handle, docId, null, 0, mtimeTicks, (ulong)size, t, (uint)body.Length));
    }

    /// <summary>Tek commit (ya hep ya hiç). Paket: [u32 adet], her belge [u64 id][i64 mtime][u64 boyut][u32 0][u32 metinBayt][metin].</summary>
    public void UpsertBatch(IReadOnlyList<ContentDoc> docs)
    {
        if (docs.Count == 0) return;
        var packet = new MemoryStream();
        using (var w = new BinaryWriter(packet, Encoding.UTF8, leaveOpen: true)) // BinaryWriter her zaman little-endian
        {
            w.Write((uint)docs.Count);
            foreach (var d in docs)
            {
                var body = Encoding.UTF8.GetBytes(d.Text);
                w.Write(d.DocId);
                w.Write(d.MtimeTicks);
                w.Write((ulong)d.Size);
                w.Write(0u);
                w.Write((uint)body.Length);
                w.Write(body);
            }
        }
        uint applied;
        fixed (byte* p = packet.GetBuffer()) Check(sw_content_upsert_batch(_handle, p, (uint)packet.Length, &applied));
    }

    public void Remove(ulong docId) => Check(sw_content_remove(_handle, docId));

    public ContentStat? DocStat(ulong docId)
    {
        long mtime;
        ulong size;
        int status = sw_content_doc_stat(_handle, docId, &mtime, &size);
        if (status == NotFound) return null;
        Check(status);
        return new ContentStat(mtime, (long)size);
    }

    public IReadOnlyList<ulong> ListDocIds()
    {
        uint needed = 0;
        int status = sw_content_list_doc_ids(_handle, null, 0, &needed);
        // Sayım ile okuma arasında yazma olursa tampon yetmez: yeni boyutla tekrar dene.
        for (int attempt = 0; status == BufferTooSmall && attempt < 8; attempt++)
        {
            var ids = new ulong[needed + 16];
            uint count = 0;
            fixed (ulong* p = ids) status = sw_content_list_doc_ids(_handle, p, (uint)ids.Length, &count);
            if (status == Ok) return new ArraySegment<ulong>(ids, 0, (int)count);
            needed = count;
        }
        Check(status);
        return [];
    }

    public ContentSearchResult Search(string query, int maxHits = 50)
    {
        if (string.IsNullOrWhiteSpace(query)) return new ContentSearchResult(ContentIndexError.None, [], 0, false);
        int max = Math.Clamp(maxHits, 1, MaxHitsLimit);
        var text = Encoding.UTF8.GetBytes(query);
        var hits = stackalloc Hit[max];
        uint count, total, kind;
        int status;
        fixed (byte* q = text)
            status = sw_content_search(_handle, q, (uint)text.Length, (uint)max, MatchPrefix | OrderMtimeDesc, 0,
                hits, (uint)max, &count, &total, &kind);
        if (status is RebuildRequiredCode or PoisonedCode) return ContentSearchResult.Fail(ContentIndexError.RebuildRequired);
        Check(status);
        var result = new ContentHit[count];
        for (int i = 0; i < result.Length; i++) result[i] = new ContentHit(hits[i].DocId);
        return new ContentSearchResult(ContentIndexError.None, result, (int)total, kind != 0);
    }

    public void Maintain(CancellationToken ct = default)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            uint state;
            Check(sw_content_tick(_handle, 50, &state));
            if (state == TickIdle) break;
            // PENDING: arka planda iş sürüyor ya da bir okuyucu eski dosyayı tutuyor; boşa dönme.
            if (state != TickProgressed) ct.WaitHandle.WaitOne(10);
        }
        Check(sw_content_flush(_handle));
    }

    public void Dispose()
    {
        ulong h = Interlocked.Exchange(ref _handle, 0);
        if (h != 0) sw_content_close(h);
    }

    private void Check(int status)
    {
        if (status != Ok) throw Error(_handle, status);
    }

    private static ContentIndexException Error(ulong handle, int status)
    {
        var buf = stackalloc byte[512];
        uint len = 0;
        string detail = sw_content_last_error(handle, buf, 512, &len) == Ok && len <= 512
            ? Encoding.UTF8.GetString(buf, (int)len) : "";
        return new ContentIndexException(status, $"siftwake {status}: {detail}");
    }

    [LibraryImport(Dll)] private static partial uint sw_abi_version();
    [LibraryImport(Dll)] private static partial int sw_content_open(byte* dir, uint len, ulong* handle);
    [LibraryImport(Dll)] private static partial int sw_content_close(ulong h);
    [LibraryImport(Dll)] private static partial int sw_content_upsert(ulong h, ulong id, byte* title, uint titleLen,
        long mtime, ulong size, byte* text, uint textLen);
    [LibraryImport(Dll)] private static partial int sw_content_upsert_batch(ulong h, byte* bytes, uint len, uint* applied);
    [LibraryImport(Dll)] private static partial int sw_content_remove(ulong h, ulong id);
    [LibraryImport(Dll)] private static partial int sw_content_doc_stat(ulong h, ulong id, long* mtime, ulong* size);
    [LibraryImport(Dll)] private static partial int sw_content_list_doc_ids(ulong h, ulong* buf, uint cap, uint* outLen);
    [LibraryImport(Dll)] private static partial int sw_content_search(ulong h, byte* query, uint queryLen, uint max,
        uint flags, uint timeoutMs, Hit* buf, uint cap, uint* outCount, uint* outTotal, uint* outTotalKind);
    [LibraryImport(Dll)] private static partial int sw_content_flush(ulong h);
    [LibraryImport(Dll)] private static partial int sw_content_tick(ulong h, uint budgetMs, uint* state);
    [LibraryImport(Dll)] private static partial int sw_content_last_error(ulong h, byte* buf, uint cap, uint* outLen);
}
