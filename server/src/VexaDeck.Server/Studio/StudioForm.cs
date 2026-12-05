using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using VexaDeck.Server.Window;

namespace VexaDeck.Server.Studio;

/// <summary>
/// Studio is a separate process (`VexaDeck.exe --studio`). It only talks to the
/// Core over loopback; closing the window terminates this process and leaves the
/// Core and its tray icon running.
/// </summary>
internal sealed class StudioForm : Form
{
    private const string StudioUrl = "http://127.0.0.1:47802/studio/";
    private readonly WebView2 _browser;
    private readonly string _dataDir;
    private readonly bool _devTools;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public StudioForm(string dataDir, bool devTools)
    {
        _dataDir = dataDir;
        _devTools = devTools;
        Text = "VexaDeck Studio";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1180, 760);
        MinimumSize = new Size(1000, 660);
        BackColor = Color.FromArgb(11, 12, 15);
        Icon = AppIconHelper.GetAppIcon();
        RestoreSavedBounds();

        _browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(11, 12, 15) };
        Controls.Add(_browser);
        Load += async (_, _) => await InitializeBrowserAsync();
        FormClosing += (_, _) => SaveBounds();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            var enabled = 1;
            DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
        }
        catch { }
    }

    private async Task InitializeBrowserAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_dataDir, "webview2"));
            await _browser.EnsureCoreWebView2Async(env);
            var core = _browser.CoreWebView2;
            core.Settings.AreDevToolsEnabled = _devTools;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsZoomControlEnabled = true;
            core.NavigationStarting += (_, args) =>
            {
                if (args.Uri.StartsWith("http://127.0.0.1:47802/", StringComparison.OrdinalIgnoreCase) ||
                    args.Uri.StartsWith("https://127.0.0.1:47802/", StringComparison.OrdinalIgnoreCase) ||
                    args.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
                    args.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                args.Cancel = true;
                OpenExternal(args.Uri);
            };
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                OpenExternal(args.Uri);
            };
            core.Navigate(StudioUrl);
        }
        catch (Exception ex)
        {
            var message = $"No se pudo iniciar la vista integrada de Studio.\n\n{ex.Message}\n\n" +
                          "Se abrirá en el navegador predeterminado.";
            MessageBox.Show(this, message, "VexaDeck Studio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            OpenExternal(StudioUrl);
            Close();
        }
    }

    private static void OpenExternal(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private void RestoreSavedBounds()
    {
        try
        {
            var path = Path.Combine(_dataDir, "studio-window.json");
            if (!File.Exists(path)) return;
            var bounds = JsonSerializer.Deserialize<WindowBounds>(File.ReadAllText(path));
            if (bounds is null) return;
            var screen = Screen.FromPoint(new Point(bounds.X, bounds.Y)).WorkingArea;
            if (bounds.Width < MinimumSize.Width || bounds.Height < MinimumSize.Height) return;
            if (!screen.IntersectsWith(new Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height))) return;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
        catch { }
    }

    private void SaveBounds()
    {
        try
        {
            if (WindowState != FormWindowState.Normal) return;
            var path = Path.Combine(_dataDir, "studio-window.json");
            var bounds = new WindowBounds(Left, Top, Width, Height);
            File.WriteAllText(path, JsonSerializer.Serialize(bounds));
        }
        catch { }
    }

    private sealed record WindowBounds(int X, int Y, int Width, int Height);
}

internal static class StudioLauncher
{
    private const string HealthUrl = "http://127.0.0.1:47802/api/health";
    private const string StudioTitle = "VexaDeck Studio";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int SW_RESTORE = 9;

    public static void Open()
    {
        try
        {
            var process = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(process)) return;
            var arguments = "--studio";
            if (process.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                arguments = $"\"{typeof(StudioLauncher).Assembly.Location}\" --studio";
            }
            Process.Start(new ProcessStartInfo(process, arguments) { UseShellExecute = false });
        }
        catch { }
    }

    public static void Run(string dataDir, string[] args)
    {
        // Studio is single-instance: a second launch focuses the open window.
        using var mutex = new Mutex(true, @"Local\VexaDeck.Studio", out var isFirst);
        if (!isFirst)
        {
            FocusExisting();
            return;
        }

        var devTools = args.Contains("--dev", StringComparer.OrdinalIgnoreCase);
        EnsureCoreAsync().GetAwaiter().GetResult();
        ApplicationConfiguration.Initialize();
        Application.Run(new StudioForm(dataDir, devTools));
    }

    private static void FocusExisting()
    {
        try
        {
            var handle = FindWindowW(null, StudioTitle);
            if (handle == IntPtr.Zero) return;
            ShowWindow(handle, SW_RESTORE);
            SetForegroundWindow(handle);
        }
        catch { }
    }

    private static async Task EnsureCoreAsync()
    {
        if (await IsCoreRunningAsync()) return;
        try
        {
            var process = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(process)) return;
            var arguments = "--core --background";
            if (process.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                arguments = $"\"{typeof(StudioLauncher).Assembly.Location}\" --core --background";
            }
            Process.Start(new ProcessStartInfo(process, arguments) { UseShellExecute = false });
        }
        catch { return; }

        for (var attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(200);
            if (await IsCoreRunningAsync()) return;
        }
    }

    private static async Task<bool> IsCoreRunningAsync()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(400) };
            using var response = await client.GetAsync(HealthUrl);
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }
}
