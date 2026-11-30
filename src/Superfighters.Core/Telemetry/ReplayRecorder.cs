using System.Text.Json;
using Superfighters.Core.Simulation;

namespace Superfighters.Core.Telemetry;

public sealed class ReplayPlayerInit
{
    public int PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int CharacterIndex { get; set; }
    public int Team { get; set; }
    public double SpawnX { get; set; }
    public double SpawnY { get; set; }
}

public sealed class ReplayTickInputs
{
    public int Tick { get; set; }
    public List<ushort> ButtonsByPlayer { get; set; } = new();
}

public sealed class ReplayData
{
    public string FormatVersion { get; set; } = "sfrep-1";
    public string MapId { get; set; } = "storage";
    public ulong Seed { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public ulong ExpectedFinalHash { get; set; }
    public List<ReplayPlayerInit> Players { get; set; } = new();
    public List<ReplayTickInputs> Ticks { get; set; } = new();
}

/// <summary>
/// Records deterministic input streams so any play session or F9 bug capture can be
/// exported as a .sfrep file and replayed bit-for-bit inside headless xUnit tests.
/// </summary>
public sealed class ReplayRecorder
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private readonly ReplayData _data = new();

    public ReplayData Data => _data;

    public void BeginSession(string mapId, ulong seed, string contentHash, IEnumerable<ReplayPlayerInit> players)
    {
        _data.MapId = mapId;
        _data.Seed = seed;
        _data.ContentHash = contentHash;
        _data.Players.Clear();
        _data.Players.AddRange(players);
        _data.Ticks.Clear();
        _data.ExpectedFinalHash = 0;
    }

    public void RecordTick(int tick, IReadOnlyList<InputButtons> buttons)
    {
        var row = new ReplayTickInputs { Tick = tick, ButtonsByPlayer = new List<ushort>(buttons.Count) };
        for (int i = 0; i < buttons.Count; i++)
            row.ButtonsByPlayer.Add((ushort)buttons[i]);
        _data.Ticks.Add(row);
    }

    public void Save(string filePath, ulong finalHash)
    {
        _data.ExpectedFinalHash = finalHash;
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(_data, JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public static ReplayData Load(string filePath)
    {
        string json = File.ReadAllText(filePath);
        return JsonSerializer.Deserialize<ReplayData>(json, JsonOptions)
               ?? throw new InvalidDataException($"Invalid replay file: {filePath}");
    }
}
