using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Simulation;

/// <summary>
/// Deterministic 1:1 port of Code/Handler/Maps.as:157-594 (GenerateMapTutorial).
/// Drives all 15 official interactive lessons -> Step 16 completion, auto-respawns the Lesson 13 crate,
/// and auto-revives the player at REVIVE (124, 199) if knocked out.
/// </summary>
public sealed class TutorialModeController
{
    public const int TotalLessons = 15;
    public const int CompletedStep = 16;

    // Exact SWF markers from DefineSprite_2549 Frame 1 (Maps.as:376-573)
    private static readonly (double X, double Y) Target1 = (323, 55);
    private static readonly (double X, double Y) Target2 = (323, 95);
    private static readonly (double X, double Y) Target3 = (323, 135);
    private static readonly (double X, double Y) Target4 = (24, 55);
    private static readonly (double X, double Y) Target5 = (24, 135);
    private static readonly (double X, double Y) Grenade1 = (279, 202);
    private static readonly (double X, double Y) Grenade2 = (69, 202);
    private static readonly (double X, double Y) CratePos = (174, 199);
    private static readonly (double X, double Y) RevivePos = (124, 199);

    public int CurrentStep { get; private set; } = 1;
    public bool Completed => CurrentStep >= CompletedStep;

    // Sub-progress flags exposed for HUD checkmarks
    public bool MovedLeft { get; private set; }
    public bool MovedRight { get; private set; }
    public bool Jumped { get; private set; }
    public bool Crouched { get; private set; }
    public bool SprintedLeft { get; private set; }
    public bool SprintedRight { get; private set; }
    public int TargetsRemaining => CountAliveTargets();

    private bool _step1Init;
    private double _prevX = double.NaN;
    private bool _step4Init;
    private double _step4PrevX = double.NaN;
    private Player? _trainingBot;
    private B2Body? _trackedWeapon;
    private B2Body? _trackedCrate;
    private readonly List<B2Body> _activeTargets = new(4);

    public TutorialModeController() => Reset();

    public void Reset()
    {
        CurrentStep = 1;
        MovedLeft = false;
        MovedRight = false;
        Jumped = false;
        Crouched = false;
        SprintedLeft = false;
        SprintedRight = false;
        _step1Init = false;
        _prevX = double.NaN;
        _step4Init = false;
        _step4PrevX = double.NaN;
        _trainingBot = null;
        _trackedWeapon = null;
        _trackedCrate = null;
        _activeTargets.Clear();
    }

    public void Update(GameSimulation sim, double gameSpeed)
    {
        if (sim.Players.Count == 0) return;
        var p0 = sim.Players[0];

        // Auto-revive at REVIVE marker (Maps.as:570-574)
        if (p0.State.Hp <= 0 || p0.State.IgnoreMe)
        {
            p0.Revive(RevivePos.X, RevivePos.Y);
            return;
        }

        if (Completed) return;

        switch (CurrentStep)
        {
            case 1: UpdateStep1Move(p0); break;
            case 2: UpdateStep2JumpCrouch(p0); break;
            case 3: UpdateStep3Roll(p0); break;
            case 4: UpdateStep4Sprint(p0); break;
            case 5: UpdateStep5Dive(sim, p0); break;
            case 6: UpdateStep6Melee(sim, p0); break;
            case 7: UpdateStep7PickupPistol(sim, p0); break;
            case 8: UpdateStep8PistolTargets(sim, p0); break;
            case 9: UpdateStep9SwapRifle(sim, p0); break;
            case 10: UpdateStep10RifleTargets(sim, p0); break;
            case 11: UpdateStep11PickupGrenade(sim, p0); break;
            case 12: UpdateStep12GrenadeTargets(sim); break;
            case 13: UpdateStep13Cover(sim, p0); break;
            case 14: UpdateStep14PickupSlowmo(p0); break;
            case 15: UpdateStep15UseSlowmo(sim, p0); break;
        }
    }

    private void UpdateStep1Move(Player p0)
    {
        if (!_step1Init)
        {
            p0.State.CurrentRangeWeapon = null;
            p0.State.CurrentThrowableWeapon = null;
            p0.State.CurrentMeleeWeapon = null;
            p0.State.CurrentPowerupWeapon = null;
            _prevX = p0.MidPosX;
            _step1Init = true;
            return;
        }

        if (_prevX - 1.0 > p0.MidPosX) MovedLeft = true;
        else if (_prevX + 1.0 < p0.MidPosX) MovedRight = true;
        _prevX = p0.MidPosX;

        if (MovedLeft && MovedRight)
            CurrentStep = 2;
    }

    private void UpdateStep2JumpCrouch(Player p0)
    {
        if (p0.State.Jumping) Jumped = true;
        if (p0.State.Kneeling) Crouched = true;
        if (Jumped && Crouched)
            CurrentStep = 3;
    }

    private void UpdateStep3Roll(Player p0)
    {
        if (p0.State.Rolling)
            CurrentStep = 4;
    }

    private void UpdateStep4Sprint(Player p0)
    {
        if (!_step4Init)
        {
            _step4PrevX = p0.MidPosX;
            _step4Init = true;
            return;
        }

        if (p0.State.Sprinting)
        {
            if (_step4PrevX - 0.5 > p0.MidPosX) SprintedLeft = true;
            else if (_step4PrevX + 0.5 < p0.MidPosX) SprintedRight = true;
        }
        _step4PrevX = p0.MidPosX;

        if (SprintedLeft && SprintedRight)
            CurrentStep = 5;
    }

    private void UpdateStep5Dive(GameSimulation sim, Player p0)
    {
        if (!p0.State.Diving) return;

        double botX = p0.MidPosX < 170.0 ? p0.MidPosX + 60.0 : p0.MidPosX - 60.0;
        _trainingBot = sim.SpawnRuntimePlayer(new PlayerSpawnConfig
        {
            PlayerId = 50,
            Name = "TARGET BOT",
            CharacterIndex = 2,
            Team = 2,
            IsBot = true,
            BotDifficulty = BotDifficultyPreset.Easy,
            SpawnX = Math.Clamp(botX, 45.0, 300.0),
            SpawnY = 198.0
        }, giveDefaultLoadout: false);
        _trainingBot.BotPaused = true;
        CurrentStep = 6;
    }

    private void UpdateStep6Melee(GameSimulation sim, Player p0)
    {
        if (_trainingBot == null || _trainingBot.State.Hp > 0) return;

        double wpnX = p0.MidPosX < 170.0 ? p0.MidPosX + 60.0 : p0.MidPosX - 60.0;
        _trackedWeapon = SpawnTutorialWeapon(sim, "PISTOL", Math.Clamp(wpnX, 45.0, 300.0), 203.0, infiniteAmmo: true);
        CurrentStep = 7;
    }

    private void UpdateStep7PickupPistol(GameSimulation sim, Player p0)
    {
        bool picked = (_trackedWeapon == null || _trackedWeapon.IsDestroyed)
                   || string.Equals(p0.State.CurrentRangeWeapon?.Id, "PISTOL", StringComparison.OrdinalIgnoreCase);
        if (!picked) return;

        _activeTargets.Clear();
        SpawnTarget(sim, "TUTORIAL_TARGET", Target1);
        SpawnTarget(sim, "TUTORIAL_TARGET", Target2);
        SpawnTarget(sim, "TUTORIAL_TARGET", Target3);
        CurrentStep = 8;
    }

    private void UpdateStep8PistolTargets(GameSimulation sim, Player p0)
    {
        if (CountAliveTargets() > 0) return;

        double wpnX = p0.MidPosX < 170.0 ? p0.MidPosX + 60.0 : p0.MidPosX - 60.0;
        _trackedWeapon = SpawnTutorialWeapon(sim, "RIFLE", Math.Clamp(wpnX, 45.0, 300.0), 203.0, infiniteAmmo: true);
        CurrentStep = 9;
    }

    private void UpdateStep9SwapRifle(GameSimulation sim, Player p0)
    {
        bool picked = (_trackedWeapon == null || _trackedWeapon.IsDestroyed)
                   || string.Equals(p0.State.CurrentRangeWeapon?.Id, "RIFLE", StringComparison.OrdinalIgnoreCase);
        if (!picked) return;

        _activeTargets.Clear();
        SpawnTarget(sim, "TUTORIAL_TARGET", Target1);
        SpawnTarget(sim, "TUTORIAL_TARGET", Target3);
        SpawnTarget(sim, "TUTORIAL_TARGET_R", Target4);
        SpawnTarget(sim, "TUTORIAL_TARGET_R", Target5);
        CurrentStep = 10;
    }

    private void UpdateStep10RifleTargets(GameSimulation sim, Player p0)
    {
        if (CountAliveTargets() > 0) return;

        double wpnX = p0.MidPosX < 170.0 ? 210.0 : 130.0;
        _trackedWeapon = SpawnTutorialWeapon(sim, "GRENADE", wpnX, 203.0, infiniteAmmo: true);
        CurrentStep = 11;
    }

    private void UpdateStep11PickupGrenade(GameSimulation sim, Player p0)
    {
        if (p0.State.CurrentRangeWeapon != null && !p0.State.Aiming)
            p0.State.CurrentRangeWeapon = null;

        bool picked = (_trackedWeapon == null || _trackedWeapon.IsDestroyed)
                   || (p0.State.CurrentThrowableWeapon != null && p0.State.CurrentThrowableWeapon.Ammo > 0);
        if (!picked) return;

        _activeTargets.Clear();
        SpawnTarget(sim, "TUTORIAL_TARGET", Grenade1);
        SpawnTarget(sim, "TUTORIAL_TARGET_R", Grenade2);
        CurrentStep = 12;
    }

    private void UpdateStep12GrenadeTargets(GameSimulation sim)
    {
        if (CountAliveTargets() > 0) return;

        _trackedCrate = sim.MapRuntime.SpawnPremadeObject("CRATE", CratePos.X / B2Settings.PixelsPerMeter, CratePos.Y / B2Settings.PixelsPerMeter);
        CurrentStep = 13;
    }

    private void UpdateStep13Cover(GameSimulation sim, Player p0)
    {
        if (p0.State.CurrentThrowableWeapon != null && p0.State.CurrentThrowableWeapon.Ammo > 0 && !p0.State.Aiming)
        {
            p0.State.CurrentThrowableWeapon.InfiniteAmmo = false;
            p0.State.CurrentThrowableWeapon = null;
        }

        if (_trackedCrate == null || _trackedCrate.IsDestroyed)
        {
            _trackedCrate = sim.MapRuntime.SpawnPremadeObject("CRATE", CratePos.X / B2Settings.PixelsPerMeter, CratePos.Y / B2Settings.PixelsPerMeter);
        }

        if (!p0.State.TakingCover) return;

        double wpnX = p0.MidPosX < 170.0 ? p0.MidPosX + 65.0 : p0.MidPosX - 65.0;
        wpnX = Math.Clamp(wpnX, 60.0, 285.0);
        SpawnTutorialWeapon(sim, "RIFLE", wpnX - 15.0, 203.0, infiniteAmmo: false);
        _trackedWeapon = SpawnTutorialWeapon(sim, "SLOMO10", wpnX + 15.0, 203.0, infiniteAmmo: false);
        CurrentStep = 14;
    }

    private void UpdateStep14PickupSlowmo(Player p0)
    {
        bool picked = (_trackedWeapon == null || _trackedWeapon.IsDestroyed)
                   || p0.State.CurrentPowerupWeapon != null;
        if (!picked) return;

        CurrentStep = 15;
    }

    private void UpdateStep15UseSlowmo(GameSimulation sim, Player p0)
    {
        if (p0.State.CurrentPowerupWeapon != null) return;

        CurrentStep = CompletedStep;
        sim.SetMatchOver(winnerPlayerId: p0.PlayerNr, winnerTeam: 1);
    }

    private int CountAliveTargets()
    {
        int alive = 0;
        for (int i = 0; i < _activeTargets.Count; i++)
        {
            if (!_activeTargets[i].IsDestroyed)
                alive++;
        }
        return alive;
    }

    private void SpawnTarget(GameSimulation sim, string typeName, (double X, double Y) pos)
    {
        var body = sim.MapRuntime.SpawnPremadeObject(typeName, pos.X / B2Settings.PixelsPerMeter, pos.Y / B2Settings.PixelsPerMeter);
        if (body != null)
        {
            body.PutToSleep();
            _activeTargets.Add(body);
        }
    }

    private static B2Body? SpawnTutorialWeapon(GameSimulation sim, string weaponId, double xPx, double yPx, bool infiniteAmmo)
    {
        if (!sim.Content.Weapons.TryGetValue(weaponId, out var def))
            return null;
        var inst = new WeaponInstance(def) { InfiniteAmmo = infiniteAmmo };
        var body = sim.MapRuntime.SpawnWeaponPickup(inst, xPx, yPx, velX: 0, velY: 0, angularVelocity: 0);
        body.PutToSleep();
        return body;
    }
}
