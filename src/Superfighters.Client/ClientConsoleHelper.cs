using System.Runtime.InteropServices;

namespace Superfighters.Client;

/// <summary>
/// Keeps normal double-click launches completely silent (WinExe subsystem, zero terminal popup)
/// while re-attaching stdout/stderr to the parent console when explicit CLI tools or test flags
/// are passed (--smoke-test, --visual-audit, --export-sprites, --studio, --console, --help).
/// </summary>
internal static partial class ClientConsoleHelper
{
    private const int AttachParentProcess = -1;

    private static readonly string[] ConsoleFlags =
    {
        "--smoke-test",
        "--visual-audit",
        "--export-sprites",
        "--studio",
        "--console",
        "--help",
        "-h"
    };

    public static void AttachIfCliMode(string[] args)
    {
        if (!OperatingSystem.IsWindows() || args.Length == 0)
            return;

        bool wantsConsole = false;
        bool forceAlloc = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.Equals("--console", StringComparison.OrdinalIgnoreCase))
            {
                wantsConsole = true;
                forceAlloc = true;
                break;
            }
            foreach (string flag in ConsoleFlags)
            {
                if (arg.Equals(flag, StringComparison.OrdinalIgnoreCase))
                {
                    wantsConsole = true;
                    break;
                }
            }
        }

        if (!wantsConsole)
            return;

        try
        {
            bool attached = AttachConsole(AttachParentProcess);
            if (!attached && forceAlloc)
                attached = AllocConsole();

            if (attached)
            {
                if (!Console.IsOutputRedirected)
                {
                    var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
                    Console.SetOut(stdout);
                }
                if (!Console.IsErrorRedirected)
                {
                    var stderr = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
                    Console.SetError(stderr);
                }
            }
        }
        catch
        {
            // Never fail startup if console attachment is unavailable (e.g. headless runner)
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllocConsole();
}
