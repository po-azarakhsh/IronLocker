using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace IronLock.Service;

internal sealed class NamedPipeServer(string name, SecurityIdentifier owner)
{
    private NamedPipeServerStream Create()
    {
        var acl = new PipeSecurity();
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
            PipeAccessRights.FullControl,AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),
            PipeAccessRights.FullControl,AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(owner,PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut,1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 4096,4096,acl);
    }

    public async Task Serve(Func<Request, State> handle, CancellationToken stop)
    {
        await using var server = Create();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await server.WaitForConnectionAsync(stop);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var call = await PipeProtocol.Read<Call>(server, 256 * 1024, timeout.Token);
                if (call.Jsonrpc != "2.0" || call.Method != "ironlock" || call.Params == null)
                {
                    await PipeProtocol.Write(server,new Response(null,"Cannot process this request.",call.Id),timeout.Token);
                    continue;
                }
                Response response;
                try { response = new(handle(call.Params),null,call.Id); }
                catch (Exception e)
                {
                    response = new(null, e is ArgumentException or InvalidOperationException ? e.Message : "Cannot process this request.", call.Id);
                }
                await PipeProtocol.Write(server,response,timeout.Token);
                // Client acknowledges receipt before we disconnect and discard the pipe buffer.
                await server.ReadAsync(new byte[1], timeout.Token);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException) { }
            finally { if (server.IsConnected) server.Disconnect(); }
        }
    }
}
