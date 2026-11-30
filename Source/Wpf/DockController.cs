using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Rect = PinPure.PureRefDock.Rect;

namespace PinPure;

internal enum Side { Right, Down, Left, Up }

internal sealed class DockController(Window panel, Window controls, Action<Side?, bool> updateUi, int? testPid = null) : IDisposable
{
    internal readonly record struct Target(int Id, nint Handle);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private PureRefDock.LocationWatcher? watcher;
    private Target? target;
    private DateTime? missingSince;
    private DateTime nextSearch;
    private bool attached;
    private bool disposed;
    private Side preferred;
    private (int, int, int, int)? panelPosition, controlPosition;
    private nint PanelHandle => new WindowInteropHelper(panel).Handle;
    private nint ControlsHandle => new WindowInteropHelper(controls).Handle;
    public Side? ActualSide { get; private set; }
    public Side[] Available { get; private set; } = [];
    public bool Collapsed { get; set; } = true;
    public double PanelWidth { get; set; } = 312;
    public double PanelHeight { get; set; } = 260;
    public double? SideHeight { get; set; }
    public double? HorizontalWidth { get; set; }

    public static Target? FindTarget(string? path = null)
    {
        Target? match = null;
        foreach (var process in Process.GetProcessesByName("PureRef"))
        {
            using (process)
            {
                try
                {
                    if (match is { } previous && process.Id <= previous.Id) continue;
                    if (path != null && !string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) continue;
                    var handle = PureRefDock.Find((uint)process.Id);
                    if (handle != 0) match = new(process.Id, handle);
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        return match;
    }

    public void Start()
    {
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Refresh();
    }

    public void Cycle()
    {
        if (Available.Length < 2) return;
        preferred = Available[(Array.IndexOf(Available, ActualSide ?? preferred) + 1) % Available.Length];
        Refresh();
    }

    public static int Space(Rect bounds, Rect area, Side side) => Math.Max(0, side switch
    {
        Side.Left => Math.Min(area.Right, bounds.Left) - area.Left,
        Side.Right => area.Right - Math.Max(area.Left, bounds.Right),
        Side.Up => Math.Min(area.Bottom, bounds.Top) - area.Top,
        _ => area.Bottom - Math.Max(area.Top, bounds.Bottom)
    });

    public static bool Horizontal(Side side) => side is Side.Up or Side.Down;

    public static (int, int, int, int) MeasurePanel(Rect b, Rect a, Side side, double dpi,
        double width, double height, double? sideHeight, double? horizontalWidth)
    {
        int left = Math.Clamp(b.Left, a.Left, a.Right - 1);
        int top = Math.Clamp(b.Top, a.Top, a.Bottom - 1);
        int w = Horizontal(side) ? (int)(horizontalWidth * dpi ?? Math.Max(180 * dpi, Math.Min(a.Right, b.Right) - left))
            : Math.Min((int)(width * dpi), Space(b, a, side));
        int h = Horizontal(side) ? Math.Min((int)(height * dpi), Space(b, a, side))
            : (int)(sideHeight * dpi ?? Math.Max(120 * dpi, Math.Min(a.Bottom, b.Bottom) - top));
        w = Math.Min(w, a.Right - a.Left);
        h = Math.Min(h, a.Bottom - a.Top);
        if (side == Side.Right) left = b.Right;
        if (side == Side.Left) left = b.Left - w;
        if (side == Side.Down) top = b.Bottom;
        if (side == Side.Up) top = b.Top - h;
        return (Math.Clamp(left, a.Left, a.Right - w), Math.Clamp(top, a.Top, a.Bottom - h), w, h);
    }

    public void Refresh()
    {
        if (disposed) return;
        var now = DateTime.UtcNow;
        if (target is not { } current || !PureRefDock.IsFromProcess(current.Handle, (uint)current.Id) || !PureRefDock.IsWindowVisible(current.Handle))
        {
            watcher?.Dispose();
            watcher = null;
            target = null;
            if (now >= nextSearch)
            {
                nextSearch = now.AddMilliseconds(missingSince.HasValue && now - missingSince.Value > TimeSpan.FromSeconds(5) ? 1000 : 200);
                target = testPid is { } pid
                    ? PureRefDock.Find((uint)pid) is var handle && handle != 0 ? new Target(pid, handle) : null
                    : FindTarget();
                if (target is { } found)
                    watcher = new(found.Handle, (uint)found.Id, Refresh);
            }
        }
        if (target is not { } live)
        {
            HideBoth();
            missingSince ??= now;
            if (now - missingSince.Value >= TimeSpan.FromSeconds(attached ? 1.5 : 15)) panel.Close();
            return;
        }

        attached = true;
        missingSince = null;
        if (PureRefDock.IsIconic(live.Handle)) { HideBoth(); return; }
        if (!PureRefDock.GetWindowRect(live.Handle, out var bounds)) return;
        var area = PureRefDock.WorkArea(live.Handle);
        double dpi = Math.Max(1, PureRefDock.GetDpiForWindow(live.Handle) / 96.0);
        int w = (int)(28 * dpi);
        int h = (int)(controls.Height * dpi);
        var tab = (Math.Max(area.Left, Math.Min(area.Right - w, bounds.Right)),
                   Math.Max(area.Top, Math.Min(area.Bottom - h, bounds.Top)), w, h);
        if (!controls.IsVisible)
        {
            controls.Opacity = 0;
            controls.Show();
            controlPosition = null;
        }
        Position(ControlsHandle, tab, ref controlPosition, resize: false);
        controls.Opacity = 1;

        Available = Enum.GetValues<Side>().Where(side => Space(bounds, area, side) >= (int)((Horizontal(side) ? 120 : 180) * dpi)).ToArray();
        ActualSide = Available.Contains(preferred) ? preferred : Available.Length > 0 ? Available[0] : null;
        var visibleSide = Collapsed ? null : ActualSide;
        updateUi(visibleSide, Available.Length > 0);
        if (visibleSide is not { } direction)
        {
            panel.Hide();
            panelPosition = null;
            FollowTopmost(live.Handle, 0);
            return;
        }

        var position = MeasurePanel(bounds, area, direction, dpi, PanelWidth, PanelHeight, SideHeight, HorizontalWidth);
        Position(PanelHandle, position, ref panelPosition);
        if (!panel.IsVisible) panel.Show();
        FollowTopmost(live.Handle, PanelHandle);
    }

    public (double Width, double Height) PanelSize()
    {
        PureRefDock.GetWindowRect(PanelHandle, out var rect);
        double dpi = Math.Max(1, PureRefDock.GetDpiForWindow(PanelHandle) / 96.0);
        return ((rect.Right - rect.Left) / dpi, (rect.Bottom - rect.Top) / dpi);
    }

    private void HideBoth()
    {
        controls.Hide();
        panel.Hide();
        ActualSide = null;
        Available = [];
        panelPosition = null;
        updateUi(null, false);
    }

    private void FollowTopmost(nint pureRef, nint sidebar)
    {
        const uint NoMoveSizeOrActivation = 0x0013;
        bool topmost = PureRefDock.IsTopmost(pureRef);
        nint band = topmost ? -1 : -2;
        nint strip = ControlsHandle;

        if (sidebar != 0 && PureRefDock.IsTopmost(sidebar) != topmost)
            PureRefDock.SetWindowPos(sidebar, band, 0, 0, 0, 0, NoMoveSizeOrActivation);
        if (PureRefDock.IsTopmost(strip) != topmost)
            PureRefDock.SetWindowPos(strip, band, 0, 0, 0, 0, NoMoveSizeOrActivation);

        // Keep the buttons above the sidebar without raising either over unrelated windows.
        if (sidebar != 0 && !PureRefDock.IsAbove(strip, sidebar))
            PureRefDock.SetWindowPos(sidebar, strip, 0, 0, 0, 0, NoMoveSizeOrActivation);
    }

    private static void Position(nint handle, (int X, int Y, int W, int H) box,
        ref (int, int, int, int)? previous, bool resize = true)
    {
        if (previous == box) return;
        // WPF owns the floating controls size as their button list changes.
        uint flags = resize ? 0x0014u : 0x0015u;
        if (PureRefDock.SetWindowPos(handle, 0, box.X, box.Y, box.W, box.H, flags)) previous = box;
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        watcher?.Dispose();
    }
}
