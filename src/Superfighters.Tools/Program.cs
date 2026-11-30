using Superfighters.Tools;

string repoRoot = FindRepoRoot(AppContext.BaseDirectory);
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

static string FindRepoRoot(string startDir)
{
    string? cur = startDir;
    while (!string.IsNullOrEmpty(cur))
    {
        if (Directory.Exists(Path.Combine(cur, "decompiled")))
            return cur;
        cur = Directory.GetParent(cur)?.FullName;
    }
    return Directory.GetCurrentDirectory();
}
