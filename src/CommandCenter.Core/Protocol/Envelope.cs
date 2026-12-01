using System.Text.Json;
using System.Text.Json.Serialization;

namespace CommandCenter.Core.Protocol;

/// <summary>WS metin çerçevesi zarfı (docs/faz1/04-protokol.md §2).</summary>
public sealed record Envelope
{
    [JsonPropertyName("t")] public required string T { get; init; }
    [JsonPropertyName("id")] public long? Id { get; init; }
    [JsonPropertyName("op")] public required string Op { get; init; }
    [JsonPropertyName("ts")] public long? Ts { get; init; }
    [JsonPropertyName("d")] public JsonElement? D { get; init; }

    public const string Request = "req";
    public const string Response = "res";
    public const string Event = "evt";
    public const string Error = "err";

    public static Envelope Req(long id, string op, object? body = null) => Make(Request, id, op, body);
    public static Envelope Res(long id, string op, object? body = null) => Make(Response, id, op, body);
    public static Envelope Evt(string op, object? body = null) => Make(Event, null, op, body);

    public static Envelope Err(long? id, string op, string code, string? message = null, bool retry = false, long? retryAfterMs = null) =>
        Make(Error, id, op, new ErrorBody(code, message, retry, retryAfterMs));

    private static Envelope Make(string t, long? id, string op, object? body) => new()
    {
        T = t,
        Id = id,
        Op = op,
        Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        D = JsonSerializer.SerializeToElement(body ?? new { }, body?.GetType() ?? typeof(object), ProtocolJson.Options),
    };

    public T1 Body<T1>()
    {
        if (D is not { } d || d.ValueKind != JsonValueKind.Object)
            throw new ProtocolException(ErrorCodes.BadRequest, "gövde (d) eksik");
        try
        {
            return d.Deserialize<T1>(ProtocolJson.Options)
                   ?? throw new ProtocolException(ErrorCodes.BadRequest, "gövde boş");
        }
        catch (JsonException ex)
        {
            throw new ProtocolException(ErrorCodes.BadRequest, $"gövde çözümlenemedi: {ex.Message}");
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, ProtocolJson.Options);

    public static Envelope Parse(string json)
    {
        Envelope? env;
        try { env = JsonSerializer.Deserialize<Envelope>(json, ProtocolJson.Options); }
        catch (JsonException ex) { throw new ProtocolException(ErrorCodes.BadRequest, $"geçersiz JSON: {ex.Message}"); }
        if (env is null || string.IsNullOrWhiteSpace(env.Op) || string.IsNullOrWhiteSpace(env.T))
            throw new ProtocolException(ErrorCodes.BadRequest, "zarf alanları eksik");
        if (env.T is not (Request or Response or Event or Error))
            throw new ProtocolException(ErrorCodes.BadRequest, $"bilinmeyen tür: {env.T}");
        if (env.T is Request or Response or Error && env.Id is null)
            throw new ProtocolException(ErrorCodes.BadRequest, "id eksik");
        return env;
    }
}

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DictionaryKeyPolicy = null,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        return o;
    }

    /// <summary>Yapılandırma dosyaları için okunabilir biçim.</summary>
    public static readonly JsonSerializerOptions Pretty = new(Options) { WriteIndented = true };
}

public sealed class ProtocolException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
