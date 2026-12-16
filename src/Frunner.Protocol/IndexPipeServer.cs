using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Frunner.Protocol;

/// <summary>
/// Her bağlantı için ayrı görev; bir istemcinin hatası diğerlerini ve dinleme döngüsünü etkilemez.
/// Servis LocalSystem olarak çalışır; normal kullanıcılar bağlanabilsin diye Authenticated Users'a
/// okuma/yazma verilir. İlk örnek FirstPipeInstance ile açılır: ad başka bir süreçte zaten varsa
/// (ad kapma) RunAsync hemen hata verir. Sonraki beklenmeyen hatalar onError'a bildirilip atlanır.
/// </summary>
public sealed class IndexPipeServer(IIndexHandler handler, string pipeName = Wire.PipeName, Action<Exception>? onError = null)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var first = true;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            NamedPipeServerStream pipe;
            try
            {
                pipe = CreatePipe(first);
            }
            catch (Exception ex) when (!first && ex is IOException or UnauthorizedAccessException)
            {
                onError?.Invoke(ex);
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
                continue;
            }
            first = false;

            try
            {
                await pipe.WaitForConnectionAsync(ct);
            }
            catch (IOException ex)
            {
                await pipe.DisposeAsync();
                onError?.Invoke(ex);
                continue;
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }
            _ = Task.Run(() => HandleClientAsync(pipe, ct), CancellationToken.None);
        }
    }

    NamedPipeServerStream CreatePipe(bool first)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        // Test ve geliştirme: sunucuyu çalıştıran kullanıcı da tam yetkili (yeni örnek açabilmek için).
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!,
            PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            first ? PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance : PipeOptions.Asynchronous, 0, 0, security);
    }

    async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using var _ = pipe;
        try
        {
            while (await Wire.ReadAsync(pipe, ct, Wire.MaxRequestFrame) is { } frame)
            {
                using var body = frame.Body;
                try
                {
                    switch (frame.Type)
                    {
                        case MessageType.Search:
                            var response = handler.Search(Wire.ReadSearchRequest(body));
                            await Wire.WriteAsync(pipe, MessageType.SearchResult, w => Wire.WriteSearchResponse(w, response), ct);
                            break;
                        case MessageType.Status:
                            var status = handler.Status();
                            await Wire.WriteAsync(pipe, MessageType.StatusResult, w => Wire.WriteStatusResponse(w, status), ct);
                            break;
                        default:
                            await Wire.WriteAsync(pipe, MessageType.Error, w => w.Write($"Bilinmeyen mesaj: {frame.Type}"), ct);
                            break;
                    }
                }
                catch (Exception ex) when (ex is not (IOException or OperationCanceledException))
                {
                    await Wire.WriteAsync(pipe, MessageType.Error, w => w.Write(ex.Message), ct);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidDataException or EndOfStreamException)
        {
            // İstemci koptu ya da bozuk veri gönderdi: yalnızca bu bağlantı kapanır.
        }
    }
}
