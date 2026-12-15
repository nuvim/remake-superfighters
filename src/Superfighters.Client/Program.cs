using Superfighters.Client;
using Superfighters.Client.App;
using Superfighters.Client.Rendering;
using Superfighters.Client.Studio;

ClientConsoleHelper.AttachIfCliMode(args);

if (args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase)))
    return SmokeTestRunner.Run();

if (args.Any(a => a.Equals("--visual-audit", StringComparison.OrdinalIgnoreCase)))
    return SmokeTestRunner.RunVisualAudit();

var paths = ContentPaths.Discover();
var content = ContentPaths.LoadRegistry(paths);

if (args.Any(a => a.Equals("--export-sprites", StringComparison.OrdinalIgnoreCase)))
{
    string outDir = Path.Combine(paths.UserDataDir, "sprite_kit");
    string format = "png";
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (args[i].Equals("--out", StringComparison.OrdinalIgnoreCase))
            outDir = Path.GetFullPath(args[i + 1]);
        else if (args[i].Equals("--format", StringComparison.OrdinalIgnoreCase))
            format = args[i + 1].Trim().ToLowerInvariant();
    }
    return format == "svg"
        ? SpriteKitExporter.ExportSvgPoses(content, outDir)
        : SpriteKitExporter.Export(content, outDir);
}

if (args.Any(a => a.Equals("--studio", StringComparison.OrdinalIgnoreCase)))
{
    int studioPort = 5179;
    bool openBrowser = !args.Any(a => a.Equals("--no-browser", StringComparison.OrdinalIgnoreCase));
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (args[i].Equals("--port", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out int sp))
            studioPort = Math.Clamp(sp, 1024, 65535);
    }
    return CharacterStudioServer.RunStandalone(paths, content, studioPort, openBrowser);
}

var cliOptions = SessionCliOptions.Parse(args);
using var host = new GameHost(paths, content, cliOptions);
return host.Run();
