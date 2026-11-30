using System.Text.Json;
using Superfighters.Content;
using Superfighters.Content.Models;
using Xunit;

namespace Superfighters.Tests;

public static class RepoPaths
{
    public static string Root { get; } = FindRoot();
    public static string Decompiled => Path.Combine(Root, "decompiled");
    public static string DecompiledAssets => Path.Combine(Decompiled, "assets");
    public static string ContentBase => Path.Combine(Root, "content", "base");
    public static string GoldenDir => Path.Combine(Root, "tests", "golden");

    private static string FindRoot()
    {
        string? cur = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(cur))
        {
            if (Directory.Exists(Path.Combine(cur, "decompiled")) && File.Exists(Path.Combine(cur, "Superfighters.sln")))
                return cur;
            cur = Directory.GetParent(cur)?.FullName;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}

public sealed class ContentExtractionTests
{
    [Fact]
    public void BaseContentLoadsAllCanonicalFlashEntities()
    {
        var loader = new ModLoader();
        var reg = loader.Load(RepoPaths.ContentBase, modsDir: null, fallbackAssetsDir: RepoPaths.DecompiledAssets);

        Assert.Empty(reg.Warnings);
        Assert.Equal(10, reg.Materials.Count);
        Assert.Equal(18, reg.Weapons.Count);
        Assert.Equal(8, reg.Characters.Count);
        Assert.True(reg.SoundGroups.Count >= 50, $"Expected >=50 sound groups, got {reg.SoundGroups.Count}");
        Assert.True(reg.Maps.ContainsKey("storage"));
        Assert.True(reg.SpriteDatabase.Characters.ContainsKey("player_billy"));
        Assert.Equal(55, reg.SpriteDatabase.Characters["player_billy"].Labels.Count);
        Assert.False(string.IsNullOrWhiteSpace(reg.ContentHash));
    }

    [Fact]
    public void StorageMapMatchesFlashGenerateMapStorageCounts()
    {
        var loader = new ModLoader();
        var reg = loader.Load(RepoPaths.ContentBase, modsDir: null, fallbackAssetsDir: RepoPaths.DecompiledAssets);
        var storage = reg.Maps["storage"];

        // Maps.as:2346-2795 exact counts
        Assert.Equal(23, storage.MapArea.X);
        Assert.Equal(-26, storage.MapArea.Y);
        Assert.Equal(477, storage.MapArea.Width);
        Assert.Equal(365, storage.MapArea.Height);
        Assert.Equal(26, storage.PlayerSpawns.Count);
        Assert.Equal(6, storage.WeaponSpawns.Count);
        Assert.Equal(2, storage.Portals.Count);
        Assert.Equal(24, storage.GroundBoxes.Count); // 13 solid + 10 cloud + 1 ladder
        Assert.Equal(2, storage.GroundPolygons.Count); // stair02 + stair01
        Assert.Equal(3, storage.HangingLamps.Count);
        Assert.Equal(2, storage.HangingCrates.Count);
        Assert.Single(storage.GlassWalls);
        Assert.Single(storage.Elevators);
        Assert.NotNull(reg.ResolveAssetPath(storage.BackgroundImage));
    }

    [Fact]
    public void AllExtractedSoundFilesExistInDecompiledAssets()
    {
        var loader = new ModLoader();
        var reg = loader.Load(RepoPaths.ContentBase, modsDir: null, fallbackAssetsDir: RepoPaths.DecompiledAssets);

        Assert.NotNull(reg.ResolveAssetPath(reg.SoundTable.MenuMusic));
        Assert.NotNull(reg.ResolveAssetPath(reg.SoundTable.AmbientMusic));

        foreach (var group in reg.SoundGroups.Values)
        {
            Assert.NotEmpty(group.Files);
            foreach (string file in group.Files)
            {
                string? resolved = reg.ResolveAssetPath(file);
                Assert.True(resolved != null && File.Exists(resolved), $"Missing sound asset: {file} (group {group.Key})");
            }
        }
    }

    [Fact]
    public void WeaponsMatchExactFlashStats()
    {
        var loader = new ModLoader();
        var reg = loader.Load(RepoPaths.ContentBase, modsDir: null, fallbackAssetsDir: RepoPaths.DecompiledAssets);

        var pistol = reg.Weapons["PISTOL"];
        Assert.Equal(12, pistol.MaxAmmo);
        Assert.Equal(10, pistol.Projectile!.Damage);
        Assert.Equal(30, pistol.Projectile.Speed);

        var shotgun = reg.Weapons["SHOTGUN"];
        Assert.Equal(32, shotgun.MaxAmmo); // 8 * 4
        Assert.Equal(4, shotgun.FireSequence[0].Bullets);
        Assert.Equal(6, shotgun.Projectile!.Damage);

        var sniper = reg.Weapons["SNIPER"];
        Assert.True(sniper.LaserSight);
        Assert.Equal(900, sniper.ShootRange);
        Assert.Equal(30, sniper.Projectile!.Damage);
        Assert.Equal(60, sniper.Projectile.CriticalDamage);

        var sword = reg.Weapons["SWORD"];
        Assert.Equal(WeaponCategory.Melee, sword.Category);
        Assert.Equal(new double[] { 13, 14, 15 }, sword.MeleeDamage);
        Assert.Equal(new double[] { 18, 18, 23 }, sword.MeleeRange);

        var grenade = reg.Weapons["GRENADE"];
        Assert.Equal(WeaponCategory.Throwable, grenade.Category);
        Assert.Equal(72, grenade.ThrowTimer); // 24 * 3

        var medkit = reg.Weapons["MEDKIT"];
        Assert.Equal(WeaponCategory.Powerup, medkit.Category);
        Assert.Equal(50, medkit.HealAmount);
    }
}

public sealed class ModLoaderTests
{
    [Fact]
    public void ModLayerOverridesBaseWeaponAndAddsCustomWeapon()
    {
        string tempMods = Path.Combine(Path.GetTempPath(), "sf_mod_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            string modDir = Path.Combine(tempMods, "super-arsenal");
            Directory.CreateDirectory(Path.Combine(modDir, "weapons"));

            File.WriteAllText(Path.Combine(modDir, "mod.json"), JsonSerializer.Serialize(new ModManifest
            {
                Id = "super-arsenal",
                Name = "Super Arsenal Test Mod",
                Version = "1.0.0",
                Priority = 200,
                Enabled = true
            }, ModLoader.JsonOptions));

            // Override PISTOL with modded damage = 42, plus add brand-new MINIGUN
            File.WriteAllText(Path.Combine(modDir, "weapons", "pistol_override.json"), JsonSerializer.Serialize(new WeaponDef
            {
                Id = "PISTOL",
                Name = "Golden Pistol",
                Category = WeaponCategory.Firearm,
                AnimType = "PISTOL",
                MaxAmmo = 24,
                Projectile = new ProjectileDef { BulletType = "PISTOL_BULLET", Speed = 35, Damage = 42 }
            }, ModLoader.JsonOptions));

            File.WriteAllText(Path.Combine(modDir, "weapons", "minigun.json"), JsonSerializer.Serialize(new WeaponDef
            {
                Id = "MINIGUN",
                Name = "Minigun",
                Category = WeaponCategory.Firearm,
                AnimType = "RIFLE",
                MaxAmmo = 120,
                Projectile = new ProjectileDef { BulletType = "RIFLE_BULLET", Speed = 38, Damage = 9 }
            }, ModLoader.JsonOptions));

            var loader = new ModLoader();
            var baseOnly = loader.Load(RepoPaths.ContentBase, modsDir: null, fallbackAssetsDir: RepoPaths.DecompiledAssets);
            var modded = loader.Load(RepoPaths.ContentBase, modsDir: tempMods, fallbackAssetsDir: RepoPaths.DecompiledAssets);

            Assert.Equal(2, modded.LoadedMods.Count);
            Assert.Equal(19, modded.Weapons.Count);
            Assert.Equal("Golden Pistol", modded.Weapons["PISTOL"].Name);
            Assert.Equal(42, modded.Weapons["PISTOL"].Projectile!.Damage);
            Assert.True(modded.Weapons.ContainsKey("MINIGUN"));
            Assert.Equal(120, modded.Weapons["MINIGUN"].MaxAmmo);
            Assert.NotEqual(baseOnly.ContentHash, modded.ContentHash);
        }
        finally
        {
            if (Directory.Exists(tempMods))
                Directory.Delete(tempMods, recursive: true);
        }
    }
}
