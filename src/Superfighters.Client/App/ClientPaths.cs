using Superfighters.Content;

namespace Superfighters.Client.App;

/// <summary>
/// Client-facing path discovery that separates read-only installation content
/// (content/base, assets) from writable user data (Portable vs %LOCALAPPDATA%\SuperfightersRemake\).
/// </summary>
public static class ClientPaths
{
    public static RuntimePaths Discover()
    {
        string exeDir = AppContext.BaseDirectory;
        string cwd = Directory.GetCurrentDirectory();

        string? root = FindContentRoot(exeDir)
            ?? FindContentRoot(cwd)
            ?? WalkUpForContentRoot(cwd)
            ?? WalkUpForContentRoot(exeDir);
        if (root == null)
        {
            throw new DirectoryNotFoundException(
                $"Could not locate 'content/base' from exe dir '{exeDir}' or working dir '{cwd}'.");
        }

        string contentBase = Path.Combine(root, "content", "base");
        string assetsDir = Path.Combine(root, "assets");
        if (!Directory.Exists(assetsDir))
        {
            string decomp = Path.Combine(root, "decompiled", "assets");
            if (Directory.Exists(decomp))
                assetsDir = decomp;
        }

        var userData = UserDataPathResolver.Resolve(root);

        return new RuntimePaths(
            BaseRoot: root,
            ContentBaseDir: contentBase,
            ModsDir: userData.ModsDir,
            AssetsDir: assetsDir,
            LogsDir: userData.LogsDir,
            ConfigPath: userData.ConfigPath,
            UserDataDir: userData.UserDataDir,
            SaveGamePath: userData.SaveGamePath,
            LegacyStageProgressPath: userData.LegacyStageProgressPath,
            LatestTelemetryPath: userData.LatestTelemetryPath,
            IsPortable: userData.IsPortable);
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
