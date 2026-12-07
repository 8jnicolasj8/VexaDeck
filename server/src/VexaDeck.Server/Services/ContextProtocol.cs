using System.Text.Json;

namespace VexaDeck.Server.Services;

/// <summary>
/// The shared context wire contract (protocol/vectors/*.json). Both the C#
/// server and the Kotlin app are tested against the same files, so a field
/// rename cannot silently break one side.
/// </summary>
internal static class ContextProtocol
{
    public const int Version = 1;

    public static object Payload(ContextSnapshot snapshot) => new
    {
        seq = snapshot.Seq,
        boardId = snapshot.BoardId,
        modeId = snapshot.ModeId,
        process = snapshot.Process,
        reason = snapshot.Reason,
        pinned = snapshot.Pinned,
        epoch = snapshot.Epoch,
    };

    public static string ContextChanged(ContextSnapshot snapshot, string? id = null) =>
        JsonSerializer.Serialize(new
        {
            v = 3,
            t = "context.changed",
            id,
            d = Payload(snapshot)
        }, ConfigService.JsonOptions);

    /// <summary>Reads the `context.ack` the phone sends after drawing (E4).</summary>
    public static ContextAck ParseAck(JsonElement root)
    {
        var data = root.TryGetProperty("d", out var d) && d.ValueKind == JsonValueKind.Object ? d : root;
        var seq = data.TryGetProperty("seq", out var seqEl) && seqEl.TryGetInt32(out var parsed) ? parsed : -1;
        var applied = data.TryGetProperty("applied", out var appliedEl) && appliedEl.ValueKind == JsonValueKind.True;
        return new ContextAck(
            seq,
            ReadString(data, "epoch") ?? "",
            applied,
            ReadString(data, "boardId") ?? "",
            ReadString(data, "modeId") ?? "",
            ReadString(data, "reason"));
    }

    private static string? ReadString(JsonElement data, string name) =>
        data.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
}

internal sealed record ContextAck(int Seq, string Epoch, bool Applied, string BoardId, string ModeId, string? Reason);
