using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Net;
using Xunit;

namespace Superfighters.Tests;

public sealed class V063OrganizerAndStageTests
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

    private static GameContentRegistry LoadBaseContent()
    {
        string root = FindRepoRoot();
        var loader = new ModLoader();
        return loader.Load(
            Path.Combine(root, "content", "base"),
            Path.Combine(Path.GetTempPath(), $"sf_empty_mods_{Guid.NewGuid():N}"),
            Path.Combine(root, "decompiled", "assets"));
    }
    [Fact]
    public void PerBotDifficulty_LobbyUpdateRoundTrip_PreservesProtocolV4AndZeroExtraBytes()
    {
        Assert.Equal(4, SnapshotSerializer.ProtocolVersion);

        var lobby = new LobbyStateSnapshot
        {
            RoomName = "Organizer Room",
            MapId = "policestation",
            RoundsToWin = 5,
            GiveDefaultStartLoadout = true,
            BotDifficulty = BotDifficultyPreset.Normal
        };
        lobby.Players.Add(new LobbyPlayerInfo { PlayerId = 0, Name = "Host", CharacterIndex = 1, Team = 1, Ready = true, IsHost = true });
        lobby.Players.Add(new LobbyPlayerInfo { PlayerId = 1, Name = "Bot Easy", CharacterIndex = 3, Team = 2, Ready = true, IsBot = true, BotDifficulty = BotDifficultyPreset.Easy });
        lobby.Players.Add(new LobbyPlayerInfo { PlayerId = 2, Name = "Bot Hard", CharacterIndex = 6, Team = 2, Ready = true, IsBot = true, BotDifficulty = BotDifficultyPreset.Hard });
        lobby.Players.Add(new LobbyPlayerInfo { PlayerId = 3, Name = "Bot Insane", CharacterIndex = 8, Team = 0, Ready = true, IsBot = true, BotDifficulty = BotDifficultyPreset.Insane });

        byte[] packet = SnapshotSerializer.WriteLobbyUpdate(lobby);
        using var ms = new MemoryStream(packet);
        using var br = new BinaryReader(ms);
        Assert.Equal((byte)NetPacketType.LobbyUpdate, br.ReadByte());

        var decoded = SnapshotSerializer.ReadLobbyUpdate(br);
        Assert.Equal(ms.Length, ms.Position);
        Assert.Equal(4, decoded.Players.Count);
        Assert.Equal(BotDifficultyPreset.Easy, decoded.Players[1].BotDifficulty);
        Assert.Equal(BotDifficultyPreset.Hard, decoded.Players[2].BotDifficulty);
        Assert.Equal(BotDifficultyPreset.Insane, decoded.Players[3].BotDifficulty);
    }

    [Fact]
    public void LegacyLobbyPacketWithoutPerBotFlag_FallsBackToRoomBotDifficulty()
    {
        var lobby = new LobbyStateSnapshot
        {
            RoomName = "Legacy v0.6.2 Host",
            MapId = "storage",
            RoundsToWin = 3,
            BotDifficulty = BotDifficultyPreset.Hard
        };
        lobby.Players.Add(new LobbyPlayerInfo { PlayerId = 1, Name = "OldBot", CharacterIndex = 2, Team = 2, Ready = true, IsBot = true, BotDifficulty = BotDifficultyPreset.Easy });

        byte[] packet = SnapshotSerializer.WriteLobbyUpdate(lobby);
        // Clear bits 3..5 on the bot's roleFlags byte (3rd byte from end: roleFlags + Int16 PingMs)
        packet[^3] = (byte)(packet[^3] & 0x07);

        using var ms = new MemoryStream(packet);
        using var br = new BinaryReader(ms);
        Assert.Equal((byte)NetPacketType.LobbyUpdate, br.ReadByte());
        var decoded = SnapshotSerializer.ReadLobbyUpdate(br);

        Assert.True(decoded.Players[0].IsBot);
        Assert.Equal(BotDifficultyPreset.Hard, decoded.Players[0].BotDifficulty);
    }

    [Fact]
    public void HostServer_UpdateBotSlotAndRemoveBot_PropagatesIndividualDifficultyToSimulation()
    {
        var reg = LoadBaseContent();
        using var host = new HostServer(reg)
        {
            MapId = "storage",
            RoundsToWin = 3,
            BotDifficulty = BotDifficultyPreset.Normal
        };

        Assert.True(host.Start(0, enableLanBeacon: false));
        host.AddLocalHostPlayer("Host", characterIndex: 1, team: 1);
        int b1 = host.AddBot("Alpha", characterIndex: 2, team: 2, difficulty: BotDifficultyPreset.Easy);
        int b2 = host.AddBot("Beta", characterIndex: 3, team: 2, difficulty: BotDifficultyPreset.Hard);
        int b3 = host.AddBot("Gamma", characterIndex: 4, team: 0, difficulty: BotDifficultyPreset.Normal);

        Assert.True(host.UpdateBotSlot(b2, characterIndex: 6, team: 3, difficulty: BotDifficultyPreset.Insane));
        Assert.True(host.RemoveBot(b3));
        Assert.Equal(2, host.BotCount);

        var snap = host.GetLobbySnapshot(forceRefresh: true);
        var snapB1 = snap.Players.Single(p => p.PlayerId == b1);
        var snapB2 = snap.Players.Single(p => p.PlayerId == b2);
        Assert.Equal(BotDifficultyPreset.Easy, snapB1.BotDifficulty);
        Assert.Equal(6, snapB2.CharacterIndex);
        Assert.Equal(3, snapB2.Team);
        Assert.Equal(BotDifficultyPreset.Insane, snapB2.BotDifficulty);

        host.StartMatch(seedOverride: 4242UL, startWithCountdown: false);
        Assert.NotNull(host.Simulation);
        Assert.Equal(BotDifficultyPreset.Easy, host.Simulation!.GetPlayer(b1)!.BotDifficulty);
        Assert.Equal(BotDifficultyPreset.Insane, host.Simulation!.GetPlayer(b2)!.BotDifficulty);
        Assert.Null(host.Simulation!.GetPlayer(0)!.BotDifficulty);
    }

    [Fact]
    public void CombatBotDriver_HonorsPerBotDifficultyDeterministically()
    {
        var reg = LoadBaseContent();
        ulong hashA = RunMixedDifficultyMatch(reg, BotDifficultyPreset.Easy, BotDifficultyPreset.Insane);
        ulong hashB = RunMixedDifficultyMatch(reg, BotDifficultyPreset.Easy, BotDifficultyPreset.Insane);
        ulong hashC = RunMixedDifficultyMatch(reg, BotDifficultyPreset.Insane, BotDifficultyPreset.Easy);

        Assert.Equal(hashA, hashB);
        Assert.NotEqual(hashA, hashC);
    }

    [Fact]
    public void StageCampaignCatalog_HasAll12OfficialStagesAndBossFunnymanOnStage12()
    {
        var reg = LoadBaseContent();
        Assert.Equal(12, StageCampaignCatalog.Stages.Count);

        for (int n = 1; n <= 12; n++)
        {
            var stage = StageCampaignCatalog.GetStage(n);
            Assert.Equal(n, stage.Number);
            Assert.NotEmpty(stage.EnemyDifficulties);

            string resolvedMap = StageCampaignCatalog.ResolveMapId(stage, reg, out bool isFallback);
            Assert.True(reg.Maps.ContainsKey(resolvedMap), $"Stage {n} resolved missing map '{resolvedMap}'");
            if (stage.PreferredMapId == "hazardous" && !reg.Maps.ContainsKey("hazardous"))
            {
                Assert.True(isFallback);
                Assert.Equal("backstreets", resolvedMap);
            }
        }

        var bossStage = StageCampaignCatalog.GetStage(12);
        Assert.True(bossStage.IsBossStage);
        Assert.Equal(StageCampaignCatalog.FunnymanCharacterIndex, bossStage.BossCharacterIndex);
        Assert.Equal(4, bossStage.EnemyDifficulties.Length);

        var spawns = StageCampaignCatalog.BuildSpawnConfigs(
            bossStage,
            new[] { (0, "Luiz", 1), (1, "Amigo", 0) },
            reg,
            seed: 999UL);

        Assert.Equal(6, spawns.Count);
        Assert.All(spawns.Take(2), h =>
        {
            Assert.False(h.IsBot);
            Assert.Equal(1, h.Team);
            Assert.InRange(h.CharacterIndex, 1, 255);
        });
        Assert.All(spawns.Skip(2), e =>
        {
            Assert.True(e.IsBot);
            Assert.Equal(2, e.Team);
            Assert.NotNull(e.BotDifficulty);
        });

        var boss = spawns[2];
        Assert.Equal("FUNNYMAN", boss.Name);
        Assert.Equal(StageCampaignCatalog.FunnymanCharacterIndex, boss.CharacterIndex);
        Assert.Equal(BotDifficultyPreset.Hard, boss.BotDifficulty);
    }

    [Fact]
    public void StageMode_All12StagesSimulateCleanlyWithoutCrashOrWatchdogCritical()
    {
        var reg = LoadBaseContent();
        for (int n = 1; n <= 12; n++)
        {
            var stage = StageCampaignCatalog.GetStage(n);
            string mapId = StageCampaignCatalog.ResolveMapId(stage, reg, out _);
            var sim = new GameSimulation(reg, mapId, seed: (ulong)(700 + n))
            {
                RoundsToWin = 1,
                GiveDefaultStartLoadout = true
            };
            var spawns = StageCampaignCatalog.BuildSpawnConfigs(
                stage,
                new[] { (0, "Coop1", 1), (1, "Coop2", 2) },
                reg,
                seed: (ulong)(700 + n));
            sim.ConfigurePlayers(spawns, startWithCountdown: false);
            var driver = new CombatBotDriver((ulong)(800 + n), BotDifficultyPreset.Normal);

            for (int t = 0; t < 48; t++)
            {
                var frames = driver.ComputeInputs(sim);
                sim.Step(frames);
            }

            Assert.Equal(48, sim.Tick);
            Assert.Equal(0, sim.Watchdog.ErrorCount);
        }
    }

    [Fact]
    public void StageProgressStore_SavesLoadsAndHandlesCorruptFileSafely()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"sf_stage_prog_{Guid.NewGuid():N}.json");
        try
        {
            var empty = StageProgressStore.Load(tmp);
            Assert.Empty(empty.ClearedStages);
            Assert.Equal(1, empty.LastSelectedStage);

            StageProgressStore.Save(tmp, new[] { 1, 3, 2, 3, 99, 12 }, lastSelectedStage: 7);
            var loaded = StageProgressStore.Load(tmp);
            Assert.Equal(new[] { 1, 2, 3, 12 }, loaded.ClearedStages);
            Assert.Equal(7, loaded.LastSelectedStage);

            File.WriteAllText(tmp, "{broken json!!!");
            var recovered = StageProgressStore.Load(tmp);
            Assert.Empty(recovered.ClearedStages);
            Assert.Equal(1, recovered.LastSelectedStage);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static ulong RunMixedDifficultyMatch(
        Superfighters.Content.GameContentRegistry reg,
        BotDifficultyPreset diff0,
        BotDifficultyPreset diff1)
    {
        var sim = new GameSimulation(reg, "storage", seed: 2026UL)
        {
            AutoManageRounds = false,
            GiveDefaultStartLoadout = true
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "BotA", CharacterIndex = 1, Team = 1, IsBot = true, BotDifficulty = diff0 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "BotB", CharacterIndex = 2, Team = 2, IsBot = true, BotDifficulty = diff1 }
        }, startWithCountdown: false);

        var driver = new CombatBotDriver(987654321UL, BotDifficultyPreset.Normal);
        for (int t = 0; t < 160; t++)
        {
            var inputs = driver.ComputeInputs(sim);
            sim.Step(inputs);
        }
        return sim.ComputeStateHash();
    }
}
