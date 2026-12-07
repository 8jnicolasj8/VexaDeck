using System.Diagnostics;
using VexaDeck.Server.Hosting;
using VexaDeck.Server.Services;
using VexaDeck.Server.Studio;
using VexaDeck.Server.Tray;

namespace VexaDeck.Server;

/// <summary>
/// One executable, two modes:
///   VexaDeck.exe             Core + tray (opens Studio on first run)
///   VexaDeck.exe --background Core only
///   VexaDeck.exe --studio     Studio window (WinForms + WebView2), exits on close
/// The Core branch must not touch WinForms or WebView2 types.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Protocol v2 vectors: used by CI and by both sides of the wire protocol.
        var verifyIndex = Array.IndexOf(args, "--verify-v2");
        if (verifyIndex >= 0)
        {
            var path = args.Length > verifyIndex + 1 ? args[verifyIndex + 1] : "docs/protocol-v2-vectors.json";
            Environment.ExitCode = ProtocolSelfTest.Run(path);
            return;
        }

        var verifyV3Index = Array.IndexOf(args, "--verify-v3");
        if (verifyV3Index >= 0)
        {
            var path = args.Length > verifyV3Index + 1 ? args[verifyV3Index + 1] : "protocol/v3.vectors.json";
            Environment.ExitCode = ProtocolV3SelfTest.Run(path);
            return;
        }

        var dataDir = DataDirectory.Resolve(args);
        Directory.CreateDirectory(dataDir);
        ContextTrace.Init(dataDir, args.Contains("--trace-context", StringComparer.OrdinalIgnoreCase));

        if (args.Contains("--studio", StringComparer.OrdinalIgnoreCase))
        {
            StudioLauncher.Run(dataDir, args);
            return;
        }

        // A second Core instance just asks the running one to show Studio.
        try
        {
            using var response = LocalServer.TryShowExistingWindowAsync().GetAwaiter().GetResult();
            if (response is not null) return;
        }
        catch { }

        using var server = new LocalServer(dataDir);
        server.StartAsync().GetAwaiter().GetResult();

        var isBackground = args.Contains("--background", StringComparer.OrdinalIgnoreCase);
        if (!isBackground) StudioLauncher.Open();

        using var tray = new NativeTray(
            openStudio: StudioLauncher.Open,
            openPairing: StudioLauncher.Open,
            openDataFolder: () => OpenDataFolder(dataDir),
            exit: () => { });
        tray.Run();

        try
        {
            server.StopAsync().GetAwaiter().GetResult();
        }
        catch { }
    }

    private static void OpenDataFolder(string dataDir)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dataDir}\"") { UseShellExecute = true });
        }
        catch { }
    }
}
