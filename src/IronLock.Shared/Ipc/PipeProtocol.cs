using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IronLock.Shared;

// A closed set of commands: clients cannot replace a session or submit a new timer state.
public enum Op
{
    Status, SaveProfile, RemoveProfile, Start, StartCustom, Add, Extend, Upgrade, Cancel,
    PreparePass, ActivatePass, Relock, Forfeit, Challenge, Answer, Escape,
    SaveSchedule, RemoveSchedule, SaveBudget, RemoveBudget, Foreground, TabBlocked
}

public sealed record Request(Op Method, Guid Id = default, BlockProfile? Profile = null,
    LockOptions? Options = null, int Minutes = 0, string[]? Items = null,
    string Text = "", ScheduleRule? Schedule = null, AllowanceBudget? Budget = null, int Seconds = 0);
public sealed record Call(Request Params, long Id, string Jsonrpc = "2.0", string Method = "ironlock");
public sealed record Response(State? Result, string? Error, long Id, string Jsonrpc = "2.0");

public static class PipeProtocol
{
    public const string Name = "IronLockIPC";
    public const string UserName = "IronLockIPC.User";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        IgnoreReadOnlyProperties = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task Write<T>(Stream stream, T data, CancellationToken ct)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(data, Json);
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, body.Length);
        await stream.WriteAsync(length, ct);
        await stream.WriteAsync(body, ct);
    }

    public static async Task<T> Read<T>(Stream stream, int limit, CancellationToken ct)
    {
        byte[] buffer = new byte[4];
        await stream.ReadExactlyAsync(buffer, ct);
        int size = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        if (size <= 0 || size > limit) throw new InvalidDataException("Invalid frame size.");
        buffer = new byte[size];
        await stream.ReadExactlyAsync(buffer, ct);
        return JsonSerializer.Deserialize<T>(buffer, Json) ?? throw new InvalidDataException("Empty message.");
    }

    public static State Copy(State state) =>
        JsonSerializer.Deserialize<State>(JsonSerializer.SerializeToUtf8Bytes(state, Json), Json)!;
}
