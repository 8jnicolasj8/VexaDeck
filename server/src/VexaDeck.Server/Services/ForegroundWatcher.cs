using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace VexaDeck.Server.Services;

/// <summary>A real foreground switch, with the correlation id that follows it through E2–E4.</summary>
internal sealed record ForegroundInfo(string Process, string FullPath, string Title, string WindowClass, string Corr = "");

internal sealed record ForegroundWatcherStats(
    bool HookInstalled,
    long Events,
    DateTimeOffset? LastEventAt,
    bool PollFallback,
    string? LastError);

/// <summary>
/// Watches the active window with two independent paths:
///   E1a SetWinEventHook on its OWN thread with a message loop. With
///       WINEVENT_OUTOFCONTEXT Windows only delivers events to a thread that
///       pumps messages, so installing the hook on a thread without one
///       silently receives nothing (J1).
///   E1b a 500 ms poll of GetForegroundWindow as a safety net (J3).
/// The delegate is also rooted statically so the GC cannot collect it (J2),
/// and access errors are kept for the trace (J5).
/// </summary>
internal sealed class ForegroundWatcher : IDisposable
{
    public event Action<ForegroundInfo>? ForegroundChanged;

    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint WM_QUIT = 0x0012;
    private const long PollIntervalMs = 500;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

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

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, [Out] StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>J2: the GC must never collect the delegate behind a native hook.</summary>
    private static WinEventDelegate? _rootedHookProc;

    private readonly WinEventDelegate _hookProc;
    private readonly Thread _pump;
    private readonly System.Threading.Timer _pollTimer;
    private readonly ManualResetEventSlim _pumpReady = new(false);
    private readonly object _lock = new();

    private IntPtr _hook = IntPtr.Zero;
    private uint _pumpThreadId;
    private long _events;
    private long _lastEventTicks;
    private volatile bool _disposed;
    private volatile bool _pollFallback;
    private string? _lastError;

    private string _lastProcessName = "";
    private string _pendingProcessName = "";
    private string _pendingFullPath = "";
    private string _pendingTitle = "";
    private string _pendingClass = "";
    private string _pendingCorr = "";
    private bool _pendingFromPoll;
    private readonly System.Threading.Timer _debounceTimer;

    public ForegroundWatcher()
    {
        _hookProc = OnWinEvent;
        _rootedHookProc = _hookProc;
        _debounceTimer = new System.Threading.Timer(OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
        _pollTimer = new System.Threading.Timer(OnPoll, null, PollIntervalMs, PollIntervalMs);

        // J1: the hook lives on a thread with a message pump of its own.
        _pump = new Thread(PumpMessages)
        {
            IsBackground = true,
            Name = "VexaDeck.ForegroundHook"
        };
        _pump.Start();
        _pumpReady.Wait(1000);

        // Check initial active window.
        CheckForegroundWindow("startup");
    }

    public ForegroundWatcherStats Stats
    {
        get
        {
            var lastTicks = Interlocked.Read(ref _lastEventTicks);
            return new ForegroundWatcherStats(
                HookInstalled: _hook != IntPtr.Zero,
                Events: Interlocked.Read(ref _events),
                LastEventAt: lastTicks == 0 ? null : DateTimeOffset.Now.AddMilliseconds(-(Environment.TickCount64 - lastTicks)),
                PollFallback: _pollFallback,
                LastError: _lastError);
        }
    }

    private void PumpMessages()
    {
        try
        {
            _pumpThreadId = GetCurrentThreadId();
            _hook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND,
                EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _hookProc,
                0,
                0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS
            );
            if (_hook == IntPtr.Zero)
            {
                _lastError = $"SetWinEventHook falló (código {Marshal.GetLastWin32Error()}); se usa el sondeo.";
            }
        }
        catch (Exception ex)
        {
            _lastError = $"SetWinEventHook: {ex.Message}";
        }
        finally
        {
            _pumpReady.Set();
        }

        // A hook installed with WINEVENT_OUTOFCONTEXT only delivers callbacks
        // while this thread pumps messages; without this loop it never fires.
        while (!_disposed && GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        if (_hook != IntPtr.Zero)
        {
            try { UnhookWinEvent(_hook); } catch { }
            _hook = IntPtr.Zero;
        }
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (eventType != EVENT_SYSTEM_FOREGROUND) return;
        Interlocked.Increment(ref _events);
        Interlocked.Exchange(ref _lastEventTicks, Environment.TickCount64);
        _pollFallback = false;
        CheckForegroundWindow("hook", hwnd);
    }

    /// <summary>J3: the safety net when the hook is missing or silent.</summary>
    private void OnPoll(object? state)
    {
        if (_disposed) return;
        var last = Interlocked.Read(ref _lastEventTicks);
        var silent = last == 0 || Environment.TickCount64 - last > 5000;
        if (_hook == IntPtr.Zero || silent) _pollFallback = true;
        try { CheckForegroundWindow("poll"); } catch { }
    }

    public void CheckForegroundWindow() => CheckForegroundWindow("manual");

    /// <summary>Test hook: removes the native hook so the polling fallback takes over (J3).</summary>
    internal void DisableHook()
    {
        var hook = _hook;
        if (hook == IntPtr.Zero) return;
        try { UnhookWinEvent(hook); } catch { }
        _hook = IntPtr.Zero;
    }

    private void CheckForegroundWindow(string source, IntPtr knownHwnd = default)
    {
        var hwnd = knownHwnd != IntPtr.Zero ? knownHwnd : GetForegroundWindow();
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

        var fullPath = GetProcessImagePath(pid, out var accessError);
        var processName = Path.GetFileName(fullPath).ToLowerInvariant();

        // UWP special handling: ApplicationFrameHost.exe hosts child UWP windows
        if (processName == "applicationframehost.exe")
        {
            var uwpPid = ResolveUwpChildProcess(hwnd);
            if (uwpPid != 0 && uwpPid != pid)
            {
                var realPath = GetProcessImagePath(uwpPid, out _);
                if (!string.IsNullOrEmpty(realPath))
                {
                    fullPath = realPath;
                    processName = Path.GetFileName(realPath).ToLowerInvariant();
                }
            }
        }

        if (string.IsNullOrEmpty(processName)) return;

        // The poll runs every 500 ms: do not write a trace line (or reset the
        // debounce) while the same app is still in front.
        lock (_lock)
        {
            if (processName == _lastProcessName) return;
        }

        var corr = ContextTrace.NextCorr();
        ContextTrace.Write(corr, "E1 hook.event",
            $"hwnd=0x{hwnd.ToInt64():X} class={windowClass} pid={pid} exe={processName} source={source} access={(accessError ?? "ok")}");

        lock (_lock)
        {
            _pendingProcessName = processName;
            _pendingFullPath = fullPath;
            _pendingTitle = windowTitle;
            _pendingClass = windowClass;
            _pendingCorr = corr;
            _pendingFromPoll = source == "poll";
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
        bool fromPoll;
        string corr;
        lock (_lock)
        {
            process = _pendingProcessName;
            path = _pendingFullPath;
            title = _pendingTitle;
            windowClass = _pendingClass;
            corr = _pendingCorr;
            fromPoll = _pendingFromPoll;
            if (string.IsNullOrEmpty(process) || process == _lastProcessName) return;
            _lastProcessName = process;
        }

        // The corr was allocated when the window was seen, so E1 and E2 share it.
        ContextTrace.Write(corr, "E1 normalized", $"process={process} source={(fromPoll ? "poll" : "hook")}");
        ForegroundChanged?.Invoke(new ForegroundInfo(process, path, title, windowClass, corr));
    }

    private uint ResolveUwpChildProcess(IntPtr parentHwnd)
    {
        uint childPid = 0;
        EnumChildWindows(parentHwnd, (childHwnd, lParam) =>
        {
            GetWindowThreadProcessId(childHwnd, out var pid);
            if (pid != 0)
            {
                var name = Path.GetFileName(GetProcessImagePath(pid, out _)).ToLowerInvariant();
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

    private string GetProcessImagePath(uint pid, out string? error)
    {
        error = null;
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
        {
            var code = Marshal.GetLastWin32Error();
            try
            {
                using var p = Process.GetProcessById((int)pid);
                var fallback = p.MainModule?.FileName ?? p.ProcessName + ".exe";
                if (!string.IsNullOrEmpty(fallback)) error = $"OpenProcess({pid})={code}, ruta por MainModule";
                return fallback;
            }
            catch (Exception ex)
            {
                // J5: elevated or protected processes deny the query; keep the
                // reason so the trace can show why a context was not detected.
                error = $"OpenProcess({pid})={code}: {ex.GetType().Name}";
                _lastError = error;
                ContextTrace.Write("", "E1 access.denied", $"pid={pid} {error}");
                return "";
            }
        }

        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            if (QueryFullProcessImageName(handle, 0, sb, ref size)) return sb.ToString();
            error = $"QueryFullProcessImageName({pid})={Marshal.GetLastWin32Error()}";
            _lastError = error;
            ContextTrace.Write("", "E1 access.denied", error);
            return "";
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceTimer.Dispose();
        _pollTimer.Dispose();

        try
        {
            if (_pumpThreadId != 0) PostThreadMessage(_pumpThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
        try { _pump.Join(1000); } catch { }

        if (_hook != IntPtr.Zero)
        {
            try { UnhookWinEvent(_hook); } catch { }
            _hook = IntPtr.Zero;
        }
        if (ReferenceEquals(_rootedHookProc, _hookProc)) _rootedHookProc = null;
        _pumpReady.Dispose();
    }
}
