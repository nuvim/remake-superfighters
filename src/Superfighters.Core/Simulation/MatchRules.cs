using System.Text.Json.Serialization;

namespace Superfighters.Core.Simulation;

/// <summary>
/// Configurable air Jump-Kick ("voadora") feel:
/// - RemakeEnhanced (default): adds satisfying recoil bounce-back off struck targets.
/// - ClassicFlash: 1:1 original Flash superfighters.swf behavior (no recoil bounce-back).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JumpKickMode
{
    RemakeEnhanced,
    ClassicFlash
}
