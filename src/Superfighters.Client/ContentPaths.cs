using Superfighters.Client.App;
using Superfighters.Content;

namespace Superfighters.Client;

/// <summary>
/// Resolves content/base, mods, assets (portable or decompiled/assets), and writable user data
/// whether running from the git repository, a portable win-x64 ZIP, or an installed Windows copy.
/// </summary>
public sealed record RuntimePaths(
    string BaseRoot,
    string ContentBaseDir,
    string ModsDir,
    string AssetsDir,
    string LogsDir,
    string ConfigPath,
    string UserDataDir = "",
    string SaveGamePath = "",
    string LegacyStageProgressPath = "",
    string LatestTelemetryPath = "",
    bool IsPortable = true);

public static class ContentPaths
{
    public static RuntimePaths Discover() => ClientPaths.Discover();

    public static GameContentRegistry LoadRegistry(RuntimePaths paths)
    {
        var loader = new ModLoader();
        return loader.Load(paths.ContentBaseDir, paths.ModsDir, paths.AssetsDir);
    }

    public static void ReloadCharactersFast(RuntimePaths paths, GameContentRegistry registry)
    {
        var loader = new ModLoader();
        loader.ReloadCharactersIncremental(registry, paths.ContentBaseDir, paths.ModsDir, paths.AssetsDir);
    }
}
