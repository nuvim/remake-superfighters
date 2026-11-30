using System.Text.Json.Serialization;

namespace Superfighters.Core.Telemetry;

public enum TelemetrySeverity
{
    Info,
    Warn,
    Error
}

public sealed class TelemetryEvent
{
    public int Tick { get; set; }
    public string TimestampUtc { get; set; } = DateTime.UtcNow.ToString("O");
    public string Category { get; set; } = "sim";
    public string EventType { get; set; } = string.Empty;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TelemetrySeverity Severity { get; set; } = TelemetrySeverity.Info;
    public int? PlayerId { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public Dictionary<string, object?>? Data { get; set; }
}
