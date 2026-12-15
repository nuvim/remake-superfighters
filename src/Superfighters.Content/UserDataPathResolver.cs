namespace Superfighters.Content;

public sealed record ResolvedUserDataPaths(
    string UserDataDir,
    string ModsDir,
    string LogsDir,
    string ConfigPath,
    string SaveGamePath,
    string LegacyStageProgressPath,
    string LatestTelemetryPath,
    bool IsPortable);

/// <summary>
/// Resolves writable user data locations cleanly across Portable ZIPs, dev checkouts,
/// and Windows Installed copies (e.g. Program Files / Inno Setup) using real write probes.
/// </summary>
public static class UserDataPathResolver
{
    public const string PortableFlagFileName = "portable.flag";
    public const string InstalledAppFolderName = "SuperfightersRemake";
    public const string LegacyAppFolderName = "Superfighters";

    public static ResolvedUserDataPaths Resolve(
        string installRoot,
        string? localAppDataRoot = null,
        Func<string, bool>? canWriteProbe = null)
    {
        string normalizedInstall = Path.GetFullPath(installRoot);
        string appDataBase = string.IsNullOrWhiteSpace(localAppDataRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : Path.GetFullPath(localAppDataRoot);
        string installedUserRoot = Path.Combine(appDataBase, InstalledAppFolderName);
        var probe = canWriteProbe ?? CanWriteDirectory;

        bool hasPortableFlag = File.Exists(Path.Combine(normalizedInstall, PortableFlagFileName));
        bool hasUninstaller = File.Exists(Path.Combine(normalizedInstall, "unins000.exe"));
        bool isDevRepo = File.Exists(Path.Combine(normalizedInstall, "Superfighters.sln"));

        bool usePortable;
        if (hasPortableFlag)
        {
            usePortable = probe(normalizedInstall);
        }
        else if (isDevRepo)
        {
            usePortable = probe(normalizedInstall);
        }
        else if (hasUninstaller || IsUnderSystemProgramsDir(normalizedInstall))
        {
            usePortable = false;
        }
        else
        {
            usePortable = probe(normalizedInstall);
        }

        string userRoot = usePortable ? normalizedInstall : installedUserRoot;
        if (!usePortable)
        {
            MigrateLegacyInstalledFilesIfNeeded(
                Path.Combine(appDataBase, LegacyAppFolderName),
                installedUserRoot);
        }

        string modsDir = Path.Combine(userRoot, "mods");
        string logsDir = Path.Combine(userRoot, "logs");
        TryCreateDir(userRoot);
        TryCreateDir(modsDir);
        TryCreateDir(logsDir);

        return new ResolvedUserDataPaths(
            UserDataDir: userRoot,
            ModsDir: modsDir,
            LogsDir: logsDir,
            ConfigPath: Path.Combine(userRoot, "keybindings.json"),
            SaveGamePath: Path.Combine(userRoot, "savegame.json"),
            LegacyStageProgressPath: Path.Combine(userRoot, "stage_progress.json"),
            LatestTelemetryPath: Path.Combine(userRoot, "telemetria_ultima_sessao.txt"),
            IsPortable: usePortable);
    }

    public static bool CanWriteDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string probePath = Path.Combine(directory, $".sf_write_probe_{Guid.NewGuid():N}.tmp");
            using (File.Create(probePath))
            {
            }
            File.Delete(probePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsUnderSystemProgramsDir(string path)
    {
        string normalized = Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

        string[] protectedRoots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
        };

        for (int i = 0; i < protectedRoots.Length; i++)
        {
            string root = protectedRoots[i];
            if (string.IsNullOrWhiteSpace(root))
                continue;
            string normRoot = Path.GetFullPath(root)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (normalized.Equals(normRoot, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(normRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static void MigrateLegacyInstalledFilesIfNeeded(string legacyRoot, string targetRoot)
    {
        if (!Directory.Exists(legacyRoot))
            return;

        TryCreateDir(targetRoot);
        string[] files = { "keybindings.json", "savegame.json", "stage_progress.json" };
        for (int i = 0; i < files.Length; i++)
        {
            string src = Path.Combine(legacyRoot, files[i]);
            string dst = Path.Combine(targetRoot, files[i]);
            if (File.Exists(src) && !File.Exists(dst))
            {
                try { File.Copy(src, dst, overwrite: false); } catch { }
            }
        }
    }

    private static void TryCreateDir(string dir)
    {
        try { Directory.CreateDirectory(dir); } catch { }
    }
}
