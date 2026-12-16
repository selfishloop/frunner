using System.IO.Pipes;

namespace Frunner.Protocol;

/// <summary>Servise bağlanır. Aynı bağlantı üzerinden sırayla istek gönderilir (eşzamanlı çağrı yok).</summary>
public sealed class IndexClient : IAsyncDisposable
{
    readonly NamedPipeClientStream _pipe;

    IndexClient(NamedPipeClientStream pipe) => _pipe = pipe;

    public static async Task<IndexClient> ConnectAsync(string pipeName = Wire.PipeName, int timeoutMs = 1000, CancellationToken ct = default)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);
            return new IndexClient(pipe);
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<SearchResponse> SearchAsync(string query, int max = 50, CancellationToken ct = default)
    {
        await Wire.WriteAsync(_pipe, MessageType.Search, w => Wire.WriteSearchRequest(w, new SearchRequest(query, max)), ct).ConfigureAwait(false);
        using var body = await ExpectAsync(MessageType.SearchResult, ct).ConfigureAwait(false);
        return Wire.ReadSearchResponse(body);
    }

    public async Task<StatusResponse> StatusAsync(CancellationToken ct = default)
    {
        await Wire.WriteAsync(_pipe, MessageType.Status, _ => { }, ct).ConfigureAwait(false);
        using var body = await ExpectAsync(MessageType.StatusResult, ct).ConfigureAwait(false);
        return Wire.ReadStatusResponse(body);
    }

    async Task<BinaryReader> ExpectAsync(MessageType expected, CancellationToken ct)
    {
        var frame = await Wire.ReadAsync(_pipe, ct).ConfigureAwait(false) ?? throw new IOException("Servis bağlantıyı kapattı.");
        if (frame.Type == MessageType.Error)
        {
            using var error = frame.Body;
            throw new InvalidOperationException(error.ReadString());
        }
        if (frame.Type != expected)
        {
            frame.Body.Dispose();
            throw new InvalidDataException($"Beklenen {expected}, gelen {frame.Type}.");
        }
        return frame.Body;
    }

    public ValueTask DisposeAsync() => _pipe.DisposeAsync();
}
