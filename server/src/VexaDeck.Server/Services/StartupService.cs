using System.Diagnostics;
using Microsoft.Win32;

namespace VexaDeck.Server.Services;

/// <summary>
/// "Start with Windows" without UAC: a per-user Run key that launches the Core
/// in the background at logon. It works for the installed build and for the
/// portable folder, because it always points at the running executable.
/// </summary>
internal static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "VexaDeck";

    public static string ExecutablePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return path;

            // A single-file publish reports the host, but a framework-dependent
            // run reports dotnet.exe: fall back to the managed entry assembly.
            var assembly = System.Reflection.Assembly.GetEntryAssembly()?.Location;
            if (!string.IsNullOrWhiteSpace(assembly))
            {
                var exe = Path.ChangeExtension(assembly, ".exe");
                if (File.Exists(exe)) return exe;
            }
            return Process.GetCurrentProcess().MainModule?.FileName ?? "";
        }
    }

    public static string Command => $"\"{ExecutablePath}\" --background";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            var value = key?.GetValue(ValueName) as string;
            if (string.IsNullOrWhiteSpace(value)) return false;
            // Pointing at an older location (e.g. a moved portable folder) counts
            // as disabled so the next enable rewrites the right path.
            return string.Equals(value.Trim(), Command, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (key is null) return false;
            if (enabled)
            {
                key.SetValue(ValueName, Command, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return IsEnabled() == enabled;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"No se pudo cambiar el inicio automático: {ex.Message}");
            return false;
        }
    }
}
