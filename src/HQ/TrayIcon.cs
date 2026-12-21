using System.Runtime.InteropServices;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using WinRT.Interop;

namespace HQ;

// Explorer owns the icon. Keep its callback and menu on the window's dispatcher.
internal sealed class TrayIcon : IDisposable
{
    const uint Message = 0x8000 + 0x48, Select = 0x400, KeySelect = 0x401, ContextMenu = 0x7B;
    const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    const uint ShowCommand = 1, SettingsCommand = 2, ExitCommand = 3;
    const nuint SubclassId = 0x4851;
    readonly Window _window;
    readonly Action _settings;
    readonly nint _hwnd;
    readonly uint _created;
    readonly WindowProc _callback;
    readonly DispatcherQueueTimer _retry;
    IconData _data;
    bool _disposed, _modern;
    public bool Registered { get; private set; }
    public int Registrations { get; private set; }

    public TrayIcon(Window window, Action settings)
    {
        _window = window;
        _settings = settings;
        _hwnd = WindowNative.GetWindowHandle(window);
        _created = RegisterWindowMessageW("TaskbarCreated");
        _callback = Receive;
        _retry = window.DispatcherQueue.CreateTimer();
        _retry.Interval = TimeSpan.FromSeconds(4);
        _retry.Tick += (_, _) => Register();
        _data = new IconData
        {
            Size = (uint)Marshal.SizeOf<IconData>(), Window = _hwnd, Id = 1,
            Flags = 0x01 | 0x02 | 0x04 | 0x80, Callback = Message, Tip = "HQ",
            Icon = LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "HQ.ico"), 1,
                GetSystemMetrics(49), GetSystemMetrics(50), 0x10), Version = 4
        };
        if (_data.Icon != 0 && SetWindowSubclass(_hwnd, _callback, SubclassId, 0))
            Register();
        else window.AppWindow.IsShownInSwitchers = true;
    }

    void Register()
    {
        if (_disposed) return;
        Registered = Shell_NotifyIconW(Add, ref _data) || Shell_NotifyIconW(Modify, ref _data);
        if (!Registered)
        {
            _window.AppWindow.IsShownInSwitchers = true;
            if (!_retry.IsRunning) _retry.Start();
            return;
        }
        _retry.Stop();
        _modern = Shell_NotifyIconW(SetVersion, ref _data);
        _window.AppWindow.IsShownInSwitchers = false;
        Registrations++;
    }

    nint Receive(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint context)
    {
        if (!_disposed && _created != 0 && msg == _created)
        {
            Register();
        }
        if (msg == Message && !_disposed)
        {
            uint code = (uint)lp & 0xffff;
            if (code is Select or KeySelect || (!_modern && code == 0x202))
                Dispatch(ShowCommand);
            else if (code == ContextMenu || (!_modern && code == 0x205))
                Popup();
            return 0;
        }
        return DefSubclassProc(hwnd, msg, wp, lp);
    }

    nint MakeMenu()
    {
        nint menu = CreatePopupMenu();
        if (menu == 0) return 0;
        AppendMenuW(menu, 0, ShowCommand, "Show HQ");
        AppendMenuW(menu, 0, SettingsCommand, "Settings");
        AppendMenuW(menu, 0x800, 0, null);
        AppendMenuW(menu, 0, ExitCommand, "Exit HQ");
        return menu;
    }

    void Popup()
    {
        var menu = MakeMenu();
        if (menu == 0) return;
        try
        {
            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            uint action = TrackPopupMenuEx(menu, 0x100 | 0x02 | 0x20, pt.X, pt.Y, _hwnd, 0);
            PostMessageW(_hwnd, 0, 0, 0);
            if (action != 0) Dispatch(action);
        }
        finally { DestroyMenu(menu); }
    }

    void Dispatch(uint command) => _window.DispatcherQueue.TryEnqueue(() =>
    {
        if (_disposed) return;
        if (command == ExitCommand) { _window.Close(); return; }
        if (IsIconic(_hwnd)) ShowWindow(_hwnd, 9);
        _window.AppWindow.Show();
        _window.Activate();
        SetForegroundWindow(_hwnd);
        if (command == SettingsCommand) _settings();
    });

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _retry.Stop();
        if (Registered) Shell_NotifyIconW(Delete, ref _data);
        Registered = false;
        RemoveWindowSubclass(_hwnd, _callback, SubclassId);
        if (_data.Icon != 0) DestroyIcon(_data.Icon);
    }

    // The hosted test sends the Explorer restart message to HQ alone.
    internal void TestRestart()
    {
        if (!App.Testing) throw new InvalidOperationException();
        if (Registered) Shell_NotifyIconW(Delete, ref _data);
        PostMessageW(_hwnd, _created, 0, 0);
    }

    internal void TestMenu(int index)
    {
        if (!App.Testing) throw new InvalidOperationException();
        var menu = MakeMenu();
        try
        {
            uint entry = GetMenuItemID(menu, index);
            if (entry is not (ShowCommand or SettingsCommand or ExitCommand)) throw new Exception("Tray menu item");
            Dispatch(entry);
        }
        finally { DestroyMenu(menu); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint Balloon;
    }

    [StructLayout(LayoutKind.Sequential)] struct Position { public int X, Y; }
    delegate nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint context);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern bool Shell_NotifyIconW(uint operation, ref IconData data);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint h, WindowProc callback, nuint id, nuint context);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint h, WindowProc callback, nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint h, uint msg, nuint wp, nint lp);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern nint LoadImageW(nint instance, string file, uint type, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Position pt);
    [DllImport("user32.dll")] static extern bool PostMessageW(nint h, uint msg, nuint wp, nint lp);
    [DllImport("user32.dll")] static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint h, int n);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern uint GetMenuItemID(nint menu, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? caption);
    [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(nint menu, uint options, int x, int y, nint owner, nint args);
}
