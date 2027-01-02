using System.Text.Json;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>Serializes the draft marker contract only. No I/O or authorization.</summary>
public static class ProspectiveMarkerWire
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static byte[] SerializeDraft(ProspectiveMarkerDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return JsonSerializer.SerializeToUtf8Bytes(draft, Options);
    }
}
