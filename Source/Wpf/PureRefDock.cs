using System;
using System.Runtime.InteropServices;

namespace PinPure;

internal static class PureRefDock {
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo { public int Size; public Rect Bounds, Work; public int Flags; }
    public delegate bool WindowCallback(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongW")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    public static bool IsLeftButtonDown() { return (GetAsyncKeyState(1) & 0x8000) != 0; }
    public static bool IsRightButtonDown() { return (GetAsyncKeyState(2) & 0x8000) != 0; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfo {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, out FileInfo info, uint size, uint flags);

    public static IntPtr GetSmallFileIcon(string path) {
        FileInfo info;
        return SHGetFileInfo(path, 0, out info, (uint)Marshal.SizeOf(typeof(FileInfo)), 0x101) == IntPtr.Zero
            ? IntPtr.Zero : info.Icon;
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point position);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point position, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int size);

    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint window, nint region, bool redraw);

    internal static bool ClipWindow(nint window, int left, int top, int right, int bottom)
    {
        nint region = CreateRectRgn(left, top, right, bottom);
        if (region == 0) return false;
        if (SetWindowRgn(window, region, true) != 0) return true;
        DeleteObject(region);
        return false;
    }

    internal static void ClearWindowClip(nint window)
    {
        if (window != 0) SetWindowRgn(window, 0, true);
    }

    public static IntPtr Find(uint targetPid) {
        IntPtr best = IntPtr.Zero;
        long area = 0;
        EnumWindows((hwnd, data) => {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid != targetPid || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != IntPtr.Zero) return true;
            Rect rect;
            if (!GetWindowRect(hwnd, out rect)) return true;
            long size = (long)(rect.Right - rect.Left) * (rect.Bottom - rect.Top);
            if (size > area) { best = hwnd; area = size; }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    public static bool IsFromProcess(IntPtr hwnd, uint expected) {
        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        return hwnd != IntPtr.Zero && pid == expected;
    }

    public static bool IsTopmost(IntPtr hwnd) {
        return (GetWindowLong(hwnd, -20) & 0x8) != 0;
    }

    public static void SetToolWindow(IntPtr hwnd) {
        const int ToolWindow = 0x80, AppWindow = 0x40000;
        int style = GetWindowLong(hwnd, -20);
        SetWindowLong(hwnd, -20, (style | ToolWindow) & ~AppWindow);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x37);
    }

    public static bool IsToolWindow(IntPtr hwnd) {
        const int ToolWindow = 0x80, AppWindow = 0x40000;
        return (GetWindowLong(hwnd, -20) & (ToolWindow | AppWindow)) == ToolWindow;
    }

    public static bool IsSwitcherWindow(IntPtr hwnd) {
        const int ToolWindow = 0x80, AppWindow = 0x40000;
        return (GetWindowLong(hwnd, -20) & (ToolWindow | AppWindow)) == AppWindow
            && GetWindow(hwnd, 4) == IntPtr.Zero;
    }

    [ComImport, Guid("56FDF342-FD6D-11D0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface TaskbarList {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr window);
        [PreserveSig] int DeleteTab(IntPtr window);
        [PreserveSig] int ActivateTab(IntPtr window);
        [PreserveSig] int SetActiveAlt(IntPtr window);
    }

    public static int RemoveTaskbarButton(IntPtr hwnd) {
        var clsid = new Guid("56FDF344-FD6D-11D0-958A-006097C9A090");
        if (Type.GetTypeFromCLSID(clsid) is not { } type || Activator.CreateInstance(type) is not TaskbarList taskbar) return -1;
        try {
            int result = taskbar.HrInit();
            return result < 0 ? result : taskbar.DeleteTab(hwnd);
        } finally { Marshal.ReleaseComObject(taskbar); }
    }

    public static bool IsAbove(IntPtr upper, IntPtr lower) {
        for (IntPtr hwnd = GetWindow(lower, 3); hwnd != IntPtr.Zero; hwnd = GetWindow(hwnd, 3)) {
            if (hwnd == upper) return true;
        }
        return false;
    }

    public static void SuppressBorder(IntPtr hwnd) {
        uint none = 0xFFFFFFFE;
        DwmSetWindowAttribute(hwnd, 34, ref none, sizeof(uint));
    }

    public static void MakeDragLabelClickThrough(IntPtr hwnd) {
        const int Transparent = 0x20, NoActivate = 0x08000000;
        SetToolWindow(hwnd);
        SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | Transparent | NoActivate);
        SuppressBorder(hwnd);
    }

    public static void MoveDragLabel(IntPtr hwnd) {
        Point cursor;
        Rect bounds;
        if (!GetCursorPos(out cursor) || !GetWindowRect(hwnd, out bounds)) return;
        var monitor = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        if (!GetMonitorInfo(MonitorFromPoint(cursor, 2), ref monitor)) return;
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        int dx = 15, dy = 19;
        int x = cursor.X + dx + width <= monitor.Work.Right ? cursor.X + dx : cursor.X - dx - width;
        int y = cursor.Y + dy + height <= monitor.Work.Bottom ? cursor.Y + dy : cursor.Y - dy - height;
        x = Math.Max(monitor.Work.Left, x);
        y = Math.Max(monitor.Work.Top, y);
        if (x != bounds.Left || y != bounds.Top)
            SetWindowPos(hwnd, new IntPtr(-1), x, y, 0, 0, 0x0011);
    }

    public static Rect WorkArea(IntPtr hwnd) {
        var info = new MonitorInfo();
        info.Size = Marshal.SizeOf(typeof(MonitorInfo));
        GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info);
        return info.Work;
    }

    public static string ClassName(IntPtr hwnd) {
        var name = new System.Text.StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    public sealed class LocationWatcher : IDisposable {
        const uint LocationChange = 0x800B;
        delegate void WinEventProc(IntPtr hook, uint kind, IntPtr hwnd, int objectId, int childId, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc callback, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        readonly IntPtr window;
        readonly Action follow;
        readonly WinEventProc callback;
        IntPtr hook;
        bool busy;

        public LocationWatcher(IntPtr window, uint pid, Action follow) {
            this.window = window;
            this.follow = follow;
            callback = OnLocationChanged;
            hook = SetWinEventHook(LocationChange, LocationChange, IntPtr.Zero, callback, pid, 0, 0);
        }

        public bool Active { get { return hook != IntPtr.Zero; } }

        void OnLocationChanged(IntPtr ignored, uint kind, IntPtr hwnd, int objectId, int childId, uint thread, uint time) {
            if (!Active || busy || hwnd != window || objectId != 0 || childId != 0) return;
            busy = true;
            try { follow(); }
            finally { busy = false; }
        }

        public void Dispose() {
            if (!Active) return;
            UnhookWinEvent(hook);
            hook = IntPtr.Zero;
        }
    }
}
