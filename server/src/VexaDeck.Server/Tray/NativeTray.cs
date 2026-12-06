using System.Runtime.InteropServices;

namespace VexaDeck.Server.Tray;

/// <summary>
/// Minimal Win32 tray icon. The Core must not load System.Windows.Forms or
/// WebView2: this class talks to shell32/user32 directly and keeps the message
/// loop on the main STA thread.
/// </summary>
internal sealed class NativeTray : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAY = WM_APP + 1;
    private const int WM_COMMAND = 0x0111;
    private const int WM_CLOSE = 0x0010;
    private const int WM_DESTROY = 0x0002;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int NIM_ADD = 0;
    private const int NIM_MODIFY = 1;
    private const int NIM_DELETE = 2;
    private const int NIM_SETVERSION = 4;
    private const int NOTIFYICON_VERSION_4 = 4;
    private const int NIF_MESSAGE = 0x1;
    private const int NIF_ICON = 0x2;
    private const int NIF_TIP = 0x4;
    private const int NIF_SHOWTIP = 0x80;
    private const int MF_STRING = 0x0;
    private const int MF_SEPARATOR = 0x800;
    private const int TPM_RETURNCMD = 0x100;
    private const int TPM_RIGHTBUTTON = 0x2;
    private const int IMAGE_ICON = 1;
    private const int LR_LOADFROMFILE = 0x10;
    private const int LR_DEFAULTSIZE = 0x40;

    private const int MenuOpen = 1;
    private const int MenuPair = 2;
    private const int MenuFolder = 3;
    private const int MenuExit = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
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

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(int message, ref NOTIFYICONDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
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
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadImageW(IntPtr instance, string name, int type, int cx, int cy, int flags);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr menu, int flags, int id, string text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr menu, int flags, int x, int y, int reserved, IntPtr hWnd, IntPtr rect);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    // Explorer broadcasts this when the taskbar is (re)created; the icon has to
    // be added again or it disappears until the app restarts.
    private static readonly uint TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");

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

    private readonly WndProcDelegate _wndProc;
    private readonly Action _openStudio;
    private readonly Action _openPairing;
    private readonly Action _openDataFolder;
    private readonly Action _exit;
    private IntPtr _hwnd;
    private IntPtr _icon;
    private bool _iconAdded;
    private NOTIFYICONDATA _data;
    private bool _disposed;

    public NativeTray(Action openStudio, Action openPairing, Action openDataFolder, Action exit)
    {
        _openStudio = openStudio;
        _openPairing = openPairing;
        _openDataFolder = openDataFolder;
        _exit = exit;
        _wndProc = WindowProc;
        CreateWindow();
        AddIcon();
    }

    private void CreateWindow()
    {
        var instance = GetModuleHandleW(null);
        var windowClass = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            lpszClassName = "VexaDeckTrayWindow"
        };
        RegisterClassExW(ref windowClass);
        _hwnd = CreateWindowExW(0, windowClass.lpszClassName, "VexaDeck", 0, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
    }

    private void AddIcon()
    {
        _icon = LoadIconFile();
        _data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP,
            uCallbackMessage = WM_TRAY,
            hIcon = _icon,
            szTip = "VexaDeck — servidor activo",
            szInfo = "",
            szInfoTitle = "",
            uTimeoutOrVersion = 4
        };
        Shell_NotifyIconW(NIM_ADD, ref _data);
        // Version 4 is what modern Windows expects for hover/balloon behaviour;
        // without it the icon can stay invisible in the overflow area.
        _data.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIconW(NIM_SETVERSION, ref _data);
        Shell_NotifyIconW(NIM_MODIFY, ref _data);
        _iconAdded = true;
    }

    private static IntPtr LoadIconFile()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "app.ico");
            if (File.Exists(path))
            {
                var icon = LoadImageW(IntPtr.Zero, path, IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE);
                if (icon != IntPtr.Zero) return icon;
            }
        }
        catch { }
        return LoadIconW(IntPtr.Zero, (IntPtr)32512);
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_TRAY:
            {
                var mouse = lParam.ToInt32();
                if (mouse is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
                {
                    _openStudio();
                    return IntPtr.Zero;
                }
                if (mouse == WM_RBUTTONUP)
                {
                    ShowMenu();
                    return IntPtr.Zero;
                }
                break;
            }
            case WM_COMMAND:
            {
                switch (wParam.ToInt32() & 0xFFFF)
                {
                    case MenuOpen: _openStudio(); break;
                    case MenuPair: _openPairing(); break;
                    case MenuFolder: _openDataFolder(); break;
                    case MenuExit: _exit(); PostQuitMessage(0); break;
                }
                return IntPtr.Zero;
            }
            case WM_CLOSE:
                PostQuitMessage(0);
                return IntPtr.Zero;
            case WM_DESTROY:
                return IntPtr.Zero;
        }
        if (msg == TaskbarCreated)
        {
            _iconAdded = false;
            AddIcon();
            return IntPtr.Zero;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        GetCursorPos(out var point);
        var menu = CreatePopupMenu();
        try
        {
            AppendMenuW(menu, MF_STRING, MenuOpen, "Abrir VexaDeck Studio");
            AppendMenuW(menu, MF_STRING, MenuPair, "Emparejar celular");
            AppendMenuW(menu, MF_STRING, MenuFolder, "Abrir carpeta de datos");
            AppendMenuW(menu, MF_SEPARATOR, 0, "");
            AppendMenuW(menu, MF_STRING, MenuExit, "Salir");
            SetForegroundWindow(_hwnd);
            var command = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, point.X, point.Y, 0, _hwnd, IntPtr.Zero);
            if (command > 0)
            {
                PostMessageW(_hwnd, WM_COMMAND, (IntPtr)command, IntPtr.Zero);
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Run()
    {
        while (GetMessageW(out var message, IntPtr.Zero, 0, 0))
        {
            TranslateMessage(ref message);
            DispatchMessageW(ref message);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_iconAdded) Shell_NotifyIconW(NIM_DELETE, ref _data);
        }
        catch { }
        if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
    }
}
