using Superfighters.Content;
using Superfighters.Tools;

string repoRoot = FindRepoRoot(AppContext.BaseDirectory);

if (args.Any(a => a.Equals("--bot-arena", StringComparison.OrdinalIgnoreCase)))
{
    var opts = ParseBotArenaArgs(args, Path.Combine(repoRoot, "logs", "bot_arena"));
    string baseContent = Path.Combine(repoRoot, "content", "base");
    string modsDir = Path.Combine(repoRoot, "mods");
    string assetsDir = Path.Combine(repoRoot, "decompiled", "assets");
    var loader = new ModLoader();
    var registry = loader.Load(baseContent, modsDir, assetsDir);
    return BotArenaRunner.Run(registry, opts);
}

string decompiledDir = Path.Combine(repoRoot, "decompiled");
string contentBaseDir = Path.Combine(repoRoot, "content", "base");

if (args.Length >= 2 && args[0] == "--extract")
{
    decompiledDir = Path.GetFullPath(args[1]);
    if (args.Length >= 3) contentBaseDir = Path.GetFullPath(args[2]);
}

var extractor = new FlashContentExtractor(decompiledDir, contentBaseDir);
var report = extractor.ExtractAll();

Console.WriteLine($"[Superfighters.Tools] Extracted content/base from {decompiledDir}:");
Console.WriteLine($"  Materials:       {report.MaterialsCount}");
Console.WriteLine($"  PremadeObjects:  {report.PremadeObjectsCount}");
Console.WriteLine($"  Weapons/Items:   {report.WeaponsCount}");
Console.WriteLine($"  Characters:      {report.CharactersCount}");
Console.WriteLine($"  Sound Groups:    {report.SoundGroupsCount}");
Console.WriteLine($"  Maps:            {report.MapsCount}");
return 0;

static BotArenaOptions ParseBotArenaArgs(string[] argv, string defaultOut)
{
    var opts = new BotArenaOptions { OutputDir = defaultOut };
    for (int i = 0; i < argv.Length; i++)
    {
        string a = argv[i];
        if (a.Equals("--matches", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length && int.TryParse(argv[++i], out int m))
            opts.Matches = Math.Max(1, m);
        else if (a.Equals("--bots", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length && int.TryParse(argv[++i], out int b))
            opts.BotsPerMatch = Math.Clamp(b, 2, 16);
        else if (a.Equals("--max-ticks", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length && int.TryParse(argv[++i], out int t))
            opts.MaxTicksPerMatch = Math.Max(24, t);
        else if (a.Equals("--seed", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length && ulong.TryParse(argv[++i], out ulong s))
            opts.BaseSeed = s;
        else if (a.Equals("--map", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length)
            opts.MapId = argv[++i];
        else if (a.Equals("--out", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length)
            opts.OutputDir = Path.GetFullPath(argv[++i]);
        else if (a.Equals("--parallel", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length && int.TryParse(argv[++i], out int p))
            opts.MaxParallelism = Math.Max(1, p);
    }
    return opts;
}

static string FindRepoRoot(string startDir)
{
    string? cur = startDir;
    while (!string.IsNullOrEmpty(cur))
    {
        if (Directory.Exists(Path.Combine(cur, "content", "base")))
            return cur;
        cur = Directory.GetParent(cur)?.FullName;
    }
    return Directory.GetCurrentDirectory();
}
