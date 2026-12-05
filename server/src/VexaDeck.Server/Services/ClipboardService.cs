using System.Runtime.InteropServices;
using System.Text;

namespace VexaDeck.Server.Services;

internal sealed record ClipboardItem(string Text, long Ts);

/// <summary>
/// Clipboard access through user32 only. The Core must never load WinForms, so
/// this replaces the old NativeWindow/Clipboard implementation with a message-only
/// window and the CF_UNICODETEXT APIs.
/// </summary>
internal sealed class ClipboardService : IDisposable
{
    public event Action<string, long>? ClipboardChanged;

    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int WM_QUIT = 0x0012;
    private const int WM_CLOSE = 0x0010;
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;
    private static readonly uint ExcludeFromMonitorFormat = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint CanIncludeInHistoryFormat = RegisterClipboardFormatW("CanIncludeInClipboardHistory");

    private readonly List<ClipboardItem> _history = [];
    private readonly object _lock = new();
    private string _lastText = "";
    private Thread? _listenerThread;
    private uint _listenerThreadId;
    private IntPtr _listenerWindow;
    private WndProcDelegate? _wndProc;
    private readonly ManualResetEvent _ready = new(false);

    public ClipboardService()
    {
        StartListener();
    }

    private void StartListener()
    {
        _listenerThread = new Thread(() =>
        {
            try
            {
                _listenerThreadId = GetCurrentThreadId();
                _wndProc = WindowProc;
                var instance = GetModuleHandleW(null);
                var windowClass = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                    hInstance = instance,
                    lpszClassName = "VexaDeckClipboardWindow"
                };
                RegisterClassExW(ref windowClass);
                // HWND_MESSAGE = (IntPtr)(-3): message-only window, never visible.
                _listenerWindow = CreateWindowExW(0, windowClass.lpszClassName, "VexaDeck clipboard",
                    0, 0, 0, 0, 0, (IntPtr)(-3), IntPtr.Zero, instance, IntPtr.Zero);
                if (_listenerWindow != IntPtr.Zero)
                {
                    AddClipboardFormatListener(_listenerWindow);
                }
                _ready.Set();

                while (GetMessageW(out var message, IntPtr.Zero, 0, 0))
                {
                    TranslateMessage(ref message);
                    DispatchMessageW(ref message);
                }
            }
            catch
            {
                _ready.Set();
            }
        })
        {
            IsBackground = true,
            Name = "VexaDeck clipboard"
        };
        _listenerThread.SetApartmentState(ApartmentState.STA);
        _listenerThread.Start();
        _ready.WaitOne(2000);
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_CLIPBOARDUPDATE)
        {
            OnClipboardUpdate();
            return IntPtr.Zero;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void OnClipboardUpdate()
    {
        try
        {
            if (!TryReadClipboard(out var text) || string.IsNullOrEmpty(text)) return;

            // Blueprint: max 10 KB per entry
            const int maxBytes = 10 * 1024;
            if (text.Length > maxBytes) text = text[..maxBytes];

            lock (_lock)
            {
                if (text == _lastText) return;
                _lastText = text;

                var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                _history.Insert(0, new ClipboardItem(text, ts));
                if (_history.Count > 10) _history.RemoveAt(_history.Count - 1);

                ClipboardChanged?.Invoke(text, ts);
            }
        }
        catch { }
    }

    public void SetText(string text) => TrySetText(text, suppressHistory: false);

    /// <summary>Writes Unicode text with retries. When suppressed, the change is not added to the history.</summary>
    public bool TrySetText(string text, bool suppressHistory)
    {
        if (text is null) return false;

        const int maxBytes = 10 * 1024;
        if (text.Length > maxBytes) text = text[..maxBytes];

        if (suppressHistory)
        {
            lock (_lock) { _lastText = text; }
        }

        var written = RunSta(() =>
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                if (WriteClipboard(text)) return true;
                Thread.Sleep(20);
            }
            return false;
        });

        if (!written) return false;

        if (!suppressHistory)
        {
            lock (_lock)
            {
                _lastText = text;
                var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (_history.Count == 0 || _history[0].Text != text)
                {
                    _history.Insert(0, new ClipboardItem(text, ts));
                    if (_history.Count > 10) _history.RemoveAt(_history.Count - 1);
                }
            }
        }

        return true;
    }

    /// <summary>Reads text from the clipboard. Returns false when the clipboard has no text.</summary>
    public bool TryGetText(out string? text)
    {
        var value = RunSta(() =>
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                if (TryReadClipboard(out var current)) return current;
                Thread.Sleep(20);
            }
            return null;
        });

        text = value;
        return !string.IsNullOrEmpty(value);
    }

    public IReadOnlyList<ClipboardItem> GetHistory()
    {
        lock (_lock)
        {
            return _history.ToList();
        }
    }

    private static bool TryReadClipboard(out string? text)
    {
        text = null;
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return false;
        if (!OpenClipboard(IntPtr.Zero)) return false;
        try
        {
            // Password managers mark entries with these formats; never forward them.
            if (ExcludeFromMonitorFormat != 0 && IsClipboardFormatAvailable(ExcludeFromMonitorFormat)) return false;
            if (CanIncludeInHistoryFormat != 0 && IsClipboardFormatAvailable(CanIncludeInHistoryFormat))
            {
                var flagHandle = GetClipboardData(CanIncludeInHistoryFormat);
                if (flagHandle != IntPtr.Zero)
                {
                    var flagPointer = GlobalLock(flagHandle);
                    if (flagPointer != IntPtr.Zero)
                    {
                        try
                        {
                            if (Marshal.ReadInt32(flagPointer) == 0) return false;
                        }
                        finally { GlobalUnlock(flagHandle); }
                    }
                }
            }

            var handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == IntPtr.Zero) return false;
            var pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero) return false;
            try
            {
                text = Marshal.PtrToStringUni(pointer);
                return text is not null;
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static bool WriteClipboard(string text)
    {
        if (!OpenClipboard(IntPtr.Zero)) return false;
        try
        {
            if (!EmptyClipboard()) return false;
            var bytes = Encoding.Unicode.GetBytes(text + "\0");
            var handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes.Length);
            if (handle == IntPtr.Zero) return false;
            var pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                GlobalFree(handle);
                return false;
            }
            try
            {
                Marshal.Copy(bytes, 0, pointer, bytes.Length);
            }
            finally
            {
                GlobalUnlock(handle);
            }
            if (SetClipboardData(CF_UNICODETEXT, handle) == IntPtr.Zero)
            {
                GlobalFree(handle);
                return false;
            }
            // Ownership moved to the clipboard; do not free the handle.
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static T RunSta<T>(Func<T> action, T fallback = default!)
    {
        T result = fallback;
        var thread = new Thread(() =>
        {
            try { result = action(); } catch { }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join(1500);
        return result;
    }

    public void Dispose()
    {
        try
        {
            if (_listenerWindow != IntPtr.Zero)
            {
                RemoveClipboardFormatListener(_listenerWindow);
                DestroyWindow(_listenerWindow);
                _listenerWindow = IntPtr.Zero;
            }
            if (_listenerThreadId != 0)
            {
                PostThreadMessageW(_listenerThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
        }
        catch { }
        _ready.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormatW(string format);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr newOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetMessageW(out MSG message, IntPtr hWnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG message);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessageW(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);
}
