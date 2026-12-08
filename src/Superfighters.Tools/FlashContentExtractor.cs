using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Superfighters.Content;
using Superfighters.Content.Models;

namespace Superfighters.Tools;

public sealed class FlashContentExtractor
{
    private readonly string _decompiledRoot;
    private readonly string _contentBaseRoot;

    public FlashContentExtractor(string decompiledRoot, string contentBaseRoot)
    {
        _decompiledRoot = Path.GetFullPath(decompiledRoot);
        _contentBaseRoot = Path.GetFullPath(contentBaseRoot);
    }

    public ExtractionReport ExtractAll()
    {
        Directory.CreateDirectory(_contentBaseRoot);
        Directory.CreateDirectory(Path.Combine(_contentBaseRoot, "materials"));
        Directory.CreateDirectory(Path.Combine(_contentBaseRoot, "weapons"));
        Directory.CreateDirectory(Path.Combine(_contentBaseRoot, "characters"));
        Directory.CreateDirectory(Path.Combine(_contentBaseRoot, "sounds"));
        Directory.CreateDirectory(Path.Combine(_contentBaseRoot, "maps"));

        var report = new ExtractionReport();

        WriteJson(Path.Combine(_contentBaseRoot, "mod.json"), new ModManifest
        {
            Id = "base-superfighters",
            Name = "Superfighters Base (2011 1:1)",
            Version = "0.1.0",
            Author = "MythoLogic Interactive (Remake Extraction)",
            Description = "Canonical data extracted directly from decompiled ActionScript 3 ground truth.",
            Priority = 0,
            Enabled = true
        });

        var materials = ExtractMaterials();
        WriteJson(Path.Combine(_contentBaseRoot, "materials", "materials.json"), materials);
        report.MaterialsCount = materials.Count;

        var premades = ExtractPremadeObjects();
        WriteJson(Path.Combine(_contentBaseRoot, "materials", "premade_objects.json"), premades);
        report.PremadeObjectsCount = premades.Count;

        var weapons = ExtractWeapons();
        WriteJson(Path.Combine(_contentBaseRoot, "weapons", "weapons.json"), weapons);
        report.WeaponsCount = weapons.Count;

        var characters = ExtractCharacters();
        WriteJson(Path.Combine(_contentBaseRoot, "characters", "characters.json"), characters);
        report.CharactersCount = characters.Count;

        var soundTable = ExtractSounds();
        WriteJson(Path.Combine(_contentBaseRoot, "sounds", "sounds.json"), soundTable);
        report.SoundGroupsCount = soundTable.Groups.Count;

        var storageMap = ExtractStorageMap();
        WriteJson(Path.Combine(_contentBaseRoot, "maps", "storage.json"), storageMap);
        report.MapsCount = 1;

        return report;
    }

    private string ReadAs(string relativeCodePath)
    {
        string path = Path.Combine(_decompiledRoot, "scripts", "scripts", "Code", relativeCodePath);
        if (!File.Exists(path))
            throw new FileNotFoundException($"AS3 source not found: {path}");
        return File.ReadAllText(path);
    }

    private List<MaterialDef> ExtractMaterials()
    {
        // AS3: Code/Data/MaterialsData.as
        string src = ReadAs(Path.Combine("Data", "MaterialsData.as"));
        var regex = new Regex(
            @"new\s+MaterialData\(\s*""([^""]*)""\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*""([^""]*)""\s*,\s*\[([^\]]*)\]\s*,\s*""([^""]*)""\s*,\s*""([^""]*)""\s*,\s*""([^""]*)""\s*\)",
            RegexOptions.Compiled);

        var list = new List<MaterialDef>();
        foreach (Match m in regex.Matches(src))
        {
            var conditions = Regex.Matches(m.Groups[6].Value, @"""([^""]*)""")
                .Select(c => c.Groups[1].Value)
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();

            list.Add(new MaterialDef
            {
                Type = m.Groups[1].Value.ToUpperInvariant(),
                Density = ParseDouble(m.Groups[2].Value),
                Friction = ParseDouble(m.Groups[3].Value),
                Restitution = ParseDouble(m.Groups[4].Value),
                ImpactEffect = m.Groups[5].Value.ToUpperInvariant(),
                ImpactConditions = conditions,
                BulletHitEffect = m.Groups[7].Value.ToUpperInvariant(),
                BulletHitSound = m.Groups[8].Value.ToUpperInvariant(),
                BounceImpactSound = m.Groups[9].Value.ToUpperInvariant()
            });
        }
        return list;
    }

    private Dictionary<string, string> BuildSpriteFolderIndex()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string spritesDir = Path.Combine(_decompiledRoot, "assets", "sprites");
        if (!Directory.Exists(spritesDir)) return map;

        foreach (string dir in Directory.GetDirectories(spritesDir))
        {
            string name = Path.GetFileName(dir);
            var m = Regex.Match(name, @"^DefineSprite_\d+_(.+)$");
            if (m.Success)
            {
                map[m.Groups[1].Value] = $"sprites/{name}";
            }
        }
        return map;
    }

    private List<PremadeObjectDef> ExtractPremadeObjects()
    {
        // AS3: Code/Handler/MapPremadeItems.as
        string src = ReadAs(Path.Combine("Handler", "MapPremadeItems.as"));
        var spriteIndex = BuildSpriteFolderIndex();
        string FindSprite(string mcName) => spriteIndex.TryGetValue(mcName, out var s) ? s : string.Empty;

        // Parse case blocks from AddBox, AddCircle, AddPolygon for accurate AS3 dimensions, HP, materials, flags
        var specs = new Dictionary<string, PremadeObjectDef>(StringComparer.OrdinalIgnoreCase);

        void ParseCases(string methodBody, string shapeKind)
        {
            static int FindMatchingBrace(string text, int openBraceIdx)
            {
                int depth = 0;
                for (int k = openBraceIdx; k < text.Length; k++)
                {
                    if (text[k] == '{') depth++;
                    else if (text[k] == '}')
                    {
                        depth--;
                        if (depth == 0) return k;
                    }
                }
                return text.Length - 1;
            }

            static List<(string Type, int LabelStart, int AfterColon)> FindTopLevelCases(string switchBody)
            {
                var found = new List<(string, int, int)>();
                int depth = 0;
                for (int k = 0; k < switchBody.Length; k++)
                {
                    char ch = switchBody[k];
                    if (ch == '{') { depth++; continue; }
                    if (ch == '}') { depth--; continue; }
                    if (depth == 0 && ch == 'c' && switchBody.AsSpan(k).StartsWith("case ", StringComparison.Ordinal))
                    {
                        var m = Regex.Match(switchBody.Substring(k, Math.Min(80, switchBody.Length - k)), @"^case\s+""([A-Z0-9_]+)""\s*:");
                        if (m.Success)
                        {
                            found.Add((m.Groups[1].Value, k, k + m.Length));
                            k += m.Length - 1;
                        }
                    }
                }
                return found;
            }

            void ParseSingleTypeBlock(string type, string block)
            {
                var def = new PremadeObjectDef
                {
                    Type = type,
                    ShapeKind = shapeKind
                };

                var sx = Regex.Match(block, @"size\.x\s*=\s*([0-9.]+)\s*;");
                var sy = Regex.Match(block, @"size\.y\s*=\s*([0-9.]+)\s*;");
                if (sx.Success) def.Width = ParseDouble(sx.Groups[1].Value);
                if (sy.Success) def.Height = ParseDouble(sy.Groups[1].Value);

                var rad = Regex.Match(block, @"radius\s*=\s*([0-9.]+)\s*;");
                if (rad.Success)
                {
                    def.Radius = ParseDouble(rad.Groups[1].Value);
                    def.Width = def.Radius * 2;
                    def.Height = def.Radius * 2;
                }

                var cornersMatch = Regex.Match(block, @"corners\s*=\s*new\s+Array\(([\s\S]*?)\)\s*;");
                if (cornersMatch.Success)
                {
                    foreach (Match vm in Regex.Matches(cornersMatch.Groups[1].Value, @"\[\s*([^,\]]+)\s*,\s*([^\]]+)\s*\]"))
                    {
                        double vx = EvalSimpleExpr(vm.Groups[1].Value) * 30.0;
                        double vy = EvalSimpleExpr(vm.Groups[2].Value) * 30.0;
                        def.PolygonVerticesPx.Add(new[] { vx, vy });
                    }
                    if (def.PolygonVerticesPx.Count > 0)
                    {
                        double minX = def.PolygonVerticesPx.Min(p => p[0]);
                        double maxX = def.PolygonVerticesPx.Max(p => p[0]);
                        double minY = def.PolygonVerticesPx.Min(p => p[1]);
                        double maxY = def.PolygonVerticesPx.Max(p => p[1]);
                        def.Width = Math.Max(2, maxX - minX);
                        def.Height = Math.Max(2, maxY - minY);
                    }
                }

                var matMatch = Regex.Match(block, @"material\s*=\s*this\._material\.(\w+)");
                if (matMatch.Success) def.Material = matMatch.Groups[1].Value.ToUpperInvariant();

                var bdMatch = Regex.Match(block, @"new\s+(BodyDataExplosiveBarrel|BodyData)\(([^)]*)\)");
                if (bdMatch.Success)
                {
                    def.IsExplosiveBarrel = bdMatch.Groups[1].Value == "BodyDataExplosiveBarrel";
                    def.IsExplosive = def.IsExplosiveBarrel;
                    var args = bdMatch.Groups[2].Value.Split(',').Select(s => s.Trim()).ToArray();
                    // Signature: (mc, deconstructer, hp=50, ri=1, rf=1, rb=1, re=1, indestructible=false)
                    def.MaxHp = args.Length > 2 ? ParseDouble(args[2]) : 50;
                    def.ResistanceImpact = args.Length > 3 ? ParseDouble(args[3]) : 1.0;
                    def.ResistanceFire = args.Length > 4 ? ParseDouble(args[4]) : 1.0;
                    def.ResistanceBullet = args.Length > 5 ? ParseDouble(args[5]) : 1.0;
                    def.ResistanceExplosion = args.Length > 6 ? ParseDouble(args[6]) : 1.0;
                    if (args.Length > 7 && args[7].Equals("true", StringComparison.OrdinalIgnoreCase))
                        def.Destructible = false;
                }

                def.DrawHitBox = block.Contains("DrawHitBox = true", StringComparison.Ordinal);
                def.IsCloud = block.Contains("DrawCloudBox = true", StringComparison.Ordinal) || block.Contains("isElevator = true", StringComparison.Ordinal);
                def.AllowCover = def.DrawHitBox;
                def.Flammable = block.Contains("CanBurn = true", StringComparison.Ordinal);
                def.CanCarryFire = block.Contains("CanCarryFire = true", StringComparison.Ordinal);
                def.CanSmoke = block.Contains("CanSmoke = true", StringComparison.Ordinal);
                def.OnlyBurnWhileWake = block.Contains("OnlyBurnWhileWake = true", StringComparison.Ordinal);
                def.CanBlockExplosions = block.Contains("CanBlockExplosions = true", StringComparison.Ordinal);
                def.CanBlockFire = block.Contains("CanBlockFire = true", StringComparison.Ordinal);
                def.AffectedByExplosions = !block.Contains("AffectedByExplosions = false", StringComparison.Ordinal)
                    && (block.Contains("AffectedByExplosions = true", StringComparison.Ordinal) || def.IsExplosiveBarrel);
                def.CanGibb = block.Contains("CanGibb = true", StringComparison.Ordinal);
                def.CanKnockDownPlayer = !block.Contains("CanKnockDownPlayer = false", StringComparison.Ordinal);
                def.PlayerFragile = block.Contains("PlayerFragile = true", StringComparison.Ordinal);
                def.PlayerBounce = block.Contains("PlayerBounce = true", StringComparison.Ordinal);
                def.Kickable = block.Contains("Kickable = true", StringComparison.Ordinal);
                def.KickWeightCalculation = block.Contains("KickWeightCalculation = true", StringComparison.Ordinal);
                def.BulletTransparent = block.Contains("BulletTransparent = true", StringComparison.Ordinal);
                def.AimTransparent = block.Contains("AimTransparent = true", StringComparison.Ordinal);
                def.LaserTransparent = block.Contains("LaserTransparent = true", StringComparison.Ordinal);
                def.LaserVisibleOnObject = block.Contains("LaserVisibleOnObject = true", StringComparison.Ordinal);
                def.FixedRotation = block.Contains("fixedRotation = true", StringComparison.Ordinal);
                def.IsThrowableFragile = block.Contains("IsThrowableFragile = true", StringComparison.Ordinal);
                def.IsThrowableObject = block.Contains("IsThrowableObject = true", StringComparison.Ordinal);
                def.IsGhost = block.Contains("filter.isGhost = true", StringComparison.Ordinal);

                var catMatch = Regex.Match(block, @"filter\.categoryBits\s*=\s*(\d+)");
                if (catMatch.Success) def.CategoryBits = ushort.Parse(catMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                var maskMatch = Regex.Match(block, @"filter\.maskBits\s*=\s*(\d+)");
                if (maskMatch.Success) def.MaskBits = ushort.Parse(maskMatch.Groups[1].Value, CultureInfo.InvariantCulture);

                var strMatch = Regex.Match(block, @"Strength\s*=\s*([0-9]+)");
                if (strMatch.Success) def.Strength = int.Parse(strMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                var flsMatch = Regex.Match(block, @"FireLifeSpan\s*=\s*([0-9.]+)");
                if (flsMatch.Success) def.FireLifeSpan = ParseDouble(flsMatch.Groups[1].Value);
                var kpMatch = Regex.Match(block, @"KickPower\s*=\s*([0-9.]+)");
                if (kpMatch.Success) def.KickPower = ParseDouble(kpMatch.Groups[1].Value);
                var cdMatch = Regex.Match(block, @"CrushDamage\s*=\s*([0-9.]+)");
                if (cdMatch.Success) def.CrushDamage = ParseDouble(cdMatch.Groups[1].Value);

                def.TriggersExplosion = block.Contains("TriggerExplosionAt_Box2DScale", StringComparison.Ordinal);
                if (def.TriggersExplosion)
                    def.IsExplosive = true;

                var fireBurstMatch = Regex.Match(block, @"TriggerFireAt_Box2DScale\(""([^""]+)""");
                if (fireBurstMatch.Success)
                    def.FireBurstType = fireBurstMatch.Groups[1].Value.ToUpperInvariant();

                var wreckMatch = Regex.Match(block, @"Add(?:Box|Object)\(""(barrel_wreck|lamp_1_b|hanging_lamp_b)""", RegexOptions.IgnoreCase);
                if (wreckMatch.Success)
                    def.WreckType = wreckMatch.Groups[1].Value.ToUpperInvariant();

                var mcMatch = Regex.Match(block, @"bodyDef\.userData\s*=\s*new\s+(\w+)\(\)");
                if (mcMatch.Success)
                {
                    def.SpriteFolder = FindSprite(mcMatch.Groups[1].Value);
                }

                var sndMatch = Regex.Match(block, @"PlaySoundAt_Box2DScale\(""([^""]+)""");
                if (sndMatch.Success)
                {
                    def.DestroySound = sndMatch.Groups[1].Value.ToUpperInvariant();
                }

                foreach (Match dm in Regex.Matches(block, @"Add(?:Box|Polygon)\(""([^""]*debris[^""]*)""", RegexOptions.IgnoreCase))
                {
                    string dType = dm.Groups[1].Value.ToUpperInvariant();
                    if (!def.DebrisTypes.Contains(dType))
                        def.DebrisTypes.Add(dType);
                }

                specs[type] = def;
            }

            var outerSwitchMatch = Regex.Match(methodBody, @"switch\s*\(\s*type\.toUpperCase\(\)\s*\)\s*\{");
            if (!outerSwitchMatch.Success) return;
            int outerOpen = outerSwitchMatch.Index + outerSwitchMatch.Length - 1;
            int outerClose = FindMatchingBrace(methodBody, outerOpen);
            string outerSwitchBody = methodBody.Substring(outerOpen + 1, outerClose - outerOpen - 1);

            var topCases = FindTopLevelCases(outerSwitchBody);
            int idx = 0;
            while (idx < topCases.Count)
            {
                var groupTypes = new List<string> { topCases[idx].Type };
                while (idx + 1 < topCases.Count &&
                       string.IsNullOrWhiteSpace(outerSwitchBody.Substring(topCases[idx].AfterColon, topCases[idx + 1].LabelStart - topCases[idx].AfterColon)))
                {
                    idx++;
                    groupTypes.Add(topCases[idx].Type);
                }

                int bodyStart = topCases[idx].AfterColon;
                int bodyEnd = (idx + 1 < topCases.Count) ? topCases[idx + 1].LabelStart : outerSwitchBody.Length;
                string groupBody = outerSwitchBody.Substring(bodyStart, bodyEnd - bodyStart);

                var nestedMatch = Regex.Match(groupBody, @"switch\s*\(\s*type\.toUpperCase\(\)\s*\)\s*\{");
                if (nestedMatch.Success)
                {
                    int nestedOpen = nestedMatch.Index + nestedMatch.Length - 1;
                    int nestedClose = FindMatchingBrace(groupBody, nestedOpen);
                    string outerPrefix = groupBody.Substring(0, nestedMatch.Index);
                    string nestedBody = groupBody.Substring(nestedOpen + 1, nestedClose - nestedOpen - 1);
                    string outerSuffix = groupBody.Substring(nestedClose + 1);

                    var innerCases = FindTopLevelCases(nestedBody);
                    var innerMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    int j = 0;
                    while (j < innerCases.Count)
                    {
                        var innerGroup = new List<string> { innerCases[j].Type };
                        while (j + 1 < innerCases.Count &&
                               string.IsNullOrWhiteSpace(nestedBody.Substring(innerCases[j].AfterColon, innerCases[j + 1].LabelStart - innerCases[j].AfterColon)))
                        {
                            j++;
                            innerGroup.Add(innerCases[j].Type);
                        }
                        int iStart = innerCases[j].AfterColon;
                        int iEnd = (j + 1 < innerCases.Count) ? innerCases[j + 1].LabelStart : nestedBody.Length;
                        string iSlice = nestedBody.Substring(iStart, iEnd - iStart);
                        foreach (string it in innerGroup) innerMap[it] = iSlice;
                        j++;
                    }

                    foreach (string gt in groupTypes)
                    {
                        string perType = innerMap.TryGetValue(gt, out var inner) ? inner : string.Empty;
                        ParseSingleTypeBlock(gt, perType + "\n" + outerPrefix + "\n" + outerSuffix);
                    }
                }
                else
                {
                    foreach (string gt in groupTypes)
                    {
                        ParseSingleTypeBlock(gt, groupBody);
                    }
                }
                idx++;
            }
        }

        int addBoxStart = src.IndexOf("public function AddBox(", StringComparison.Ordinal);
        int addCircleStart = src.IndexOf("public function AddCircle(", StringComparison.Ordinal);
        int addPolyStart = src.IndexOf("public function AddPolygon(", StringComparison.Ordinal);
        int reverseStart = src.IndexOf("private function ReverseCorners(", StringComparison.Ordinal);

        if (addBoxStart > 0 && addCircleStart > addBoxStart)
            ParseCases(src.Substring(addBoxStart, addCircleStart - addBoxStart), "Box");
        if (addCircleStart > 0 && addPolyStart > addCircleStart)
            ParseCases(src.Substring(addCircleStart, addPolyStart - addCircleStart), "Circle");
        if (addPolyStart > 0 && reverseStart > addPolyStart)
            ParseCases(src.Substring(addPolyStart, reverseStart - addPolyStart), "Polygon");

        // Ensure CHAIR_R alias mirrors CHAIR
        if (specs.TryGetValue("CHAIR", out var chair) && !specs.ContainsKey("CHAIR_R"))
        {
            specs["CHAIR_R"] = new PremadeObjectDef
            {
                Type = "CHAIR_R",
                ShapeKind = chair.ShapeKind,
                Width = chair.Width,
                Height = chair.Height,
                PolygonVerticesPx = chair.PolygonVerticesPx.Select(p => new[] { -p[0], p[1] }).ToList(),
                Material = chair.Material,
                MaxHp = chair.MaxHp,
                ResistanceImpact = chair.ResistanceImpact,
                ResistanceFire = chair.ResistanceFire,
                ResistanceBullet = chair.ResistanceBullet,
                ResistanceExplosion = chair.ResistanceExplosion,
                Destructible = chair.Destructible,
                Strength = chair.Strength,
                FireLifeSpan = chair.FireLifeSpan,
                DrawHitBox = chair.DrawHitBox,
                AllowCover = chair.AllowCover,
                Flammable = chair.Flammable,
                CanCarryFire = chair.CanCarryFire,
                CanSmoke = chair.CanSmoke,
                AffectedByExplosions = chair.AffectedByExplosions,
                PlayerFragile = chair.PlayerFragile,
                PlayerBounce = chair.PlayerBounce,
                Kickable = chair.Kickable,
                KickPower = chair.KickPower,
                KickWeightCalculation = chair.KickWeightCalculation,
                LaserVisibleOnObject = chair.LaserVisibleOnObject,
                SpriteFolder = chair.SpriteFolder,
                DestroySound = chair.DestroySound,
                DebrisTypes = new List<string>(chair.DebrisTypes)
            };
        }

        // Ensure SOLID_GLASS_01 default size fallback if optionalValues used
        if (specs.TryGetValue("SOLID_GLASS_01", out var glass))
        {
            glass.Width = 37;
            glass.Height = 3;
            glass.MaxHp = 5;
            glass.Destructible = true;
            glass.DrawHitBox = true;
            glass.AllowCover = true;
        }

        return specs.Values.OrderBy(v => v.Type, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private List<WeaponDef> ExtractWeapons()
    {
        // AS3: Code/Handler/Weapons.as + Code/Handler/Projectiles.as + Code/Handler/WeaponSpawn.as
        string weaponsSrc = ReadAs(Path.Combine("Handler", "Weapons.as"));
        string projSrc = ReadAs(Path.Combine("Handler", "Projectiles.as"));
        var spriteIndex = BuildSpriteFolderIndex();
        string FindWpnSprite(string wpnClass) => spriteIndex.TryGetValue(wpnClass, out var s) ? s : string.Empty;

        // 1. Parse Projectiles.as
        var projectiles = new Dictionary<string, ProjectileDef>(StringComparer.OrdinalIgnoreCase);
        var projVarToProp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["p_pistol_bullet"] = "Pistol_Bullet",
            ["p_shotgun_bullet"] = "Shotgun_Bullet",
            ["p_rifle_bullet"] = "Rifle_Bullet",
            ["p_uzi_bullet"] = "Uzi_Bullet",
            ["p_sniper_bullet"] = "Sniper_Bullet",
            ["p_magnum_bullet"] = "Magnum_Bullet",
            ["p_bazooka_rocket"] = "Bazooka_Rocket"
        };

        foreach (var kv in projVarToProp)
        {
            string v = kv.Key;
            var pd = new ProjectileDef
            {
                BulletType = ReadStringProp(projSrc, v, "BulletMC"),
                Speed = ReadNumProp(projSrc, v, "Speed", 30),
                Damage = ReadNumProp(projSrc, v, "Damage", 10),
                CriticalChance = ReadNumProp(projSrc, v, "CriticalChance", 0),
                CriticalDamage = ReadNumProp(projSrc, v, "CriticalDamage", 0),
                PushbackPower = ReadNumProp(projSrc, v, "PushbackPower", 0),
                TotalPenetrationDepth = ReadNumProp(projSrc, v, "TotalPenetrationDepth", 0),
                SinglePenetrationDepth = ReadNumProp(projSrc, v, "SinglePenetrationDepth", 0),
                BulletEffect = ReadStringProp(projSrc, v, "BulletEffect"),
                BulletSlomoEffect = ReadStringProp(projSrc, v, "BulletSlomoEffect"),
                Strength = ReadNumProp(projSrc, v, "Strength", 5),
                ImpulseForce = ReadNumProp(projSrc, v, "ImpulseForce", 0.5),
                IsRocket = v.Contains("bazooka", StringComparison.OrdinalIgnoreCase)
            };
            projectiles[kv.Value] = pd;
        }

        // Spawn table index mapping directly from WeaponSpawn.as:123-192
        var spawnIndexMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["PISTOL"] = 0, ["RIFLE"] = 1, ["SHOTGUN"] = 2, ["SNIPER"] = 3,
            ["BAZOOKA"] = 4, ["MOLOTOV"] = 5, ["GRENADE"] = 6, ["FLAMETHROWER"] = 7,
            ["SWORD"] = 8, ["MACHETE"] = 9, ["AXE"] = 10,
            ["SLOMO05"] = 11, ["SLOMO10"] = 12, ["PILLS"] = 13, ["MEDKIT"] = 14,
            ["MAGNUM"] = 15, ["UZI"] = 16
        };

        var result = new List<WeaponDef>();

        // 2. Firearms (8)
        var firearms = new (string VarName, string DataVar, string DisplayName, string SpriteClass)[]
        {
            ("p_pistol", "w_pistol", "Pistol", "wpn_pistol"),
            ("p_rifle", "w_rifle", "Assault Rifle", "wpn_rifle"),
            ("p_uzi", "w_uzi", "Uzi", "wpn_uzi"),
            ("p_shotgun", "w_shotgun", "Shotgun", "wpn_shotgun"),
            ("p_magnum", "w_magnum", "Magnum", "wpn_magnum"),
            ("p_sniper", "w_sniper", "Sniper Rifle", "wpn_sniper"),
            ("p_bazooka", "w_bazooka", "Bazooka", "wpn_bazooka"),
            ("p_flamethrower", "w_flamethrower", "Flamethrower", "wpn_flamethrower")
        };

        foreach (var (v, dv, displayName, spriteClass) in firearms)
        {
            string id = ReadStringProp(weaponsSrc, v, "WeaponType");
            int ammo = (int)Math.Round(ReadCtorFirstNumber(weaponsSrc, dv, "WeaponData", 12));
            string projGetter = ReadGetterProp(weaponsSrc, v, "Projectile");
            ProjectileDef? proj = null;
            if (!string.IsNullOrEmpty(projGetter) && projectiles.TryGetValue(projGetter, out var pFound))
            {
                proj = pFound;
            }
            else if (id == "FLAMETHROWER")
            {
                proj = new ProjectileDef
                {
                    BulletType = "FLAME",
                    Speed = 14,
                    Damage = 4,
                    PushbackPower = 2,
                    Strength = 1,
                    ImpulseForce = 0.1,
                    IsFlame = true
                };
            }

            var seq = new List<WeaponSequencePartDef>();
            var seqRegex = new Regex($@"this\.{Regex.Escape(v)}\.FireSequence\.push\(new\s+WeaponSequencePart\(([^)]*)\)\)", RegexOptions.Compiled);
            foreach (Match sm in seqRegex.Matches(weaponsSrc))
            {
                string args = sm.Groups[1].Value.Trim();
                if (string.IsNullOrEmpty(args))
                {
                    seq.Add(new WeaponSequencePartDef { Bullets = 0, UseMuzzleEffect = false, UseShellEffect = false, FrameSound = "NONE", FrameNr = 1, End = false });
                }
                else
                {
                    var parts = args.Split(',').Select(s => s.Trim()).ToArray();
                    seq.Add(new WeaponSequencePartDef
                    {
                        Bullets = parts.Length > 0 ? int.Parse(parts[0], CultureInfo.InvariantCulture) : 0,
                        UseMuzzleEffect = parts.Length > 1 && parts[1] == "true",
                        UseShellEffect = parts.Length > 2 && parts[2] == "true",
                        FrameSound = parts.Length > 3 ? parts[3].Trim('"') : "NONE",
                        FrameNr = parts.Length > 4 ? int.Parse(parts[4], CultureInfo.InvariantCulture) : 1,
                        End = parts.Length > 5 && parts[5] == "true"
                    });
                }
            }

            result.Add(new WeaponDef
            {
                Id = id,
                Name = displayName,
                Category = WeaponCategory.Firearm,
                AnimType = ReadStringProp(weaponsSrc, v, "AnimType"),
                MaxAmmo = ammo,
                WeaponCooldown = (int)Math.Round(ReadNumProp(weaponsSrc, v, "WeaponCooldown", 6)),
                AccuracyDeflection = ReadNumProp(weaponsSrc, v, "AccuracyDeflection", 1),
                AimSound = ReadStringProp(weaponsSrc, v, "AimSound"),
                EmptySound = ReadStringProp(weaponsSrc, v, "EmptySound"),
                PickupSound = ReadStringProp(weaponsSrc, v, "PickupSound"),
                PickupRadius = ReadNumProp(weaponsSrc, v, "PickupRadius", 10),
                LaserSight = ReadBoolProp(weaponsSrc, v, "LaserSight"),
                LaserDeflection = ReadNumProp(weaponsSrc, v, "LaserDeflection", 0),
                MuzzleFlashEffect = ReadStringProp(weaponsSrc, v, "MuzzleFlashEffect"),
                ShellEffect = ReadStringProp(weaponsSrc, v, "ShellEffect"),
                ShootRange = ReadNumProp(weaponsSrc, v, "ShootRange", 300),
                FireSequence = seq,
                Projectile = proj,
                SpriteFolder = FindWpnSprite(spriteClass),
                SpawnTableIndex = spawnIndexMap.GetValueOrDefault(id, -1)
            });
        }

        // 3. Melee (4) — Weapons.as:98,110,122,134 (WeaponMeleeData(3, props))
        var melees = new (string VarName, string DataVar, string DisplayName, string SpriteClass)[]
        {
            ("pm_fists", "wm_fists", "Fists", ""),
            ("pm_machete", "wm_machete", "Machete", "wpn_machete"),
            ("pm_axe", "wm_axe", "Axe", "wpn_axe"),
            ("pm_sword", "wm_sword", "Sword", "wpn_sword")
        };

        foreach (var (v, dv, displayName, spriteClass) in melees)
        {
            string id = ReadStringProp(weaponsSrc, v, "WeaponType");
            int ammo = (int)Math.Round(ReadCtorFirstNumber(weaponsSrc, dv, "WeaponMeleeData", 3));
            result.Add(new WeaponDef
            {
                Id = id,
                Name = displayName,
                Category = WeaponCategory.Melee,
                AnimType = ReadStringProp(weaponsSrc, v, "Animation"),
                MaxAmmo = ammo,
                PickupSound = ReadStringProp(weaponsSrc, v, "PickupSound"),
                PickupRadius = ReadNumProp(weaponsSrc, v, "PickupRadius", 10),
                HitSound = ReadStringProp(weaponsSrc, v, "HitSound"),
                MeleeDamage = ReadNumArrayProp(weaponsSrc, v, "HitPunchFrameDamage"),
                MeleeRange = ReadNumArrayProp(weaponsSrc, v, "Range"),
                SwingComboSounds = ReadStringArrayProp(weaponsSrc, v, "SwingComboSounds"),
                SwingComboEffects = ReadStringArrayProp(weaponsSrc, v, "SwingComboEffects"),
                HitMaterialSounds = ReadPairArrayProp(weaponsSrc, v, "HitMaterialSounds"),
                HitMaterialEffects = ReadPairArrayProp(weaponsSrc, v, "HitMaterialEffects"),
                SpriteFolder = string.IsNullOrEmpty(spriteClass) ? "" : FindWpnSprite(spriteClass),
                SpawnTableIndex = spawnIndexMap.GetValueOrDefault(id, -1)
            });
        }

        // 4. Throwables (2)
        var throwables = new (string VarName, string DataVar, string DisplayName, string SpriteClass)[]
        {
            ("pt_grenades", "wt_grenades", "Grenades", "wpn_grenades"),
            ("pt_molotovs", "wt_molotovs", "Molotovs", "wpn_molotovs")
        };

        foreach (var (v, dv, displayName, spriteClass) in throwables)
        {
            string id = ReadStringProp(weaponsSrc, v, "WeaponType");
            int ammo = (int)Math.Round(ReadCtorFirstNumber(weaponsSrc, dv, "WeaponThrowableData", 3));
            result.Add(new WeaponDef
            {
                Id = id,
                Name = displayName,
                Category = WeaponCategory.Throwable,
                AnimType = ReadStringProp(weaponsSrc, v, "AnimType"),
                MaxAmmo = ammo,
                ThrowType = ReadStringProp(weaponsSrc, v, "ThrowType"),
                ThrowTimer = (int)Math.Round(ReadNumProp(weaponsSrc, v, "ThrowTimer", 0)),
                AimSound = ReadStringProp(weaponsSrc, v, "AimSound"),
                PickupSound = ReadStringProp(weaponsSrc, v, "PickupSound"),
                PickupRadius = ReadNumProp(weaponsSrc, v, "PickupRadius", 10),
                SpriteFolder = FindWpnSprite(spriteClass),
                SpawnTableIndex = spawnIndexMap.GetValueOrDefault(id, -1)
            });
        }

        // 5. Powerups (4) — Weapons.as:325-336 (MaxAmmo matches AS3 WeaponPowerupData(ammo, props))
        result.Add(new WeaponDef
        {
            Id = "SLOMO05",
            Name = "Slowmo 5s",
            Category = WeaponCategory.Powerup,
            AnimType = "SLOMO05",
            MaxAmmo = (int)Math.Round(ReadCtorFirstNumber(weaponsSrc, "w_slowmo_05", "WeaponPowerupData", 5)),
            SlowmoDuration = 5,
            PickupRadius = ReadNumProp(weaponsSrc, "w_slowmo_p_05", "PickupRadius", 12),
            PickupSound = ReadStringProp(weaponsSrc, "w_slowmo_p_05", "PickupSound"),
            SpriteFolder = FindWpnSprite("wpn_slowmo_05"),
            SpawnTableIndex = 11
        });
        result.Add(new WeaponDef
        {
            Id = "SLOMO10",
            Name = "Slowmo 10s",
            Category = WeaponCategory.Powerup,
            AnimType = "SLOMO10",
            MaxAmmo = (int)Math.Round(ReadCtorFirstNumber(weaponsSrc, "w_slowmo_10", "WeaponPowerupData", 10)),
            SlowmoDuration = 10,
            PickupRadius = ReadNumProp(weaponsSrc, "w_slowmo_p_10", "PickupRadius", 12),
            PickupSound = ReadStringProp(weaponsSrc, "w_slowmo_p_10", "PickupSound"),
            SpriteFolder = FindWpnSprite("wpn_slowmo_10"),
            SpawnTableIndex = 12
        });
        double pillsHeal = ReadCtorFirstNumber(weaponsSrc, "w_pills", "WeaponPowerupData", 25);
        result.Add(new WeaponDef
        {
            Id = "PILLS",
            Name = "Pills (+25 HP)",
            Category = WeaponCategory.Powerup,
            AnimType = "PILLS",
            MaxAmmo = (int)Math.Round(pillsHeal),
            HealAmount = pillsHeal,
            PickupRadius = ReadNumProp(weaponsSrc, "w_health_p", "PickupRadius", 12),
            PickupSound = ReadStringProp(weaponsSrc, "w_health_p", "PickupSound"),
            SpriteFolder = FindWpnSprite("wpn_pills"),
            SpawnTableIndex = 13
        });
        double medkitHeal = ReadCtorFirstNumber(weaponsSrc, "w_medkit", "WeaponPowerupData", 50);
        result.Add(new WeaponDef
        {
            Id = "MEDKIT",
            Name = "Medkit (+50 HP)",
            Category = WeaponCategory.Powerup,
            AnimType = "MEDKIT",
            MaxAmmo = (int)Math.Round(medkitHeal),
            HealAmount = medkitHeal,
            PickupRadius = ReadNumProp(weaponsSrc, "w_health_p", "PickupRadius", 12),
            PickupSound = ReadStringProp(weaponsSrc, "w_health_p", "PickupSound"),
            SpriteFolder = FindWpnSprite("wpn_medkit"),
            SpawnTableIndex = 14
        });

        return result;
    }

    private List<CharacterDef> ExtractCharacters()
    {
        // AS3: Code/Data/Players/PlayerCharacter.as
        string src = ReadAs(Path.Combine("Data", "Players", "PlayerCharacter.as"));
        var spriteIndex = BuildSpriteFolderIndex();
        double brightness = 0.05;
        var bm = Regex.Match(src, @"BRIGHTNESS:Number\s*=\s*([0-9.]+)");
        if (bm.Success) brightness = ParseDouble(bm.Groups[1].Value);

        var chars = new (int Id, string Key, string Name, string SpriteKey, bool Locked)[]
        {
            (1, "JOHNNY", "Johnny", "player_johnny", false),
            (2, "BORIS", "Boris", "player_boris", false),
            (3, "AGENT", "Agent", "player_agent", false),
            (4, "BILLY", "Billy", "player_billy", false),
            (5, "SCOTT", "Scott", "player_scott", false),
            (6, "FUNNYMAN", "Funnyman", "player_funnyman", true),
            (7, "MAC", "Mac", "player_mac", false),
            (8, "JEFF", "Jeff", "player_jeff", false)
        };

        return chars.Select(c => new CharacterDef
        {
            Id = c.Id,
            Key = c.Key,
            Name = c.Name,
            SpriteKey = c.SpriteKey,
            SpriteFolder = spriteIndex.GetValueOrDefault(c.SpriteKey, string.Empty),
            LockedByDefault = c.Locked,
            Brightness = brightness
        }).ToList();
    }

    private SoundTableDef ExtractSounds()
    {
        // AS3: Code/Handler/Sounds.as
        string src = ReadAs(Path.Combine("Handler", "Sounds.as"));
        string soundsDir = Path.Combine(_decompiledRoot, "assets", "sounds");

        // Map Flash sound class name -> relative asset path (e.g., "gun00" -> "sounds/2595_gun00.mp3")
        var classToFile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(soundsDir))
        {
            foreach (string file in Directory.GetFiles(soundsDir))
            {
                string fileName = Path.GetFileName(file);
                var m = Regex.Match(fileName, @"^\d+_(.+)\.(mp3|wav|ogg)$", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    classToFile[m.Groups[1].Value] = $"sounds/{fileName}";
                }
            }
        }

        string ResolveSoundClass(string cls) => classToFile.TryGetValue(cls, out var f) ? f : string.Empty;

        var table = new SoundTableDef
        {
            DefaultEffectVolume = 0.8,
            MenuMusic = ResolveSoundClass("superfighters_theme"),
            AmbientMusic = ResolveSoundClass("ambient_loop_1")
        };

        var pushRegex = new Regex(
            @"this\.(_sounds|_mighty_sounds)\.push\(\[\s*""([^""]+)""\s*,\s*([0-9.]+)\s*,\s*\[([^\]]+)\]\s*\]\)",
            RegexOptions.Compiled);

        foreach (Match m in pushRegex.Matches(src))
        {
            bool isMighty = m.Groups[1].Value == "_mighty_sounds";
            string key = m.Groups[2].Value.ToUpperInvariant();
            double vol = ParseDouble(m.Groups[3].Value);
            var files = Regex.Matches(m.Groups[4].Value, @"new\s+(\w+)\(\)")
                .Select(cm => ResolveSoundClass(cm.Groups[1].Value))
                .Where(f => !string.IsNullOrEmpty(f))
                .ToList();

            table.Groups.Add(new SoundGroupDef
            {
                Key = key,
                Volume = vol,
                IsMighty = isMighty,
                Files = files
            });
        }

        return table;
    }

    private MapDef ExtractStorageMap()
    {
        // AS3: Code/Handler/Maps.as:2321-2826 GenerateMapStorage
        string src = ReadAs(Path.Combine("Handler", "Maps.as"));
        int start = src.IndexOf("private function GenerateMapStorage()", StringComparison.Ordinal);
        int end = src.IndexOf("private function GenerateMapTestingFloor()", start, StringComparison.Ordinal);
        if (start < 0 || end < 0)
            throw new InvalidOperationException("GenerateMapStorage not found in Maps.as");

        string body = src.Substring(start, end - start);

        var map = new MapDef
        {
            Id = "storage",
            MapName = "STORAGE",
            FlashLevelIndex = 2,
            BackgroundImage = "images/28.png",
            BackgroundOffsetX = 0,
            BackgroundOffsetY = 0
        };

        // 1. MapArea
        var areaMatch = Regex.Match(body, @"this\.mapArea\s*=\s*new\s+Rectangle\(([^)]+)\)");
        if (areaMatch.Success)
        {
            var p = areaMatch.Groups[1].Value.Split(',').Select(EvalSimpleExpr).ToArray();
            map.MapArea = new RectDef { X = p[0], Y = p[1], Width = p[2], Height = p[3] };
        }

        // 2. PlayerSpawns
        var psMatch = Regex.Match(body, @"this\.playerSpawns\s*=\s*new\s+Array\(([\s\S]*?)\);");
        if (psMatch.Success)
        {
            foreach (Match pt in Regex.Matches(psMatch.Groups[1].Value, @"new\s+Point\(\s*([^,]+)\s*,\s*([^)]+)\s*\)"))
            {
                map.PlayerSpawns.Add(new Vec2Def
                {
                    X = EvalSimpleExpr(pt.Groups[1].Value),
                    Y = EvalSimpleExpr(pt.Groups[2].Value)
                });
            }
        }

        // 3. WeaponSpawns
        foreach (Match wm in Regex.Matches(body, @"new\s+WeaponSpawnData\(\s*([^,]+)\s*,\s*([^,]+)\s*,\s*new\s+Array\(([^)]+)\)\s*\)"))
        {
            map.WeaponSpawns.Add(new WeaponSpawnPointDef
            {
                X = EvalSimpleExpr(wm.Groups[1].Value),
                Y = EvalSimpleExpr(wm.Groups[2].Value),
                Chances = wm.Groups[3].Value.Split(',').Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToList()
            });
        }

        // 4. Portals (AS3 PortalData(portal, targetPortal, triggerVelocity, inverseX, inverseY))
        foreach (Match pm in Regex.Matches(body, @"new\s+PortalData\(\s*new\s+Rectangle\(([^)]+)\)\s*,\s*new\s+Rectangle\(([^)]+)\)\s*,\s*new\s+Point\(([^)]+)\)\s*,\s*(true|false)\s*,\s*(true|false)\s*\)"))
        {
            var r1 = pm.Groups[1].Value.Split(',').Select(EvalSimpleExpr).ToArray();
            var r2 = pm.Groups[2].Value.Split(',').Select(EvalSimpleExpr).ToArray();
            var dir = pm.Groups[3].Value.Split(',').Select(EvalSimpleExpr).ToArray();
            map.Portals.Add(new PortalDef
            {
                Rect1 = new RectDef { X = r1[0], Y = r1[1], Width = r1[2], Height = r1[3] },
                Rect2 = new RectDef { X = r2[0], Y = r2[1], Width = r2[2], Height = r2[3] },
                Dir = new Vec2Def { X = dir[0], Y = dir[1] },
                InverseX = pm.Groups[4].Value == "true",
                InverseY = pm.Groups[5].Value == "true",
                AllowPlayers = true,
                AllowObjects = true
            });
        }

        // 5. CreateGroundBox (Maps.as + MapPremadeItems.as:171-172 +0.5/30 expansion)
        var boxRegex = new Regex(
            @"(?:(\w+)\s*=\s*)?this\.Handler_WorldItems\.CreateGroundBox\(\s*this\.Handler_WorldItems\.Material\.(\w+)\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*new\s+Array\(([^)]+)\)\s*\);(?:\s*\r?\n\s*\1\.GetUserData\(\)\.tiltValue\s*=\s*(-?\d+);)?",
            RegexOptions.Compiled);

        foreach (Match bm in boxRegex.Matches(body))
        {
            double rawW = EvalSimpleExpr(bm.Groups[6].Value);
            double rawH = EvalSimpleExpr(bm.Groups[7].Value);
            map.GroundBoxes.Add(new GroundBoxDef
            {
                VarName = bm.Groups[1].Success ? bm.Groups[1].Value : null,
                Material = bm.Groups[2].Value,
                X = EvalSimpleExpr(bm.Groups[3].Value),
                Y = EvalSimpleExpr(bm.Groups[4].Value),
                Angle = EvalSimpleExpr(bm.Groups[5].Value),
                RawWidth = rawW,
                RawHeight = rawH,
                WidthExpanded = rawW + 0.5 / 30.0,
                HeightExpanded = rawH + 0.5 / 30.0,
                Tags = bm.Groups[8].Value.Split(',').Select(s => s.Trim().Trim('"')).Where(s => !string.IsNullOrEmpty(s)).ToList(),
                TiltValue = bm.Groups[9].Success ? int.Parse(bm.Groups[9].Value, CultureInfo.InvariantCulture) : 0
            });
        }

        // 6. CreateGroundPolygon (Maps.as + MapPremadeItems.as:2807 IncreaseCorners)
        var polyRegex = new Regex(
            @"(\w+)\s*=\s*this\.Handler_WorldItems\.CreateGroundPolygon\(\s*this\.Handler_WorldItems\.Material\.(\w+)\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*new\s+Array\(([\s\S]*?)\)\s*,\s*new\s+Array\(([^)]+)\)\s*\);(?:\s*\r?\n\s*\1\.GetUserData\(\)\.tiltValue\s*=\s*(-?\d+);)?",
            RegexOptions.Compiled);

        foreach (Match pym in polyRegex.Matches(body))
        {
            var rawVerts = new List<double[]>();
            var expVerts = new List<double[]>();
            foreach (Match vm in Regex.Matches(pym.Groups[6].Value, @"\[\s*([^,\]]+)\s*,\s*([^\]]+)\s*\]"))
            {
                double vx = EvalSimpleExpr(vm.Groups[1].Value);
                double vy = EvalSimpleExpr(vm.Groups[2].Value);
                rawVerts.Add(new[] { vx, vy });
                expVerts.Add(new[] { IncreaseCorner(vx), IncreaseCorner(vy) });
            }

            map.GroundPolygons.Add(new GroundPolygonDef
            {
                VarName = pym.Groups[1].Value,
                Material = pym.Groups[2].Value,
                X = EvalSimpleExpr(pym.Groups[3].Value),
                Y = EvalSimpleExpr(pym.Groups[4].Value),
                Angle = EvalSimpleExpr(pym.Groups[5].Value),
                RawVertices = rawVerts,
                ExpandedVertices = expVerts,
                Tags = pym.Groups[7].Value.Split(',').Select(s => s.Trim().Trim('"')).Where(s => !string.IsNullOrEmpty(s)).ToList(),
                TiltValue = pym.Groups[8].Success ? int.Parse(pym.Groups[8].Value, CultureInfo.InvariantCulture) : 0
            });
        }

        // 7. AddObject (all dynamic props, excluding holder1/holder2 computed from crate_hanging positions)
        var fixedLampVars = new HashSet<string>(
            Regex.Matches(body, @"AddLimitedJoint\(this\.Handler_WorldItems\.Ground,(\w+),").Select(m => m.Groups[1].Value),
            StringComparer.Ordinal);

        // Identify conditional office furniture lines (lines 2380-2401)
        int officeStart = body.IndexOf("if(50 >= Math.random() * 100)", StringComparison.Ordinal);
        int officeElse = officeStart >= 0 ? body.IndexOf("else", officeStart, StringComparison.Ordinal) : -1;
        int officeEnd = officeElse >= 0 ? body.IndexOf("crate_hanging_1 =", officeElse, StringComparison.Ordinal) : -1;

        var objRegex = new Regex(
            @"(?:(\w+)\s*=\s*)?this\.Handler_WorldItems\.AddObject\(\s*""([^""]+)""\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^,]+)\s*,\s*new\s+b2Vec2\([^)]*\)\s*,\s*([^)]+)\s*\);",
            RegexOptions.Compiled);

        foreach (Match om in objRegex.Matches(body))
        {
            string typeStr = om.Groups[2].Value;
            if (typeStr == "CRATE_HANGING_HOLDER")
                continue; // Constructed via HangingCrates list

            string xExpr = om.Groups[3].Value.Trim();
            string yExpr = om.Groups[4].Value.Trim();
            if (xExpr.Contains("GetPosition", StringComparison.Ordinal) || yExpr.Contains("GetPosition", StringComparison.Ordinal))
                continue;

            string? varName = om.Groups[1].Success ? om.Groups[1].Value : null;
            var options = typeStr.Split(',').Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();

            string? condGroup = null;
            if (officeStart >= 0 && officeEnd > officeStart && om.Index > officeStart && om.Index < officeEnd)
            {
                condGroup = om.Index < officeElse ? "office_table" : "office_desk";
            }

            map.Objects.Add(new MapObjectSpawnDef
            {
                VarName = varName,
                TypeString = typeStr,
                PrimaryType = options[0],
                TypeOptions = options,
                X = EvalSimpleExpr(xExpr),
                Y = EvalSimpleExpr(yExpr),
                Angle = EvalSimpleExpr(om.Groups[5].Value),
                AngularVelocity = EvalSimpleExpr(om.Groups[6].Value),
                IsFixedLamp = varName != null && fixedLampVars.Contains(varName),
                ConditionalGroup = condGroup
            });
        }

        // 8. HangingLamps (Maps.as:2771-2773)
        foreach (Match hl in Regex.Matches(body, @"AddHangingLamp\(new\s+Point\(([^,]+),([^)]+)\)\s*,\s*([^)]+)\)"))
        {
            map.HangingLamps.Add(new HangingLampDef
            {
                CeilX = EvalSimpleExpr(hl.Groups[1].Value),
                CeilY = EvalSimpleExpr(hl.Groups[2].Value),
                LineLength = EvalSimpleExpr(hl.Groups[3].Value)
            });
        }

        // 9. HangingCrates (Maps.as:2783-2790)
        foreach (Match hc in Regex.Matches(body, @"AddLimitedJoint\((crate_hanging_\d+),\s*holder\d+"))
        {
            map.HangingCrates.Add(new HangingCrateDef
            {
                CrateVarName = hc.Groups[1].Value,
                CeilY = 51.0 / 30.0
            });
        }

        // 10. GlassWalls (Maps.as:2793)
        foreach (Match gw in Regex.Matches(body, @"AddGlass\(new\s+Point\(([^,]+),([^)]+)\)\s*,\s*new\s+Point\(([^,]+),([^)]+)\)\)"))
        {
            map.GlassWalls.Add(new GlassWallDef
            {
                X1 = EvalSimpleExpr(gw.Groups[1].Value),
                Y1 = EvalSimpleExpr(gw.Groups[2].Value),
                X2 = EvalSimpleExpr(gw.Groups[3].Value),
                Y2 = EvalSimpleExpr(gw.Groups[4].Value)
            });
        }

        // 11. Elevators (Maps.as:2794)
        foreach (Match ev in Regex.Matches(body, @"CreateElevator\((\w+)\s*,\s*([^,]+)\s*,\s*([^)]+)\)"))
        {
            map.Elevators.Add(new ElevatorDef
            {
                ObjectVarName = ev.Groups[1].Value,
                TravelPixels = EvalSimpleExpr(ev.Groups[2].Value),
                Speed = EvalSimpleExpr(ev.Groups[3].Value)
            });
        }

        return map;
    }

    private static double IncreaseCorner(double v)
    {
        // MapPremadeItems.as:2807
        if (v < 0) return v - 0.5 / 30.0;
        if (v > 0) return v + 0.5 / 30.0;
        return v;
    }

    private static double EvalSimpleExpr(string expr)
    {
        expr = expr.Trim();
        if (double.TryParse(expr, NumberStyles.Float, CultureInfo.InvariantCulture, out double direct))
            return direct;

        var div = expr.Split('/');
        if (div.Length == 2 &&
            double.TryParse(div[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double num) &&
            double.TryParse(div[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double den))
        {
            return num / den;
        }

        var mul = expr.Split('*');
        if (mul.Length == 2 &&
            double.TryParse(mul[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double a) &&
            double.TryParse(mul[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
        {
            return a * b;
        }

        throw new FormatException($"Cannot evaluate numeric AS3 expression: '{expr}'");
    }

    private static double ParseDouble(string s) => double.Parse(s.Trim(), CultureInfo.InvariantCulture);

    private static string ReadStringProp(string src, string varName, string prop)
    {
        var m = Regex.Match(src, $@"this\.{Regex.Escape(varName)}\.{Regex.Escape(prop)}\s*=\s*""([^""]*)""");
        return m.Success ? m.Groups[1].Value : string.Empty;
    }

    private static string ReadGetterProp(string src, string varName, string prop)
    {
        var m = Regex.Match(src, $@"this\.{Regex.Escape(varName)}\.{Regex.Escape(prop)}\s*=\s*this\.w_projectiles\.(\w+)");
        return m.Success ? m.Groups[1].Value : string.Empty;
    }

    private static double ReadNumProp(string src, string varName, string prop, double fallback)
    {
        var m = Regex.Match(src, $@"this\.{Regex.Escape(varName)}\.{Regex.Escape(prop)}\s*=\s*([^;]+);");
        return m.Success ? EvalSimpleExpr(m.Groups[1].Value) : fallback;
    }

    private static bool ReadBoolProp(string src, string varName, string prop)
    {
        var m = Regex.Match(src, $@"this\.{Regex.Escape(varName)}\.{Regex.Escape(prop)}\s*=\s*(true|false);");
        return m.Success && m.Groups[1].Value == "true";
    }

    private static double ReadCtorFirstNumber(string src, string varName, string ctorName, double fallback)
    {
        var m = Regex.Match(src, $@"this\.{Regex.Escape(varName)}\s*=\s*new\s+{Regex.Escape(ctorName)}\(\s*([^,]+)\s*,");
        return m.Success ? EvalSimpleExpr(m.Groups[1].Value) : fallback;
    }

    private static List<double> ReadNumArrayProp(string src, string varName, string prop)
    {
        var m = Regex.Match(src, $@"this\.{Regex.Escape(varName)}\.{Regex.Escape(prop)}\s*=\s*new\s+Array\(([^)]*)\)");
        if (!m.Success) return new();
        return m.Groups[1].Value.Split(',').Select(EvalSimpleExpr).ToList();
    }

    private static List<string> ReadStringArrayProp(string src, string varName, string prop)
    {
        var m = Regex.Match(src, $@"this\.{Regex.Escape(varName)}\.{Regex.Escape(prop)}\s*=\s*new\s+Array\(([^)]*)\)");
        if (!m.Success) return new();
        return Regex.Matches(m.Groups[1].Value, @"""([^""]*)""").Select(x => x.Groups[1].Value).ToList();
    }

    private static Dictionary<string, string> ReadPairArrayProp(string src, string varName, string prop)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var m = Regex.Match(src, $@"this\.{Regex.Escape(varName)}\.{Regex.Escape(prop)}\s*=\s*new\s+Array\(([^;]+)\);");
        if (!m.Success) return dict;
        foreach (Match pm in Regex.Matches(m.Groups[1].Value, @"\[\s*""([^""]+)""\s*,\s*""([^""]+)""\s*\]"))
        {
            dict[pm.Groups[1].Value] = pm.Groups[2].Value;
        }
        return dict;
    }

    private static void WriteJson<T>(string path, T value)
    {
        string json = JsonSerializer.Serialize(value, ModLoader.JsonOptions);
        File.WriteAllText(path, json);
    }
}

public sealed class ExtractionReport
{
    public int MaterialsCount { get; set; }
    public int PremadeObjectsCount { get; set; }
    public int WeaponsCount { get; set; }
    public int CharactersCount { get; set; }
    public int SoundGroupsCount { get; set; }
    public int MapsCount { get; set; }
}
