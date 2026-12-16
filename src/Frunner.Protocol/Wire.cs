using System.Buffers.Binary;

namespace Frunner.Protocol;

/// <summary>
/// Çerçeve: int32 uzunluk (tür baytı + gövde) · byte tür · gövde (BinaryWriter, UTF-8 dizgiler).
/// </summary>
public static class Wire
{
    public const string PipeName = "Frunner.Index.v1";
    public const int MaxFrame = 16 * 1024 * 1024;

    public static async Task WriteAsync(Stream stream, MessageType type, Action<BinaryWriter> body, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        ms.SetLength(4);   // uzunluk için yer; aşağıda doldurulur
        ms.Position = 4;
        ms.WriteByte((byte)type);
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) body(w);
        var frame = ms.GetBuffer();
        BinaryPrimitives.WriteInt32LittleEndian(frame, (int)ms.Length - 4);
        await stream.WriteAsync(frame.AsMemory(0, (int)ms.Length), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Sunucunun kabul ettiği en büyük istek; yanıtlar (istemci tarafı) MaxFrame'e kadar.</summary>
    public const int MaxRequestFrame = 64 * 1024;

    public static async Task<(MessageType Type, BinaryReader Body)?> ReadAsync(Stream stream, CancellationToken ct, int maxFrame = MaxFrame)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false)) return null;
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 1 || length > maxFrame) throw new InvalidDataException($"Geçersiz çerçeve uzunluğu: {length}");

        var payload = new byte[length];
        if (!await ReadExactAsync(stream, payload, ct).ConfigureAwait(false)) throw new EndOfStreamException("Çerçeve yarıda kesildi.");
        var reader = new BinaryReader(new MemoryStream(payload, 1, length - 1), System.Text.Encoding.UTF8);
        return ((MessageType)payload[0], reader);
    }

    static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                if (read == 0) return false;
                throw new EndOfStreamException("Çerçeve yarıda kesildi.");
            }
            read += n;
        }
        return true;
    }

    public static void WriteSearchRequest(BinaryWriter w, SearchRequest r) { w.Write(r.Query); w.Write(r.Max); }
    public static SearchRequest ReadSearchRequest(BinaryReader r) => new(r.ReadString(), r.ReadInt32());

    public static void WriteSearchResponse(BinaryWriter w, SearchResponse r)
    {
        w.Write(r.ElapsedMs);
        w.Write(r.Items.Count);
        foreach (var i in r.Items) { w.Write(i.Name); w.Write(i.Path); w.Write(i.IsDirectory); w.Write(i.Score); }
    }

    public static SearchResponse ReadSearchResponse(BinaryReader r)
    {
        var elapsed = r.ReadDouble();
        var items = new ResultItem[r.ReadInt32()];
        for (int i = 0; i < items.Length; i++)
            items[i] = new ResultItem(r.ReadString(), r.ReadString(), r.ReadBoolean(), r.ReadInt32());
        return new SearchResponse(items, elapsed);
    }

    public static void WriteStatusResponse(BinaryWriter w, StatusResponse s)
    {
        w.Write(s.Volumes.Count);
        foreach (var v in s.Volumes) { w.Write(v.Root); w.Write(v.Mode); w.Write(v.Count); w.Write(v.Ready); }
        w.Write(s.Memory);
    }

    public static StatusResponse ReadStatusResponse(BinaryReader r)
    {
        var volumes = new VolumeStatus[r.ReadInt32()];
        for (int i = 0; i < volumes.Length; i++)
            volumes[i] = new VolumeStatus(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadBoolean());
        string memory;
        try { memory = r.ReadString(); }
        catch (EndOfStreamException) { memory = ""; } // eski servis bellek dökümü göndermez
        return new StatusResponse(volumes, memory);
    }
}
