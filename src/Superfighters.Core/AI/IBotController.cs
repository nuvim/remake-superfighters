using Superfighters.Core.Simulation;

namespace Superfighters.Core.AI;

/// <summary>
/// Extensible bot decision interface (ready for v2.0 Deluxe ruleset behaviors such as
/// ledge-grabbing, weapon throwing, and manual blocking without modifying callers).
/// </summary>
public interface IBotController
{
    BotDifficultyPreset Difficulty { get; set; }
    InputFrame[] ComputeInputs(GameSimulation sim);
    void Reset();
}
