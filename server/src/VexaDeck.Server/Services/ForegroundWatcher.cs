using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace VexaDeck.Server.Services;

internal sealed record ForegroundInfo(string Process, string FullPath, string Title, string WindowClass);

internal sealed class ForegroundWatcher : IDisposable
{
    public event Action<ForegroundInfo>? ForegroundChanged;

    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, [Out] StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private readonly WinEventDelegate _hookProc;
    private readonly IntPtr _hook;
    private readonly System.Threading.Timer _debounceTimer;
    private string _lastProcessName = "";
    private string _pendingProcessName = "";
    private string _pendingFullPath = "";
    private string _pendingTitle = "";
    private string _pendingClass = "";
    private readonly object _lock = new();

    public ForegroundWatcher()
    {
        _hookProc = OnWinEvent;
        _debounceTimer = new System.Threading.Timer(OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);

        _hook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND,
            EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _hookProc,
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS
        );

        // Check initial active window
        CheckForegroundWindow();
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (eventType == EVENT_SYSTEM_FOREGROUND)
        {
            CheckForegroundWindow();
        }
    }

    public void CheckForegroundWindow()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return;

        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return;

        // The window caption tells the phone what the app is showing (song,
        // document, game level), which the process name alone cannot.
        var title = new StringBuilder(512);
        var titleLength = GetWindowText(hwnd, title, title.Capacity);
        var windowTitle = titleLength > 0 ? title.ToString().Trim() : "";

        // The window class tells the shell's own transient windows (taskbar,
        // Alt-Tab, Start) apart from a real app switch.
        var className = new StringBuilder(256);
        var windowClass = GetClassName(hwnd, className, className.Capacity) > 0 ? className.ToString() : "";

        var fullPath = GetProcessImagePath(pid);
        var processName = Path.GetFileName(fullPath).ToLowerInvariant();

        // UWP special handling: ApplicationFrameHost.exe hosts child UWP windows
        if (processName == "applicationframehost.exe")
        {
            var uwpPid = ResolveUwpChildProcess(hwnd);
            if (uwpPid != 0 && uwpPid != pid)
            {
                var realPath = GetProcessImagePath(uwpPid);
                if (!string.IsNullOrEmpty(realPath))
                {
                    fullPath = realPath;
                    processName = Path.GetFileName(realPath).ToLowerInvariant();
                }
            }
        }

        if (string.IsNullOrEmpty(processName)) return;

        lock (_lock)
        {
            _pendingProcessName = processName;
            _pendingFullPath = fullPath;
            _pendingTitle = windowTitle;
            _pendingClass = windowClass;
            // 150 ms debounce
            _debounceTimer.Change(150, Timeout.Infinite);
        }
    }

    private void OnDebounceElapsed(object? state)
    {
        string process;
        string path;
        string title;
        string windowClass;
        lock (_lock)
        {
            process = _pendingProcessName;
            path = _pendingFullPath;
            title = _pendingTitle;
            windowClass = _pendingClass;
            if (string.IsNullOrEmpty(process) || process == _lastProcessName) return;
            _lastProcessName = process;
        }

        ForegroundChanged?.Invoke(new ForegroundInfo(process, path, title, windowClass));
    }

    private static uint ResolveUwpChildProcess(IntPtr parentHwnd)
    {
        uint childPid = 0;
        EnumChildWindows(parentHwnd, (childHwnd, lParam) =>
        {
            GetWindowThreadProcessId(childHwnd, out var pid);
            if (pid != 0)
            {
                var name = Path.GetFileName(GetProcessImagePath(pid)).ToLowerInvariant();
                if (name != "applicationframehost.exe" && !string.IsNullOrEmpty(name))
                {
                    childPid = pid;
                    return false; // Stop enumeration
                }
            }
            return true;
        }, IntPtr.Zero);

        return childPid;
    }

    private static string GetProcessImagePath(uint pid)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
        {
            try
            {
                using var p = Process.GetProcessById((int)pid);
                return p.MainModule?.FileName ?? p.ProcessName + ".exe";
            }
            catch
            {
                return "";
            }
        }

        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            if (QueryFullProcessImageName(handle, 0, sb, ref size))
            {
                return sb.ToString();
            }
            return "";
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public void Dispose()
    {
        _debounceTimer.Dispose();
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
        }
    }
}
