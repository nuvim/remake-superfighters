using System.Buffers.Binary;
using Superfighters.Content;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// Regression & parity test suite for v0.5.0:
/// - Four user-reported playtest fixes (Down+N pickup, falling-on-player combo knockdown,
///   Boris/8-character atlas slicing with zero right-edge clipping, SLOMO05/SLOMO10/melee/heal MaxAmmo).
/// - Empty firearm fade-out via WeaponDropPayload.BodyData.UpdateFunction.
/// - storage.json ConditionalGroup mutual exclusion (office_table vs office_desk).
/// - AnomalyWatchdog error triggers + valid ballistic fall tolerance.
/// - TickRingBuffer wrap-around & detached clone safety.
/// - ModLoader resilience against malformed mod.json & CRLF/LF hash normalization.
/// </summary>
public sealed class V050FixesAndParityTests
{
    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    [Theory]
    [InlineData("FISTS", 3)]
    [InlineData("MACHETE", 3)]
    [InlineData("AXE", 3)]
    [InlineData("SWORD", 3)]
    [InlineData("SLOMO05", 5)]
    [InlineData("SLOMO10", 10)]
    [InlineData("PILLS", 25)]
    [InlineData("MEDKIT", 50)]
    public void MeleeAndPowerupWeaponsHaveExactFlashMaxAmmo(string weaponId, int expectedMaxAmmo)
    {
        var reg = LoadBase();
        Assert.True(reg.Weapons.TryGetValue(weaponId, out var def), $"Weapon '{weaponId}' missing from registry.");
        Assert.Equal(expectedMaxAmmo, def.MaxAmmo);
        var inst = new WeaponInstance(def);
        Assert.Equal(expectedMaxAmmo, inst.Ammo);
    }

    [Theory]
    [InlineData("PISTOL")]
    [InlineData("AXE")]
    [InlineData("SWORD")]
    [InlineData("MACHETE")]
    [InlineData("PILLS")]
    [InlineData("MEDKIT")]
    [InlineData("SLOMO05")]
    [InlineData("SLOMO10")]
    public void DownPlusMeleePicksUpOrSwapsAllWeaponAndPowerupTypes(string weaponId)
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 5001UL, spawnDynamicObjects: false) { AutoManageRounds = false };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Boris", CharacterIndex = 2, Team = 1, SpawnX = 200, SpawnY = 272 }
        }, startWithCountdown: false);
        var p0 = sim.GetPlayer(0)!;
        // Pre-occupy every slot so we explicitly exercise manual Down + Melee (N) pickup/swap rather than auto-pickup
        p0.GiveWeapon("RIFLE");
        p0.GiveWeapon(weaponId == "SWORD" ? "AXE" : "SWORD");
        p0.GiveWeapon(weaponId == "SLOMO05" ? "SLOMO10" : "SLOMO05");
        p0.State.SetForceHp(50);

        for (int i = 0; i < 4; i++) sim.Step();

        var body = sim.MapRuntime.SpawnWeaponPickup(new WeaponInstance(reg.Weapons[weaponId]), 203, 270, 0, 0);
        body.PutToSleep();
        sim.Step();

        // Hold Down only (without Kneel flag, matching raw arrow-down + N key combinations) then press Melee
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Down) });
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Down | InputButtons.Melee) });
        sim.Step();

        Assert.True(body.IsDestroyed, $"Expected Down + Melee to pick up {weaponId}.");
        switch (weaponId)
        {
            case "PISTOL":
                Assert.Equal("PISTOL", p0.State.CurrentRangeWeapon?.Id);
                break;
            case "AXE":
            case "SWORD":
            case "MACHETE":
                Assert.Equal(weaponId, p0.State.CurrentMeleeWeapon?.Id);
                break;
            case "SLOMO05":
            case "SLOMO10":
                Assert.Equal(weaponId, p0.State.CurrentPowerupWeapon?.Id);
                break;
            case "PILLS":
                Assert.True(p0.State.Hp > 50, "Expected PILLS pickup to heal wounded fighter.");
                break;
            case "MEDKIT":
                Assert.True(p0.State.Hp >= 99, "Expected MEDKIT pickup to restore +50 HP.");
                break;
        }
    }

    [Fact]
    public void MeleeAndPowerupDropsPersistWhileEmptyFirearmFadesOutViaUpdateFunction()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 5002UL, spawnDynamicObjects: false) { AutoManageRounds = false };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 120, SpawnY = 272 }
        }, startWithCountdown: false);

        var sword = sim.MapRuntime.SpawnWeaponPickup(new WeaponInstance(reg.Weapons["SWORD"]), 220, 268, 0, 0);
        var slomo = sim.MapRuntime.SpawnWeaponPickup(new WeaponInstance(reg.Weapons["SLOMO05"]), 245, 268, 0, 0);
        var emptyPistol = sim.MapRuntime.SpawnWeaponPickup(new WeaponInstance(reg.Weapons["PISTOL"], ammoOverride: 0), 270, 268, 0, 0);
        sword.PutToSleep();
        slomo.PutToSleep();
        emptyPistol.PutToSleep();

        for (int t = 0; t < 260; t++) sim.Step();

        Assert.False(sword.IsDestroyed, "Sleeping SWORD drop must NOT autodestruct.");
        Assert.False(slomo.IsDestroyed, "Sleeping SLOMO05 drop must NOT autodestruct.");
        Assert.True(emptyPistol.IsDestroyed, "Empty firearm drop must fade out and destroy via WeaponDropPayload.BodyData.UpdateFunction.");
    }

    [Theory]
    [InlineData("SLOMO05")]
    [InlineData("SLOMO10")]
    public void SlomoPowerupPickupActivatesWorldSlowmoAndCancelsCleanly(string powerupId)
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 5003UL, spawnDynamicObjects: false) { AutoManageRounds = false };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Boris", CharacterIndex = 2, Team = 1, SpawnX = 200, SpawnY = 272 }
        }, startWithCountdown: false);
        var p0 = sim.GetPlayer(0)!;
        for (int i = 0; i < 4; i++) sim.Step();

        // Spawn slowmo pickup on the ground and auto-pickup into empty powerup slot
        var body = sim.MapRuntime.SpawnWeaponPickup(new WeaponInstance(reg.Weapons[powerupId]), 201, 270, 0, 0);
        for (int i = 0; i < 4; i++) sim.Step();
        Assert.True(body.IsDestroyed);
        Assert.Equal(powerupId, p0.State.CurrentPowerupWeapon?.Id);

        // Activate slowmo ('.' -> InputButtons.Powerup)
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Powerup) });
        for (int i = 0; i < 6; i++) sim.Step();

        Assert.True(sim.Slowmo.Slowmotion <= 0.25, $"Expected world slowmo ~0.2, got {sim.Slowmo.Slowmotion:F3}");
        Assert.True(p0.State.SlowmotionDelay > 0, "Expected slowmo cancel delay active right after activation.");
        Assert.Null(p0.State.CurrentPowerupWeapon);

        // Wait past 24-tick cancel lock and cancel early by pressing Powerup again
        for (int i = 0; i < 24; i++) sim.Step();
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Powerup) });
        for (int i = 0; i < 40; i++) sim.Step();
        Assert.InRange(sim.Slowmo.Slowmotion, 0.99, 1.01);
    }

    [Fact]
    public void ThreeHitPunchComboKnocksDownVictimWithoutKnockingDownAttacker()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 5004UL, spawnDynamicObjects: false) { AutoManageRounds = false };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Boris", CharacterIndex = 2, Team = 1, SpawnX = 190, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Johnny", CharacterIndex = 1, Team = 2, SpawnX = 201, SpawnY = 272 }
        }, startWithCountdown: false);

        var attacker = sim.GetPlayer(0)!;
        var victim = sim.GetPlayer(1)!;
        for (int i = 0; i < 5; i++) sim.Step();

        bool victimFellOrKnocked = false;
        bool attackerKnocked = false;

        // Execute rapid 3-hit melee combo while stepping close to victim
        for (int t = 0; t < 80; t++)
        {
            InputButtons b0 = (t % 5 == 0) ? InputButtons.Melee : InputButtons.None;
            if (victim.PosX - attacker.PosX > 11 && !victimFellOrKnocked)
                b0 |= InputButtons.Right;

            sim.Step(new[]
            {
                new InputFrame(sim.Tick, 0, b0),
                new InputFrame(sim.Tick, 1, InputButtons.None)
            });

            if (victim.State.Falling || victim.State.Knockdowned)
                victimFellOrKnocked = true;
            if (attacker.State.Falling || attacker.State.Knockdowned)
                attackerKnocked = true;
        }

        Assert.True(victimFellOrKnocked, $"Expected victim to fall/knockdown from 3-hit punch combo (victim HP={victim.State.Hp:F1}).");
        Assert.False(attackerKnocked, "Attacker MUST NOT be knocked down by their own punched victim entering fall state!");
    }

    [Fact]
    public void HighSpeedFallingPlayerKnocksDownStandingTargetButRespectsEarlyKnockdownImmunity()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 5005UL, spawnDynamicObjects: false) { AutoManageRounds = false };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Faller", CharacterIndex = 1, Team = 1, SpawnX = 200, SpawnY = 220 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Standing", CharacterIndex = 2, Team = 2, SpawnX = 200, SpawnY = 272 }
        }, startWithCountdown: false);

        var faller = sim.GetPlayer(0)!;
        var standing = sim.GetPlayer(1)!;
        for (int i = 0; i < 3; i++) sim.Step();

        Assert.True(standing.CanBeKnockedByFlyingPlayer);

        // Verify early knockdown frame immunity (Player.as:5767-5785)
        var frameField = typeof(Superfighters.Core.Players.PlayerAnimation).GetField("_currentFrame",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        standing.State.Knockdowned = true;
        frameField.SetValue(standing.Animation, 4.0);
        Assert.False(standing.CanBeKnockedByFlyingPlayer);
        frameField.SetValue(standing.Animation, 10.0);
        Assert.True(standing.CanBeKnockedByFlyingPlayer);
        standing.State.Knockdowned = false;
        frameField.SetValue(standing.Animation, 1.0);

        // Place faller directly over standing target falling at speed >= 6.0 (TotalAirVelocity threshold in Player.as:5788)
        faller.SetCoordinates(standing.PosX, standing.PosY - 10.0, resetPrev: true);
        faller.Fall(addInputVel: false);
        faller.State.AirVelocityX = 0;
        faller.State.AirVelocityY = 8.0;

        bool knocked = false;
        for (int t = 0; t < 10; t++)
        {
            sim.Step();
            if (standing.State.Falling || standing.State.Knockdowned)
            {
                knocked = true;
                break;
            }
        }
        Assert.True(knocked, "High-speed falling fighter (>= 6 px/tick) colliding directly must knock down standing target.");
    }

    [Fact]
    public void CharacterAtlasDatabaseHasValidUnclippedSlicesForAllFighters()
    {
        var reg = LoadBase();
        var db = reg.SpriteDatabase;
        Assert.NotNull(db);

        var imageDims = new Dictionary<int, (int W, int H)>();
        string imagesDir = Path.Combine(RepoPaths.DecompiledAssets, "images");
        foreach (string png in Directory.EnumerateFiles(imagesDir, "*.png"))
        {
            string file = Path.GetFileNameWithoutExtension(png);
            int id = int.TryParse(file.Split('_')[0], out int parsed) ? parsed : -1;
            if (id < 0) continue;
            byte[] hdr = new byte[24];
            using var fs = File.OpenRead(png);
            if (fs.Read(hdr, 0, 24) == 24)
            {
                int w = BinaryPrimitives.ReadInt32BigEndian(hdr.AsSpan(16, 4));
                int h = BinaryPrimitives.ReadInt32BigEndian(hdr.AsSpan(20, 4));
                imageDims[id] = (w, h);
            }
        }

        string[] keys =
        {
            "player_johnny", "player_boris", "player_agent", "player_scott",
            "player_funnyman", "player_mac", "player_jeff", "player_billy",
            "player_burnt", "player_blood"
        };

        int totalSlices = 0;
        int johnnyIdleW = -1;
        int borisIdleW = -1;

        foreach (string key in keys)
        {
            Assert.True(db.Characters.TryGetValue(key, out var charDef), $"Missing character sprite key '{key}'.");
            Assert.True(charDef.Labels.TryGetValue("IDLE", out var idleLabel), $"Missing IDLE label for '{key}'.");
            int subId = idleLabel.ChildId ?? idleLabel.Layers[0].ChildId;
            Assert.True(db.SubSprites.TryGetValue(subId.ToString(), out var idleSub), $"Missing IDLE subsprite {subId} for '{key}'.");
            Assert.NotEmpty(idleSub.Frames);
            Assert.NotNull(idleSub.Frames[0].Slices);
            Assert.NotEmpty(idleSub.Frames[0].Slices!);

            if (key == "player_johnny") johnnyIdleW = idleSub.Frames[0].Slices![0].SrcW;
            if (key == "player_boris") borisIdleW = idleSub.Frames[0].Slices![0].SrcW;

            foreach (var label in charDef.Labels.Values)
            {
                var ids = new List<int>();
                if (label.ChildId.HasValue) ids.Add(label.ChildId.Value);
                foreach (var l in label.Layers) ids.Add(l.ChildId);
                foreach (int sid in ids)
                {
                    if (!db.SubSprites.TryGetValue(sid.ToString(), out var sub)) continue;
                    foreach (var fr in sub.Frames)
                    {
                        if (fr.Slices == null) continue;
                        foreach (var sl in fr.Slices)
                        {
                            totalSlices++;
                            Assert.True(imageDims.TryGetValue(sl.BitmapId, out var dim), $"Atlas bitmap {sl.BitmapId} not found in decompiled/assets/images.");
                            Assert.True(sl.SrcX >= 0 && sl.SrcY >= 0, $"Negative atlas coords for {key} bitmap {sl.BitmapId}.");
                            Assert.True(sl.SrcW > 0 && sl.SrcH > 0, $"Empty atlas slice for {key} bitmap {sl.BitmapId}.");
                            Assert.True(sl.SrcX + sl.SrcW <= dim.W && sl.SrcY + sl.SrcH <= dim.H,
                                $"Atlas slice out of bounds for {key}: ({sl.SrcX},{sl.SrcY},{sl.SrcW},{sl.SrcH}) > ({dim.W},{dim.H}).");
                        }
                    }
                }
            }
        }

        Assert.True(totalSlices >= 1000, $"Expected >=1000 atlas slices, got {totalSlices}.");
        Assert.Equal(johnnyIdleW, borisIdleW);
    }

    [Fact]
    public void StorageMapConditionalGroupSpawnsTableOrDeskMutuallyExclusively()
    {
        var reg = LoadBase();
        int tableCount = 0;
        int deskCount = 0;

        for (ulong seed = 1; seed <= 30; seed++)
        {
            var sim = new GameSimulation(reg, "storage", seed: seed * 7919UL, spawnDynamicObjects: true) { AutoManageRounds = false };
            bool hasTable = false;
            bool hasDesk = false;

            foreach (var b in sim.World.AllDynamicObjectList)
            {
                if (b.UserData?.Payload is BodyData bd)
                {
                    if (bd.PremadeType.Equals("TABLE", StringComparison.OrdinalIgnoreCase)) hasTable = true;
                    if (bd.PremadeType.Equals("DESK_1", StringComparison.OrdinalIgnoreCase)) hasDesk = true;
                }
            }

            Assert.False(hasTable && hasDesk, $"Seed {seed}: office_table (TABLE) and office_desk (OFFICE_DESK) must NEVER both spawn in the same round!");
            if (hasTable) tableCount++;
            if (hasDesk) deskCount++;
        }

        Assert.True(tableCount > 0 && deskCount > 0, $"Expected both office_table ({tableCount}) and office_desk ({deskCount}) across 30 seeds.");
    }

    [Fact]
    public void AnomalyWatchdogFiresExpectedErrorsAndAllowsValidBallisticFall()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 5006UL, spawnDynamicObjects: false) { AutoManageRounds = false };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Test", CharacterIndex = 1, Team = 1, SpawnX = 200, SpawnY = 272 }
        }, startWithCountdown: false);
        var p = sim.GetPlayer(0)!;
        sim.Step(); // clears spawn TeleportedThisTick flag
        var wd = new AnomalyWatchdog();
        var area = sim.MapRuntime.Map.MapArea;

        wd.InspectTick(0, sim.Players, sim.World, area, null);
        Assert.Equal(0, wd.ErrorCount);

        // Valid high-speed ballistic fall (28 px/tick with TotalAirVelocity ~28) must NOT trigger TUNNELING_TELEPORT
        p.State.Falling = true;
        p.State.AirVelocityX = 20.0;
        p.State.AirVelocityY = 20.0;
        p.SetCoordinates(p.PosX + 20.0, p.PosY - 20.0, resetPrev: false);
        typeof(Superfighters.Core.Players.Player).GetProperty(nameof(Superfighters.Core.Players.Player.TeleportedThisTick))!.SetValue(p, false);
        wd.InspectTick(1, sim.Players, sim.World, area, null);
        Assert.Equal(0, wd.ErrorCount);

        // Unexplained standing teleport (>25 px) MUST trigger TUNNELING_TELEPORT
        p.State.Falling = false;
        p.State.AirVelocityX = 0;
        p.State.AirVelocityY = 0;
        p.SetCoordinates(p.PosX + 40.0, p.PosY, resetPrev: false);
        typeof(Superfighters.Core.Players.Player).GetProperty(nameof(Superfighters.Core.Players.Player.TeleportedThisTick))!.SetValue(p, false);
        wd.InspectTick(2, sim.Players, sim.World, area, null);
        Assert.Contains(wd.Records, r => r.Code == "TUNNELING_TELEPORT");

        // Out of bounds MUST trigger OUT_OF_BOUNDS
        p.SetCoordinates(area.X - 500, area.Y + 50, resetPrev: false);
        wd.InspectTick(3, sim.Players, sim.World, area, null);
        Assert.Contains(wd.Records, r => r.Code == "OUT_OF_BOUNDS");

        // NaN kinematics MUST trigger NAN_GUARD
        p.State.AirVelocityX = double.NaN;
        wd.InspectTick(4, sim.Players, sim.World, area, null);
        Assert.Contains(wd.Records, r => r.Code == "NAN_GUARD");
    }

    [Fact]
    public void TickRingBufferWrapsAroundAndReturnsDetachedClones()
    {
        var rb = new TickRingBuffer(capacity: 5);
        for (int t = 0; t < 12; t++)
        {
            var slot = rb.AcquireNextSlot();
            slot.Tick = t;
            var ps = slot.RentPlayer(0);
            ps.Id = 0;
            ps.X = t * 10;
            slot.Players.Add(ps);
        }

        Assert.Equal(5, rb.Count);
        var snap = rb.SnapshotChronological();
        Assert.Equal(new[] { 7, 8, 9, 10, 11 }, snap.Select(s => s.Tick).ToArray());

        // Overwrite buffer after snapshot — detached clones must remain unaffected (async JSON safety)
        var next = rb.AcquireNextSlot();
        next.Tick = 999;
        var nextP = next.RentPlayer(0);
        nextP.X = -1;
        next.Players.Add(nextP);

        Assert.Equal(7, snap[0].Tick);
        Assert.Equal(70, snap[0].Players[0].X);
    }

    [Fact]
    public void ModLoaderSkipsMalformedModJsonAndNormalizesCrlfVsLfHash()
    {
        string tmpRoot = Path.Combine(Path.GetTempPath(), "sf_mod_v050_" + Guid.NewGuid().ToString("N"));
        try
        {
            string modsA = Path.Combine(tmpRoot, "modsA");
            string modsB = Path.Combine(tmpRoot, "modsB");
            Directory.CreateDirectory(Path.Combine(modsA, "bad_mod"));
            Directory.CreateDirectory(Path.Combine(modsA, "good_mod"));
            Directory.CreateDirectory(Path.Combine(modsB, "good_mod"));

            // Malformed JSON in bad_mod must be skipped cleanly without crashing Load()
            File.WriteAllText(Path.Combine(modsA, "bad_mod", "mod.json"), "{ broken json !!!");

            string lfJson = "{\n  \"Id\": \"good_mod\",\n  \"Name\": \"Good Mod\",\n  \"Version\": \"0.5.0\",\n  \"Author\": \"Test\",\n  \"LoadOrder\": 10\n}\n";
            string crlfJson = lfJson.Replace("\n", "\r\n");

            File.WriteAllBytes(Path.Combine(modsA, "good_mod", "mod.json"), System.Text.Encoding.UTF8.GetBytes(lfJson));
            // Add UTF-8 BOM + CRLF in modsB
            byte[] bom = { 0xEF, 0xBB, 0xBF };
            byte[] crlfBytes = System.Text.Encoding.UTF8.GetBytes(crlfJson);
            File.WriteAllBytes(Path.Combine(modsB, "good_mod", "mod.json"), bom.Concat(crlfBytes).ToArray());

            var regA = new ModLoader().Load(RepoPaths.ContentBase, modsA, RepoPaths.DecompiledAssets);
            var regB = new ModLoader().Load(RepoPaths.ContentBase, modsB, RepoPaths.DecompiledAssets);

            Assert.Contains(regA.LoadedMods, m => m.Id == "good_mod");
            Assert.DoesNotContain(regA.LoadedMods, m => m.Id == "bad_mod");
            Assert.Equal(regB.ContentHash, regA.ContentHash);
        }
        finally
        {
            if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, recursive: true);
        }
    }

    [Fact]
    public void TelemetryLoggerExportsFullTextReportAndMirrorAfterDispose()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "sf_txt_rep_" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new TelemetryLogger(tmpDir, "mp_test") { ModeLabel = "multiplayer-host", MapId = "storage" };
            logger.Log(10, "network", "host_started", TelemetrySeverity.Info, data: new Dictionary<string, object?> { ["port"] = 7777 });
            logger.Log(20, "combat", "shot_fired", TelemetrySeverity.Info, playerId: 0);
            logger.Log(24, "anomaly", "NET_DESYNC", TelemetrySeverity.Warn, playerId: 1);
            logger.RecordNetworkRtt(42.5);
            logger.Dispose();

            string outTxt = Path.Combine(tmpDir, "telemetria_test.txt");
            string mirrorTxt = Path.Combine(tmpDir, "telemetria_ultima_sessao.txt");
            var written = logger.WriteFullTextReport(outTxt, mirrorTxt, new Dictionary<string, string>
            {
                ["Versao"] = "v0.5.0",
                ["Jogador"] = "HostTest"
            });

            Assert.Equal(outTxt, written);
            Assert.True(File.Exists(outTxt));
            Assert.True(File.Exists(mirrorTxt));
            string txt = File.ReadAllText(outTxt);
            Assert.Contains("RELATORIO COMPLETO DE TELEMETRIA", txt);
            Assert.Contains("Jogador: HostTest", txt);
            Assert.Contains("network/host_started: 1", txt);
            Assert.Contains("NET_DESYNC", txt);
            Assert.Contains("LOG COMPLETO JSONL", txt);
            Assert.Equal(txt, File.ReadAllText(mirrorTxt));
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true);
        }
    }
}
