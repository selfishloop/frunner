using System.Diagnostics;
using Frunner.Protocol;

namespace Frunner.Tests;

public sealed class ProtocolTests : IAsyncDisposable
{
    sealed class FakeHandler : IIndexHandler
    {
        public bool Throw;
        public SearchResponse Search(SearchRequest request)
        {
            if (Throw) throw new InvalidOperationException("indeks hazır değil");
            return new SearchResponse(
                [new ResultItem("Şartname.docx", @"C:\Satınalma\Şartname.docx", false, 995),
                 new ResultItem(request.Query, @"C:\" + request.Query, true, request.Max)],
                ElapsedMs: 1.5);
        }
        public StatusResponse Status() => new([new VolumeStatus(@"C:\", "mft", 1_234_567, true), new VolumeStatus(@"E:\", "klasör", 42, false)], "süreç: 1 MB");
    }

    readonly string _pipe = $"Frunner.Test.{Guid.NewGuid():N}";
    readonly FakeHandler _handler = new();
    readonly CancellationTokenSource _cts = new();
    readonly Task _server;

    public ProtocolTests() => _server = new IndexPipeServer(_handler, _pipe).RunAsync(_cts.Token);

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { await _server; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Search_RoundTrip()
    {
        await using var client = await IndexClient.ConnectAsync(_pipe);
        var response = await client.SearchAsync("fatura", max: 7);
        Assert.Equal(1.5, response.ElapsedMs);
        Assert.Equal(new ResultItem("Şartname.docx", @"C:\Satınalma\Şartname.docx", false, 995), response.Items[0]);
        Assert.Equal(new ResultItem("fatura", @"C:\fatura", true, 7), response.Items[1]);
    }

    [Fact]
    public async Task Status_RoundTrip()
    {
        await using var client = await IndexClient.ConnectAsync(_pipe);
        var status = await client.StatusAsync();
        Assert.Equal(new VolumeStatus(@"C:\", "mft", 1_234_567, true), status.Volumes[0]);
        Assert.Equal("süreç: 1 MB", status.Memory);
        Assert.Equal(2, status.Volumes.Count);
    }

    [Fact]
    public async Task SameConnection_ManyRequests()
    {
        await using var client = await IndexClient.ConnectAsync(_pipe);
        for (int i = 0; i < 100; i++) Assert.Equal(2, (await client.SearchAsync($"q{i}")).Items.Count);
    }

    [Fact]
    public async Task HandlerThrows_ClientGetsError_ServerSurvives()
    {
        _handler.Throw = true;
        await using (var client = await IndexClient.ConnectAsync(_pipe))
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.SearchAsync("x"));
            Assert.Contains("indeks hazır değil", ex.Message);
        }
        _handler.Throw = false;
        await using var again = await IndexClient.ConnectAsync(_pipe);
        Assert.Equal(2, (await again.SearchAsync("x")).Items.Count);
    }

    [Fact]
    public async Task ConcurrentClients_AllAnswered()
    {
        var tasks = Enumerable.Range(0, 8).Select(async i =>
        {
            await using var client = await IndexClient.ConnectAsync(_pipe);
            return (await client.SearchAsync($"c{i}")).Items[1].Name;
        });
        var names = await Task.WhenAll(tasks);
        Assert.Equal(Enumerable.Range(0, 8).Select(i => $"c{i}"), names);
    }

    [Fact]
    public async Task Connect_NoServer_FailsWithinTimeout()
    {
        var sw = Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(() => IndexClient.ConnectAsync($"Frunner.Yok.{Guid.NewGuid():N}", timeoutMs: 500));
        Assert.True(sw.ElapsedMilliseconds < 1500, $"{sw.ElapsedMilliseconds} ms sürdü");
    }

    [Fact]
    public async Task Server_OversizedRequest_ClosesConnection_ServerSurvives()
    {
        await using (var raw = new System.IO.Pipes.NamedPipeClientStream(".", _pipe, System.IO.Pipes.PipeDirection.InOut))
        {
            await raw.ConnectAsync(1000);
            var payload = new byte[1 + 1024 * 1024];
            payload[0] = (byte)MessageType.Search; // gövde sıfırlar: boş sorgu, max 0
            // Sunucu yanıt vermeden bağlantıyı kapatmalı: ya yazarken boru kırılır ya da okuma 0 döner.
            int read;
            try
            {
                await raw.WriteAsync(BitConverter.GetBytes(payload.Length));
                await raw.WriteAsync(payload);
                read = await raw.ReadAsync(new byte[16]).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (IOException)
            {
                read = 0;
            }
            Assert.Equal(0, read);
        }
        await using var client = await IndexClient.ConnectAsync(_pipe);
        Assert.Equal(2, (await client.SearchAsync("x")).Items.Count);
    }

    [Fact]
    public async Task SecondServer_SameName_FailsInsteadOfSharing()
    {
        using var cts = new CancellationTokenSource();
        var second = new IndexPipeServer(_handler, _pipe).RunAsync(cts.Token);
        try
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => second.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.True(ex is UnauthorizedAccessException or IOException, ex.GetType().Name);
        }
        finally { cts.Cancel(); }
    }

    [Fact]
    public async Task ReadAsync_OversizedFrame_Rejected()
    {
        var stream = new MemoryStream();
        stream.Write(BitConverter.GetBytes(Wire.MaxFrame + 1));
        stream.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => Wire.ReadAsync(stream, CancellationToken.None));
    }
}
