using System.Diagnostics;
using System.Text;

namespace Frunner.Core.Extract;

public enum ExtractStatus : byte { Ok = 0, Empty = 1, Unsupported = 2, TooLarge = 3, Failed = 4 }

public readonly record struct ExtractResult(ExtractStatus Status, string Text, bool Truncated, string? Reason)
{
    internal static ExtractResult Fail(string reason) => new(ExtractStatus.Failed, "", false, reason);
}

public sealed class ExtractSupervisorOptions
{
    /// <summary>İşçi exe (frunner-extract.exe).</summary>
    public required string ExePath { get; init; }
    public string Arguments { get; init; } = "";
    /// <summary>Tek dosya için en çok bekleme; aşılırsa işçi öldürülür, dosya "başarısız" yazılır.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Bu kadar istekten sonra işçi yenilenir (yavaş bellek birikimine karşı).</summary>
    public int RecycleAfter { get; init; } = 500;
    /// <summary>İşçi başına özel bellek tavanı (Job Object); aşan işçi sonlanır. 0 = sınırsız.</summary>
    public long MemoryLimitBytes { get; init; } = 256L * 1024 * 1024;
}

/// <summary>
/// İçerik indeksine metin besleyen çıkarıcı işçiyi (Rust, ayrı süreç) yönetir: tek işçi, sıralı istek,
/// süre sınırı, çökmede yeniden başlatma, N istekte bir yenileme, bellek tavanı ve "başarısız" kaydı.
/// Frunner kapanır ya da çökerse işçi de ölür (Job Object KILL_ON_JOB_CLOSE).
/// </summary>
public sealed class ExtractSupervisor : Content.IContentExtractor, IDisposable
{
    private readonly ExtractSupervisorOptions _o;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly nint _job;
    private Process? _proc;
    private Stream? _in, _out;
    private int _served;
    private bool _disposed;

    public ExtractSupervisor(ExtractSupervisorOptions options)
    {
        _o = options;
        _job = OperatingSystem.IsWindows() ? JobObject.Create(options.MemoryLimitBytes) : 0;
    }

    /// <summary>İşçinin başlatılma sayısı (deneme ve tanı için).</summary>
    public int Starts { get; private set; }

    /// <summary>Zaman aşımı ya da çökme yüzünden atlanan dosya sayısı.</summary>
    public int FailedCount { get { lock (_failed) return _failed.Count; } }

    /// <summary>Başarısız kaydını siler (dosya değişince de otomatik geçersiz olur).</summary>
    public void ForgetFailures() { lock (_failed) _failed.Clear(); }

    public async Task<ExtractResult> ExtractAsync(string path, int capBytes, CancellationToken ct = default)
    {
        var stamp = Stamp(path);
        lock (_failed)
            if (_failed.TryGetValue(path, out var s) && s == stamp)
                return ExtractResult.Fail("daha önce başarısız oldu (atlandı)");

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_proc is { HasExited: true } || (_proc is not null && _served >= _o.RecycleAfter)) StopWorker();
            if (_proc is null) StartWorker();

            var pathBytes = Encoding.UTF8.GetBytes(path);
            var req = new byte[4 + pathBytes.Length + 4];
            BitConverter.TryWriteBytes(req.AsSpan(0, 4), pathBytes.Length);
            pathBytes.CopyTo(req, 4);
            BitConverter.TryWriteBytes(req.AsSpan(4 + pathBytes.Length, 4), capBytes);

            var proc = _proc!;
            using var timer = new CancellationTokenSource(_o.Timeout);
            using var reg = timer.Token.Register(() => Kill(proc));
            try
            {
                await _in!.WriteAsync(req, ct).ConfigureAwait(false);
                await _in.FlushAsync(ct).ConfigureAwait(false);
                var result = await ReadResponseAsync(_out!, ct).ConfigureAwait(false);
                _served++;
                return result;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                StopWorker(); // yarım kalmış cevap akışta kalmasın
                throw;
            }
            catch (Exception e) when (e is IOException or EndOfStreamException or ObjectDisposedException or InvalidOperationException)
            {
                bool timedOut = timer.IsCancellationRequested;
                StopWorker();
                var reason = timedOut ? "zaman aşımı" : "işçi çöktü ya da bellek tavanını aştı";
                lock (_failed) _failed[path] = stamp;
                return ExtractResult.Fail(reason);
            }
        }
        finally { _gate.Release(); }
    }

    private static string Stamp(string path)
    {
        try { var fi = new FileInfo(path); return $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}"; }
        catch (Exception) { return ""; }
    }

    private static async Task<ExtractResult> ReadResponseAsync(Stream s, CancellationToken ct)
    {
        var head = new byte[2 + 4];
        await s.ReadExactlyAsync(head, ct).ConfigureAwait(false);
        var status = (ExtractStatus)head[0];
        bool truncated = head[1] != 0;
        var reason = await ReadBlockAsync(s, BitConverter.ToInt32(head, 2), ct).ConfigureAwait(false);
        var lenBuf = new byte[4];
        await s.ReadExactlyAsync(lenBuf, ct).ConfigureAwait(false);
        var text = await ReadBlockAsync(s, BitConverter.ToInt32(lenBuf, 0), ct).ConfigureAwait(false);
        return new ExtractResult(status, text, truncated, reason.Length == 0 ? null : reason);
    }

    private static async Task<string> ReadBlockAsync(Stream s, int length, CancellationToken ct)
    {
        if (length < 0 || length > 128 * 1024 * 1024) throw new IOException("geçersiz çerçeve");
        if (length == 0) return "";
        var buf = new byte[length];
        await s.ReadExactlyAsync(buf, ct).ConfigureAwait(false);
        return Encoding.UTF8.GetString(buf);
    }

    private void StartWorker()
    {
        var psi = new ProcessStartInfo(_o.ExePath, _o.Arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        var p = Process.Start(psi) ?? throw new IOException("işçi başlatılamadı");
        if (_job != 0) JobObject.Assign(_job, p);
        p.ErrorDataReceived += static (_, _) => { };
        p.BeginErrorReadLine();
        _proc = p;
        _in = p.StandardInput.BaseStream;
        _out = p.StandardOutput.BaseStream;
        _served = 0;
        Starts++;
    }

    private void StopWorker()
    {
        var p = _proc;
        _proc = null;
        _served = 0;
        if (p is null) return;
        try { _in?.Close(); } catch (Exception) { /* süreç zaten gitmiş olabilir */ }
        try
        {
            if (!p.WaitForExit(500)) Kill(p);
        }
        catch (Exception) { /* yok say */ }
        p.Dispose();
        _in = null;
        _out = null;
    }

    private static void Kill(Process p)
    {
        try { p.Kill(true); } catch (Exception) { /* zaten çıkmış */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _gate.Wait();
        try
        {
            _disposed = true;
            StopWorker();
            if (_job != 0) JobObject.Close(_job);
        }
        finally { _gate.Release(); }
    }
}
