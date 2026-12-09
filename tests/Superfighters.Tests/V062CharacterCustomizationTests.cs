using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Xunit;

namespace Superfighters.Tests;

public sealed class V062CharacterCustomizationTests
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
    public void PoseCatalogDiscoversAll73CanonicalPosesAnd8BitmapIds()
    {
        var content = LoadBaseContent();
        var catalog = CharacterPoseCatalog.Build(content.SpriteDatabase);

        // 73 top-level unique slices + 4 inner HELPMC/DOLL slices (DIVE, FALL_F, FALL_B, GRABBED) = 77 canonical unique poses!
        Assert.Equal(77, catalog.Poses.Count);
        Assert.Equal(8, catalog.BuiltInBitmapIds.Count);
        Assert.Equal(509, catalog.BuiltInBitmapIds["player_johnny"]);
        Assert.Equal(230, catalog.BuiltInBitmapIds["player_boris"]);
        Assert.Equal(1828, catalog.BuiltInBitmapIds["player_jeff"]);

        // First pose should be IDLE so artists open directly onto the standing stance
        Assert.Equal("IDLE", catalog.Poses[0].PrimaryLabel);
        Assert.True(catalog.TryGetById("pose_01", out var p1));
        Assert.True(catalog.TryGetById("1", out var p1Num));
        Assert.Same(p1, p1Num);

        // Superset width at AIM_FLAMETHROWER#1 (270,119): covers 25x13 (Johnny/Boris) and 23x13 (Agent..Jeff)
        Assert.True(catalog.TryGetByOrigin(270, 119, out var flamePose));
        Assert.Equal(25, flamePose.SrcW);
        Assert.Equal(13, flamePose.SrcH);
    }

    [Fact]
    public void PoseBaseResolutionHonorsPoseThenLabelThenBaseCharacter()
    {
        var content = LoadBaseContent();
        var catalog = CharacterPoseCatalog.Build(content.SpriteDatabase);
        var idlePose = catalog.Poses.First(p => p.PrimaryLabel == "IDLE");
        var punchPose = catalog.Poses.First(p => p.PrimaryLabel == "PUNCH_01");
        var runPose = catalog.Poses.First(p => p.PrimaryLabel == "RUN");

        var custom = new CharacterDef
        {
            Id = 9,
            Key = "MIX_GUY",
            Name = "Mix Guy",
            BaseCharacter = "johnny",
            PoseBases = new Dictionary<string, string>
            {
                [idlePose.Id] = "agent",
                ["PUNCH_01"] = "2", // Boris by numeric id
                [runPose.Id] = "none"
            }
        };

        Assert.Equal("player_agent", CharacterPoseCatalog.ResolvePoseBaseKey(custom, idlePose, content.SpriteDatabase));
        Assert.Equal("player_boris", CharacterPoseCatalog.ResolvePoseBaseKey(custom, punchPose, content.SpriteDatabase));
        Assert.Equal("none", CharacterPoseCatalog.ResolvePoseBaseKey(custom, runPose, content.SpriteDatabase));
        Assert.Equal("player_boris", CharacterPoseCatalog.ResolveExplicitLabelBaseKey(custom, "PUNCH_01", 1));
        Assert.Null(CharacterPoseCatalog.ResolveExplicitLabelBaseKey(custom, "JUMP", 1));
    }

    [Fact]
    public void CrossAtlasClassifierSeparatesBodySlotsAndProtectsWeapons()
    {
        static uint Hex(string h)
        {
            Assert.True(CharacterPaletteRules.TryParseHexColor(h, out byte r, out byte g, out byte b, out byte a));
            return CharacterPaletteRules.PackRgba(r, g, b, a);
        }

        // Real measured 8-character tuples: [Johnny, Boris, Agent, Billy, Scott, Funnyman, Mac, Jeff]
        uint[] weaponSteel = Enumerable.Repeat(Hex("#DCDCDC"), 8).ToArray();
        uint[] weaponRed = Enumerable.Repeat(Hex("#E00000"), 8).ToArray();
        uint[] outline = Enumerable.Repeat(Hex("#000000"), 8).ToArray();
        uint[] sleeves = { Hex("#FFC0A0"), Hex("#008000"), Hex("#101010"), Hex("#A06040"), Hex("#101010"), Hex("#800080"), Hex("#801010"), Hex("#801010") };
        uint[] torso = { Hex("#FAFAFA"), Hex("#004000"), Hex("#101010"), Hex("#008000"), Hex("#101010"), Hex("#800080"), Hex("#801010"), Hex("#801010") };
        uint[] gloves = { Hex("#FFC0A0"), Hex("#101010"), Hex("#FFC0A0"), Hex("#A06040"), Hex("#FFBF9F"), Hex("#004000"), Hex("#FFC0A0"), Hex("#FFC0A0") };
        uint[] shades = { Hex("#FFC0A0"), Hex("#FFC0A0"), Hex("#000000"), Hex("#A06040"), Hex("#FFBF9F"), Hex("#FFFFFF"), Hex("#FFC0A0"), Hex("#FFC0A0") };
        uint[] hair = { Hex("#FFC0A0"), Hex("#FFC0A0"), Hex("#FFC0A0"), Hex("#A06040"), Hex("#FFBF9F"), Hex("#FFFFFF"), Hex("#FFC0A0"), Hex("#802010") };
        uint[] faceSkin = { Hex("#FFC0A0"), Hex("#FFC0A0"), Hex("#FFC0A0"), Hex("#A06040"), Hex("#FFBF9F"), Hex("#FFFFFF"), Hex("#FFC0A0"), Hex("#FFC0A0") };

        Assert.Equal(SemanticSlot.WeaponFx, CharacterPaletteRules.ClassifyCrossAtlasPixel(weaponSteel));
        Assert.Equal(SemanticSlot.WeaponFx, CharacterPaletteRules.ClassifyCrossAtlasPixel(weaponRed));
        Assert.Equal(SemanticSlot.Outline, CharacterPaletteRules.ClassifyCrossAtlasPixel(outline));
        Assert.Equal(SemanticSlot.Sleeves, CharacterPaletteRules.ClassifyCrossAtlasPixel(sleeves));
        Assert.Equal(SemanticSlot.Torso, CharacterPaletteRules.ClassifyCrossAtlasPixel(torso));
        Assert.Equal(SemanticSlot.Gloves, CharacterPaletteRules.ClassifyCrossAtlasPixel(gloves));
        Assert.Equal(SemanticSlot.Shades, CharacterPaletteRules.ClassifyCrossAtlasPixel(shades));
        Assert.Equal(SemanticSlot.Hair, CharacterPaletteRules.ClassifyCrossAtlasPixel(hair));
        Assert.Equal(SemanticSlot.Skin, CharacterPaletteRules.ClassifyCrossAtlasPixel(faceSkin));

        var palSkinOnly = new CharacterPaletteDef { Skin = "#8D5524", Torso = "#1E90FF" };
        // Weapons MUST stay untouched
        Assert.Equal(Hex("#DCDCDC"), CharacterPaletteRules.ApplyPaletteToPixel(1, Hex("#DCDCDC"), SemanticSlot.WeaponFx, palSkinOnly));
        Assert.Equal(Hex("#E00000"), CharacterPaletteRules.ApplyPaletteToPixel(1, Hex("#E00000"), SemanticSlot.WeaponFx, palSkinOnly));
        // Bare-armed bald bare-handed Johnny inherits Skin for Sleeves, Hair & Gloves when omitted
        Assert.Equal(Hex("#8D5524"), CharacterPaletteRules.ApplyPaletteToPixel(1, Hex("#FFC0A0"), SemanticSlot.Sleeves, palSkinOnly));
        Assert.Equal(Hex("#8D5524"), CharacterPaletteRules.ApplyPaletteToPixel(1, Hex("#FFC0A0"), SemanticSlot.Hair, palSkinOnly));
        Assert.Equal(Hex("#8D5524"), CharacterPaletteRules.ApplyPaletteToPixel(1, Hex("#FFC0A0"), SemanticSlot.Gloves, palSkinOnly));
        // Explicit Hair/Sleeves/Gloves lets Johnny wear sleeves, gloves & grow hair!
        var palFull = new CharacterPaletteDef { Skin = "#8D5524", Hair = "#E63946", Gloves = "#222222", Sleeves = "#112233", Torso = "#1E90FF" };
        Assert.Equal(Hex("#E63946"), CharacterPaletteRules.ApplyPaletteToPixel(1, Hex("#FFC0A0"), SemanticSlot.Hair, palFull));
        Assert.Equal(Hex("#222222"), CharacterPaletteRules.ApplyPaletteToPixel(1, Hex("#FFC0A0"), SemanticSlot.Gloves, palFull));
        Assert.Equal(Hex("#112233"), CharacterPaletteRules.ApplyPaletteToPixel(1, Hex("#FFC0A0"), SemanticSlot.Sleeves, palFull));
        // Mac shaded fold (#601010) preserves darker shade when recolored
        uint macBase = CharacterPaletteRules.ApplyPaletteToPixel(7, Hex("#801010"), SemanticSlot.Torso, palFull);
        uint macShade = CharacterPaletteRules.ApplyPaletteToPixel(7, Hex("#601010"), SemanticSlot.Torso, palFull);
        Assert.True((macShade & 0xFF) < (macBase & 0xFF) || ((macShade >> 16) & 0xFF) < ((macBase >> 16) & 0xFF));
    }

    [Fact]
    public void SvgRasterizerSupportsSemanticRecolorEraserAndLosslessRoundTrip()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="8" height="8" viewBox="0 0 8 8" data-mode="overlay" data-base="boris">
              <g id="eraser" data-slot="eraser" fill="erase">
                <rect x="0" y="0" width="2" height="1"/>
              </g>
              <g data-slot="torso" fill="#FFFFFF" transform="translate(2,1)">
                <rect x="0" y="0" width="3" height="2"/>
              </g>
              <polygon points="0,4 4,4 4,7 0,7" fill="#FFD700"/>
              <path d="M5 4 H7 V7 H5 Z" fill="#00FF00"/>
            </svg>
            """;

        var palette = new CharacterPaletteDef { Torso = "#2244CC" };
        var raster = SvgSpriteRasterizer.RasterizeXml(svg, palette);
        Assert.NotNull(raster);
        Assert.True(raster!.IsOverlay);
        Assert.Equal("boris", raster.BaseCharacter);
        Assert.Equal(8, raster.Width);
        Assert.Equal(8, raster.Height);

        // Background buffer filled solid red
        var bg = new byte[8 * 8 * 4];
        for (int i = 0; i < 64; i++)
        {
            bg[i * 4] = 255;
            bg[i * 4 + 3] = 255;
        }
        SvgSpriteRasterizer.CompositeOver(bg, 8, 8, 0, 0, raster);

        // (0,0) erased to transparent!
        Assert.Equal(0, bg[3]);
        Assert.Equal(0, bg[1 * 4 + 3]);
        // (2,1) recolored from #FFFFFF to palette.Torso #2244CC!
        int torsoIdx = (1 * 8 + 2) * 4;
        Assert.Equal(0x22, bg[torsoIdx]);
        Assert.Equal(0x44, bg[torsoIdx + 1]);
        Assert.Equal(0xCC, bg[torsoIdx + 2]);
        // (6,5) path green #00FF00
        int pathIdx = (5 * 8 + 6) * 4;
        Assert.Equal(0x00, bg[pathIdx]);
        Assert.Equal(0xFF, bg[pathIdx + 1]);
        // (7,0) untouched background red
        Assert.Equal(255, bg[7 * 4]);
        Assert.Equal(255, bg[7 * 4 + 3]);

        // Lossless Pixel-Vector SVG export -> re-rasterize round-trip
        var slots = new SemanticSlot[64];
        slots[1 * 8 + 2] = SemanticSlot.Torso;
        string exported = SvgSpriteRasterizer.ExportRgbaToPixelSvg(8, 8, bg, slots);
        var roundTrip = SvgSpriteRasterizer.RasterizeXml(exported);
        Assert.NotNull(roundTrip);
        Assert.Equal(bg, roundTrip!.Rgba);
    }

    [Fact]
    public void CustomCharacterAbove8LoadsInModSimAndRoundTripsProtocolV4()
    {
        Assert.Equal((ushort)4, SnapshotSerializer.ProtocolVersion);

        string root = FindRepoRoot();
        string tmpMods = Path.Combine(Path.GetTempPath(), $"sf_v062_mod_{Guid.NewGuid():N}");
        string modDir = Path.Combine(tmpMods, "cyber-johnny");
        try
        {
            Directory.CreateDirectory(Path.Combine(modDir, "characters"));
            Directory.CreateDirectory(Path.Combine(modDir, "sprites", "characters", "cyber_johnny", "poses"));
            File.WriteAllText(Path.Combine(modDir, "mod.json"),
                """{ "Id": "cyber-johnny", "Name": "Cyber Johnny", "Version": "1.0.0", "Enabled": true }""");
            File.WriteAllText(Path.Combine(modDir, "characters", "cyber_johnny.json"),
                """
                {
                  "Id": 9,
                  "Key": "CYBER_JOHNNY",
                  "Name": "Cyber Johnny",
                  "BaseCharacter": "player_johnny",
                  "PoseBases": { "PUNCH_01": "player_boris" },
                  "Palette": { "Skin": "#C68642", "Torso": "#00A8E8", "Hair": "#E63946" }
                }
                """);
            string poseSvgPath = Path.Combine(modDir, "sprites", "characters", "cyber_johnny", "poses", "pose_01.svg");
            File.WriteAllText(poseSvgPath,
                """<svg xmlns="http://www.w3.org/2000/svg" width="16" height="20" viewBox="0 0 16 20" data-mode="overlay"><rect x="6" y="0" width="4" height="2" fill="#FFD700"/></svg>""");

            var loader = new ModLoader();
            var content1 = loader.Load(Path.Combine(root, "content", "base"), tmpMods, Path.Combine(root, "decompiled", "assets"));
            Assert.True(content1.Characters.ContainsKey(9));
            Assert.True(content1.Characters[9].IsCustom);
            Assert.Equal("player_johnny", content1.Characters[9].ResolveBaseSpriteKey(content1.SpriteDatabase));
            Assert.Equal(10, content1.AllocateNextCustomCharacterId());

            // Modifying SVG changes ContentHash for multiplayer safety
            File.WriteAllText(poseSvgPath,
                """<svg xmlns="http://www.w3.org/2000/svg" width="16" height="20" viewBox="0 0 16 20" data-mode="overlay"><rect x="6" y="0" width="4" height="2" fill="#00FFAA"/></svg>""");
            var content2 = loader.Load(Path.Combine(root, "content", "base"), tmpMods, Path.Combine(root, "decompiled", "assets"));
            Assert.NotEqual(content1.ContentHash, content2.ContentHash);

            // Simulation + weapon socket resolution work for custom fighter #9
            var sim = new GameSimulation(content1, "storage", seed: 6200UL) { AutoManageRounds = false };
            sim.ConfigurePlayers(new[]
            {
                new PlayerSpawnConfig { PlayerId = 0, Name = "Cyber", CharacterIndex = 9, Team = 1, SpawnX = 180, SpawnY = 272 },
                new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, SpawnX = 240, SpawnY = 272 }
            }, startWithCountdown: false);
            var p0 = sim.GetPlayer(0)!;
            Assert.Equal(9, p0.CharacterIndex);
            Assert.True(p0.Animation.LastFrame >= 1);
            var sock = p0.GetWeaponSocketWorld("PISTOL", "fireCenter");
            Assert.True(double.IsFinite(sock.X) && double.IsFinite(sock.Y));

            // Protocol v4 binary packets preserve CharacterIndex > 8 (up to 255)
            byte[] helloBytes = SnapshotSerializer.WriteHello("Luiz", 200, content1.ContentHash);
            using (var br = new BinaryReader(new MemoryStream(helloBytes)))
            {
                br.ReadByte();
                var h = SnapshotSerializer.ReadHello(br);
                Assert.Equal(200, h.CharacterIndex);
            }

            var lobby = new LobbyStateSnapshot { RoomName = "Custom", MapId = "storage", RoundsToWin = 5 };
            lobby.Players.Add(new LobbyPlayerInfo { PlayerId = 0, Name = "Luiz", CharacterIndex = 42, Team = 1, Ready = true });
            byte[] lobbyBytes = SnapshotSerializer.WriteLobbyUpdate(lobby);
            using (var br = new BinaryReader(new MemoryStream(lobbyBytes)))
            {
                br.ReadByte();
                var parsed = SnapshotSerializer.ReadLobbyUpdate(br);
                Assert.Equal(42, parsed.Players[0].CharacterIndex);
            }

            var snap = WorldSnapshot.CaptureFrom(sim);
            byte[] snapBytes = SnapshotSerializer.WriteWorldSnapshot(snap);
            using (var br = new BinaryReader(new MemoryStream(snapBytes)))
            {
                br.ReadByte();
                var parsedSnap = SnapshotSerializer.ReadWorldSnapshot(br);
                Assert.Equal((byte)9, parsedSnap.Players[0].CharacterIndex);
            }
        }
        finally
        {
            try { if (Directory.Exists(tmpMods)) Directory.Delete(tmpMods, true); } catch { }
        }
    }

    [Fact]
    public void CharacterModWriterSavesZeroPngModReloadsAndBlocksPathTraversal()
    {
        string root = FindRepoRoot();
        string tmpMods = Path.Combine(Path.GetTempPath(), $"sf_v062_writer_{Guid.NewGuid():N}");
        try
        {
            var def = new CharacterDef
            {
                Id = 12,
                Name = "Neon João",
                Author = "Luiz",
                BaseCharacter = "johnny",
                PoseBases = new Dictionary<string, string> { ["pose_02"] = "boris", ["PUNCH_01"] = "2" },
                Palette = new CharacterPaletteDef { Skin = "#d2996c", Torso = "#1d8cf8", Hair = "#e63946", Gloves = "#111111" }
            };
            var svgs = new Dictionary<string, string>
            {
                ["pose_01"] = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"20\" viewBox=\"0 0 16 20\" data-mode=\"overlay\"><rect x=\"4\" y=\"0\" width=\"8\" height=\"2\" fill=\"#FFD700\"/></svg>"
            };

            var saved = CharacterModWriter.SaveCustomCharacter(tmpMods, def, svgs);
            Assert.Equal("char_neon_joao", saved.ModFolderName);
            Assert.Equal(12, saved.Character.Id);
            Assert.Empty(Directory.GetFiles(saved.ModDirectory, "*.png", SearchOption.AllDirectories));
            Assert.Single(Directory.GetFiles(saved.ModDirectory, "*.svg", SearchOption.AllDirectories));

            var listed = CharacterModWriter.ListCustomCharacters(tmpMods);
            Assert.Single(listed);
            Assert.Equal("Neon João", listed[0].Character.Name);
            Assert.Equal("#1D8CF8", listed[0].Character.Palette?.Torso);
            Assert.Equal("player_boris", listed[0].Character.PoseBases?["pose_02"]);
            Assert.True(listed[0].PoseSvgs.ContainsKey("pose_01"));

            // Hot-reload via ModLoader + ReplaceCharactersAndModStateFrom
            var baseReg = LoadBaseContent();
            Assert.False(baseReg.Characters.ContainsKey(12));
            var withMod = new ModLoader().Load(Path.Combine(root, "content", "base"), tmpMods, Path.Combine(root, "decompiled", "assets"));
            baseReg.ReplaceCharactersAndModStateFrom(withMod);
            Assert.True(baseReg.Characters.ContainsKey(12));

            // Path traversal and non-char_ deletion MUST be rejected
            Assert.False(CharacterModWriter.DeleteCustomCharacterMod(tmpMods, "../outside"));
            Assert.False(CharacterModWriter.DeleteCustomCharacterMod(tmpMods, "not_a_char_mod"));
            Assert.True(CharacterModWriter.DeleteCustomCharacterMod(tmpMods, saved.ModFolderName));
            Assert.Empty(CharacterModWriter.ListCustomCharacters(tmpMods));
        }
        finally
        {
            try { if (Directory.Exists(tmpMods)) Directory.Delete(tmpMods, true); } catch { }
        }
    }
}
