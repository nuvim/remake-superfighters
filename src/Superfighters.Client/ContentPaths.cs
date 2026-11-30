using Superfighters.Content;

namespace Superfighters.Client;

/// <summary>
/// Resolves content/base, mods, assets (portable or decompiled/assets), and logs directories
/// whether running from the git repository OR from a standalone win-x64 publish folder outside the repo.
/// </summary>
public sealed record RuntimePaths(
    string BaseRoot,
    string ContentBaseDir,
    string ModsDir,
    string AssetsDir,
    string LogsDir,
    string ConfigPath);

public static class ContentPaths
{
    public static RuntimePaths Discover()
    {
        string exeDir = AppContext.BaseDirectory;
        string cwd = Directory.GetCurrentDirectory();

        string? root = FindContentRoot(exeDir) ?? FindContentRoot(cwd) ?? WalkUpForContentRoot(cwd) ?? WalkUpForContentRoot(exeDir);
        if (root == null)
        {
            throw new DirectoryNotFoundException(
                $"Could not locate 'content/base' from exe dir '{exeDir}' or working dir '{cwd}'.");
        }

        string contentBase = Path.Combine(root, "content", "base");
        string modsDir = Path.Combine(root, "mods");
        Directory.CreateDirectory(modsDir);

        string assetsDir = Path.Combine(root, "assets");
        if (!Directory.Exists(assetsDir))
        {
            string decomp = Path.Combine(root, "decompiled", "assets");
            if (Directory.Exists(decomp))
                assetsDir = decomp;
        }

        string logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(logsDir);

        string configPath = Path.Combine(root, "keybindings.json");
        return new RuntimePaths(root, contentBase, modsDir, assetsDir, logsDir, configPath);
    }

    public static GameContentRegistry LoadRegistry(RuntimePaths paths)
    {
        var loader = new ModLoader();
        return loader.Load(paths.ContentBaseDir, paths.ModsDir, paths.AssetsDir);
    }

    private static string? FindContentRoot(string dir)
    {
        if (Directory.Exists(Path.Combine(dir, "content", "base")))
            return Path.GetFullPath(dir);
        return null;
    }

    private static string? WalkUpForContentRoot(string startDir)
    {
        var cur = new DirectoryInfo(startDir);
        for (int i = 0; i < 8 && cur != null; i++)
        {
            if (Directory.Exists(Path.Combine(cur.FullName, "content", "base")))
                return cur.FullName;
            cur = cur.Parent;
        }
        return null;
    }
}
