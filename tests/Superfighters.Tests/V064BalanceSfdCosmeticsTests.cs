using System.Diagnostics;
using System.Text.Json;
using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.AI;
using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Xunit;

namespace Superfighters.Tests;

public sealed class V064BalanceSfdCosmeticsTests
{
    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "content", "base")))
                return dir;
            string? parent = Directory.GetParent(dir)?.FullName;
            if (parent == null) break;
            dir = parent;
        }
        throw new DirectoryNotFoundException("Could not locate content/base from test directory.");
    }

    private static GameContentRegistry LoadBaseContent(string? modsDir = null)
    {
        string root = FindRepoRoot();
        var loader = new ModLoader();
        return loader.Load(
            Path.Combine(root, "content", "base"),
            modsDir ?? Path.Combine(Path.GetTempPath(), $"sf_empty_mods_{Guid.NewGuid():N}"),
            Path.Combine(root, "decompiled", "assets"));
    }

    // ------------------------------------------------------------------
    // 1. Fire Balance & Rolling Fixes
    // ------------------------------------------------------------------

    [Fact]
    public void FireSystem_LandedFlamethrowerEmber_ClearsFlamethrowerFlagAndOwner()
    {
        var reg = LoadBaseContent();
        var sim = new GameSimulation(reg, "storage", seed: 6401UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Pyro", CharacterIndex = 1, Team = 1, SpawnX = 120, SpawnY = 272 }
        }, startWithCountdown: false);

        // Spawn an airborne flamethrower ember heading straight into the floor
        sim.Fires.AddFlame(200, 255, angleDeg: 80.0, ownerId: 0);
        var node = Assert.Single(sim.Fires.Nodes);
        Assert.True(node.IsFlamethrower);
        Assert.Equal(0, node.OwnerId);

        for (int t = 0; t < 20; t++)
            sim.Step(Array.Empty<InputFrame>());

        Assert.False(node.InAir, "Flamethrower ember should have landed on the floor.");
        Assert.False(node.IsFlamethrower, "Landed flamethrower ember MUST convert to normal ground fire (FireNodeData.as:248-255).");
        Assert.Equal(-1, node.OwnerId);
    }

    [Fact]
    public void FireSystem_BurningSelfDamage_AppliesOncePerTickAndRollingExtinguishesCleanly()
    {
        var reg = LoadBaseContent();
        var sim = new GameSimulation(reg, "storage", seed: 6402UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 200, SpawnY = 272 }
        }, startWithCountdown: false);

        var p0 = sim.GetPlayer(0)!;
        double startHp = p0.State.Hp;

        // Ignite player to full Rank 2 fire (BurnState = 100) and simulate 24 ticks (1.0 second)
        p0.State.BurnState = 100;
        for (int t = 0; t < 24; t++)
            sim.Step(Array.Empty<InputFrame>());

        double dmgInOneSecond = startHp - p0.State.Hp;
        Assert.InRange(dmgInOneSecond, 5.0, 12.0); // Balanced Flash 1:1 rate (~8 HP/sec, NOT the old 40+ HP/sec double-tick!)

        // Simulate standing in world fire (BurnState < 100 latches InWorldFire), then full burn + rolling twice -> MUST extinguish cleanly to 0!
        p0.State.BurnState = 70;
        p0.FireContact(true, 1.4);
        Assert.True(p0.State.InWorldFire);
        p0.State.BurnState = 100;

        p0.State.DecreaseBurnState(); // 1st roll: clears InWorldFire latch & drops below Rank 2 (100 -> 45)
        Assert.False(p0.State.InWorldFire);
        Assert.InRange(p0.State.BurnState, 1, 55);

        p0.State.DecreaseBurnState(); // 2nd roll: completely extinguishes to 0!
        Assert.Equal(0, p0.State.BurnState);
    }

    // ------------------------------------------------------------------
    // 2. Bot AI Difficulty Separation (Easy vs Hard/Insane)
    // ------------------------------------------------------------------

    [Fact]
    public void CombatBotDriver_EasyVsHard_ShowsRealDifficultySeparationAndNoDiveSpam()
    {
        var reg = LoadBaseContent();
        int hardWins = 0;
        int easyWins = 0;
        int totalEasyConsecutiveDives = 0;

        for (int round = 0; round < 6; round++)
        {
            ulong seed = 6410UL + (ulong)round * 37UL;
            var sim = new GameSimulation(reg, "storage", seed: seed)
            {
                AutoManageRounds = false,
                GiveDefaultStartLoadout = true
            };
            sim.ConfigurePlayers(new[]
            {
                new PlayerSpawnConfig { PlayerId = 0, Name = "EasyBot", CharacterIndex = 1, Team = 1, IsBot = true, BotDifficulty = BotDifficultyPreset.Easy },
                new PlayerSpawnConfig { PlayerId = 1, Name = "HardBot", CharacterIndex = 3, Team = 2, IsBot = true, BotDifficulty = BotDifficultyPreset.Hard }
            }, startWithCountdown: false);

            var driver = new CombatBotDriver(seed ^ 0x9E3779B97F4A7C15UL, BotDifficultyPreset.Normal);
            int lastEasyDiveTick = -100;

            for (int t = 0; t < 480; t++)
            {
                var p0 = sim.GetPlayer(0)!;
                var p1 = sim.GetPlayer(1)!;
                if (p0.State.Hp <= 0 || p1.State.Hp <= 0) break;

                bool wasDiving = p0.Animation.CurrentAnimation == "DIVE";
                var frames = driver.ComputeInputs(sim);
                sim.Step(frames);
                bool nowDiving = p0.Animation.CurrentAnimation == "DIVE";
                if (!wasDiving && nowDiving)
                {
                    if (t - lastEasyDiveTick < 15)
                        totalEasyConsecutiveDives++;
                    lastEasyDiveTick = t;
                }
            }

            Assert.Equal(0, sim.Watchdog.ErrorCount);

            var easy = sim.GetPlayer(0)!;
            var hard = sim.GetPlayer(1)!;
            if (easy.State.Hp <= 0 && hard.State.Hp > 0) hardWins++;
            else if (hard.State.Hp <= 0 && easy.State.Hp > 0) easyWins++;
            else if (hard.State.Hp > easy.State.Hp) hardWins++;
            else if (easy.State.Hp > hard.State.Hp) easyWins++;
        }

        Assert.Equal(0, totalEasyConsecutiveDives);
        Assert.True(hardWins >= easyWins, $"Expected Hard bot to outperform Easy bot across 6 deterministic duels (Hard={hardWins}, Easy={easyWins}).");
    }

    // ------------------------------------------------------------------
    // 3. SFD Pro Native Gamepad Controls (L2 AimHold / R2 Fire / RB Dive)
    // ------------------------------------------------------------------

    [Fact]
    public void SfdProControls_AimHoldFireAndQuickDive_WorkCleanlyWithProtocolV4Preserved()
    {
        Assert.Equal(4, SnapshotSerializer.ProtocolVersion);
        Assert.Equal(InputButtons.Interact, InputButtons.AimHold);
        Assert.Equal(InputButtons.AltAction, InputButtons.DiveAction);

        string prompt = GamepadMath.BuildHudPrompt(GamepadBrand.PlayStation, GamepadPreset.SfdPro);
        Assert.Contains("L2", prompt);
        Assert.Contains("R2", prompt);
        Assert.Contains("R1", prompt);

        var reg = LoadBaseContent();
        var sim = new GameSimulation(reg, "storage", seed: 6420UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "SfdPlayer", CharacterIndex = 1, Team = 1, SpawnX = 200, SpawnY = 272 }
        }, startWithCountdown: false);

        var p0 = sim.GetPlayer(0)!;
        p0.GiveWeapon("PISTOL");
        int startAmmo = p0.State.CurrentRangeWeapon!.Ammo;

        // 1. Hold AimHold (L2/LT) -> draws & aims pistol WITHOUT firing when released
        for (int t = 0; t < 10; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.AimHold) });
        Assert.Equal("AIM_PISTOL", p0.Animation.CurrentAnimation);
        Assert.Equal(startAmmo, p0.State.CurrentRangeWeapon!.Ammo);

        // Release AimHold without pressing Fire -> holsters without wasting a bullet!
        for (int t = 0; t < 4; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
        Assert.Equal(startAmmo, p0.State.CurrentRangeWeapon!.Ammo);

        // 2. Hold AimHold (L2) and press Fire (R2) -> fires IMMEDIATELY on press, and does NOT double-fire on release!
        for (int t = 0; t < 6; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.AimHold) });
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.AimHold | InputButtons.Fire) });
        int ammoAfterPress = p0.State.CurrentRangeWeapon!.Ammo;
        Assert.Equal(startAmmo - 1, ammoAfterPress);

        // Release Fire while still holding AimHold -> MUST NOT double-fire!
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.AimHold) });
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.AimHold) });
        Assert.Equal(ammoAfterPress, p0.State.CurrentRangeWeapon!.Ammo);

        // 3. Tap DiveAction (RB/R1) while aiming -> cleanly aborts aim and enters 1-tap DIVE!
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.DiveAction) });
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right) });
        Assert.Equal("DIVE", p0.Animation.CurrentAnimation);
    }

    // ------------------------------------------------------------------
    // 4. Modular SFD Cosmetics Composition & JSON Round-Trip
    // ------------------------------------------------------------------

    [Fact]
    public void ModularCosmetics_ComposesHeadFaceTorsoArmsHands_PreservingWeaponFx()
    {
        // Build synthetic 8-fighter pixel column for each semantic slot
        uint P(byte r, byte g, byte b, byte a = 255) => (uint)(r | (g << 8) | (b << 16) | (a << 24));
        uint johnnySkin = P(0xFF, 0xC0, 0xA0);
        uint billyCapGreen = P(0x00, 0x40, 0x00);
        uint agentBlack = P(0x00, 0x00, 0x00);
        uint jeffCoatTan = P(0xE0, 0xA0, 0x70);
        uint weaponSilver = P(0xDC, 0xDC, 0xDC);

        var cosmetics = new CharacterCosmeticsDef
        {
            HeadGear = "BillyCap",
            FaceGear = "AgentShades",
            TorsoStyle = "Coat",
            ArmsStyle = "Cuffed",
            HandsStyle = "Gloves"
        };
        Assert.True(cosmetics.HasAnyCosmetic);

        // 1. Billy's raised cap pixel (transparent on Johnny, green on Billy!) appears on Johnny!
        uint[] raisedCapRow = { 0, 0, 0, billyCapGreen, 0, 0, 0, 0 };
        uint outCap = CharacterPaletteRules.ComposeModularCosmeticPixel(
            raisedCapRow, baseCharId: 1, SemanticSlot.Hair, cosmetics, palette: null);
        Assert.Equal(billyCapGreen, outCap);

        // 2. Agent's black shades appear on Johnny's face!
        uint[] shadesRow = { johnnySkin, johnnySkin, agentBlack, johnnySkin, johnnySkin, P(0xFF, 0xFF, 0xFF), johnnySkin, agentBlack };
        uint outShades = CharacterPaletteRules.ComposeModularCosmeticPixel(
            shadesRow, baseCharId: 1, SemanticSlot.Shades, cosmetics, palette: null);
        Assert.Equal(agentBlack, outShades);

        // 3. Jeff's coat torso transfers onto Boris (baseCharId = 2)
        uint[] torsoRow = { P(0xFF, 0xFF, 0xFF), P(0x40, 0x40, 0x80), agentBlack, P(0x20, 0x80, 0x20), P(0x80, 0x80, 0x80), P(0x80, 0x00, 0x80), P(0x80, 0x10, 0x10), jeffCoatTan };
        uint outCoat = CharacterPaletteRules.ComposeModularCosmeticPixel(
            torsoRow, baseCharId: 2, SemanticSlot.Torso, cosmetics, palette: null);
        Assert.Equal(jeffCoatTan, outCoat);

        // 4. WeaponFx pixel (#DCDCDC) is ALWAYS untouched regardless of cosmetics/palette!
        uint[] weaponRow = { weaponSilver, weaponSilver, weaponSilver, weaponSilver, weaponSilver, weaponSilver, weaponSilver, weaponSilver };
        uint outWeapon = CharacterPaletteRules.ComposeModularCosmeticPixel(
            weaponRow, baseCharId: 1, SemanticSlot.WeaponFx, cosmetics,
            palette: new CharacterPaletteDef { Torso = "#FF00FF", Hair = "#00FFFF" });
        Assert.Equal(weaponSilver, outWeapon);

        // 5. CharacterDef JSON round-trip preserves Cosmetics & HasCustomAppearance
        var def = new CharacterDef
        {
            Id = 12,
            Key = "MOD_TEST",
            Name = "Modular Hero",
            BaseCharacter = "player_boris",
            Cosmetics = cosmetics
        };
        Assert.True(def.HasCustomAppearance);
        string json = JsonSerializer.Serialize(def, ModLoader.JsonOptions);
        var roundTrip = JsonSerializer.Deserialize<CharacterDef>(json, ModLoader.JsonOptions)!;
        Assert.NotNull(roundTrip.Cosmetics);
        Assert.Equal("BillyCap", roundTrip.Cosmetics!.HeadGear);
        Assert.Equal("AgentShades", roundTrip.Cosmetics.FaceGear);
        Assert.Equal("Coat", roundTrip.Cosmetics.TorsoStyle);
        Assert.Equal("Cuffed", roundTrip.Cosmetics.ArmsStyle);
        Assert.Equal("Gloves", roundTrip.Cosmetics.HandsStyle);
    }

    // ------------------------------------------------------------------
    // 5. BrandConfig ("Botão de Emergência") & Fast Incremental Reload
    // ------------------------------------------------------------------

    [Fact]
    public void BrandConfig_LoadsWithoutAlteringVanillaContentHash_AndSupportsEmergencyRebrandOverride()
    {
        var vanilla = LoadBaseContent();
        Assert.Equal("Superfighters Remake", vanilla.Brand.GameName);
        Assert.Equal("images/3.png", vanilla.Brand.LogoAssetPath);
        Assert.False(vanilla.Brand.EmergencyRebrandActive);
        Assert.Equal(64, vanilla.ContentHash.Length);

        // Emergency rebrand mod overriding ONLY brand.json MUST swap title/logo WITHOUT breaking vanilla ContentHash!
        string tmpMods = Path.Combine(Path.GetTempPath(), $"sf_brand_mod_{Guid.NewGuid():N}");
        try
        {
            string modDir = Path.Combine(tmpMods, "emergency_rebrand");
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.json"), """{ "id": "emergency-rebrand", "name": "Rebrand Pack", "version": "1.0.0", "enabled": true }""");
            File.WriteAllText(Path.Combine(modDir, "brand.json"),
                """
                {
                  "gameName": "Street Brawlers 2D",
                  "badgeLabel": "EDITION",
                  "logoAssetPath": "images/custom_logo.png",
                  "defaultRoomName": "Arena Brawlers",
                  "emergencyRebrandActive": true
                }
                """);

            var rebranded = LoadBaseContent(tmpMods);
            Assert.Equal("Street Brawlers 2D", rebranded.Brand.GameName);
            Assert.Equal("EDITION", rebranded.Brand.BadgeLabel);
            Assert.Equal("images/custom_logo.png", rebranded.Brand.LogoAssetPath);
            Assert.Equal("Arena Brawlers", rebranded.Brand.DefaultRoomName);
            Assert.True(rebranded.Brand.EmergencyRebrandActive);
            Assert.Equal("Street Brawlers 2D v0.6.4 — C# (.NET 8)", rebranded.Brand.FormatWindowTitle("v0.6.4"));

            // Changing ONLY brand.json inside the same mod MUST NOT change ContentHash!
            string hashBeforeBrandEdit = rebranded.ContentHash;
            File.WriteAllText(Path.Combine(modDir, "brand.json"),
                """
                {
                  "gameName": "Urban Fighters Reloaded",
                  "badgeLabel": "PRO",
                  "logoAssetPath": "images/other_logo.png",
                  "defaultRoomName": "Arena Reloaded",
                  "emergencyRebrandActive": true
                }
                """);
            var rebrandedEdited = LoadBaseContent(tmpMods);
            Assert.Equal("Urban Fighters Reloaded", rebrandedEdited.Brand.GameName);
            Assert.Equal(hashBeforeBrandEdit, rebrandedEdited.ContentHash);
        }
        finally
        {
            try { if (Directory.Exists(tmpMods)) Directory.Delete(tmpMods, true); } catch { }
        }
    }

    [Fact]
    public void ReloadCharactersIncremental_MatchesFullLoadHash_PreservesSpriteDatabaseAndIsFast()
    {
        string root = FindRepoRoot();
        string baseDir = Path.Combine(root, "content", "base");
        string assetsDir = Path.Combine(root, "decompiled", "assets");
        string tmpMods = Path.Combine(Path.GetTempPath(), $"sf_increload_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpMods);

        try
        {
            var loader = new ModLoader();
            var reg = loader.Load(baseDir, tmpMods, assetsDir);
            var originalSpriteDb = reg.SpriteDatabase;
            string initialHash = reg.ContentHash;

            // Add a brand-new custom fighter mod on disk
            string charModDir = Path.Combine(tmpMods, "char_fast_test");
            Directory.CreateDirectory(Path.Combine(charModDir, "characters"));
            File.WriteAllText(Path.Combine(charModDir, "mod.json"),
                """{ "id": "char-fast-test", "name": "Fast Test Fighter", "version": "1.0.0", "enabled": true }""");
            File.WriteAllText(Path.Combine(charModDir, "characters", "fast_test.json"),
                """
                {
                  "id": 25,
                  "key": "FAST_TEST",
                  "name": "Fast Test",
                  "baseCharacter": "player_boris",
                  "cosmetics": { "headGear": "BillyCap", "faceGear": "AgentShades", "torsoStyle": "Coat" }
                }
                """);

            // Fast incremental reload!
            var sw = Stopwatch.StartNew();
            loader.ReloadCharactersIncremental(reg, baseDir, tmpMods, assetsDir);
            sw.Stop();

            // Compare against a brand-new full ModLoader.Load
            var fullReload = loader.Load(baseDir, tmpMods, assetsDir);

            Assert.Same(originalSpriteDb, reg.SpriteDatabase); // Zero 1.87 MB JSON re-parse!
            Assert.NotEqual(initialHash, reg.ContentHash);
            Assert.Equal(fullReload.ContentHash, reg.ContentHash); // 100% byte-identical ContentHash!
            Assert.True(reg.Characters.ContainsKey(25));
            Assert.Equal("BillyCap", reg.Characters[25].Cosmetics?.HeadGear);
            Assert.True(sw.ElapsedMilliseconds < 250, $"Expected fast incremental reload (<250ms), took {sw.ElapsedMilliseconds}ms.");
        }
        finally
        {
            try { if (Directory.Exists(tmpMods)) Directory.Delete(tmpMods, true); } catch { }
        }
    }
}
