using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace PinPure;

public partial class ArtworkFeed
{
    private sealed class PenContact(Point start, int index, double offset, StylusDevice? device)
    {
        internal readonly Point Start = start;
        internal readonly int Index = index;
        internal readonly StylusDevice? Device = device;
        internal double Offset = offset;
        internal double LastY = start.Y;
        internal bool Scrolling;
        internal bool RequestedPage;
    }

    private PenContact? penContact;
    private enum PenAction { Wait, Scroll, Export }
    private const uint TouchInput = 4, PenInput = 8;
    private readonly DispatcherTimer penHold = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool PenDown => penContact?.Device is { } tip ? !tip.InAir : Mouse.LeftButton == MouseButtonState.Pressed;

    // Some tablet drivers deliver promoted mouse messages without a WPF StylusDevice.
    [StructLayout(LayoutKind.Sequential)]
    private struct InputSource { public uint DeviceType, Origin; }

    [DllImport("user32.dll")]
    private static extern bool GetCurrentInputMessageSource(out InputSource source);

    private void ConfigurePen()
    {
        Scroller.PreviewStylusDown += (_, e) =>
        {
            var device = e.StylusDevice;
            if (device.Inverted || device.StylusButtons.Cast<StylusButton>().Any(b =>
                b.Guid == StylusPointProperties.BarrelButton.Id && b.StylusButtonState == StylusButtonState.Down)) return;
            StartPen(e.GetPosition(this), device);
            // Keep mouse promotion available for WPF's native file/link drag loop.
            if (penContact != null) device.Capture(Scroller);
        };
        Scroller.PreviewStylusMove += (_, e) =>
        {
            if (penContact?.Device == e.StylusDevice && !e.InAir) MovePen(e.GetPosition(this));
        };
        Scroller.PreviewStylusUp += (_, e) =>
        {
            if (penContact?.Device == e.StylusDevice) FinishPen();
        };
        Scroller.LostStylusCapture += (_, e) =>
        {
            if (penContact?.Device == e.StylusDevice && !Scroller.IsStylusCaptured) EndGesture();
        };
        Scroller.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (penContact == null && (e.StylusDevice != null ||
                (GetCurrentInputMessageSource(out var source) && source.DeviceType is TouchInput or PenInput)))
            {
                StartPen(e.GetPosition(this), null);
                if (penContact != null) Scroller.CaptureMouse();
            }
            if (penContact != null) e.Handled = true;
        };
        Scroller.PreviewMouseMove += (_, e) =>
        {
            if (penContact is { Device: null } && e.LeftButton == MouseButtonState.Pressed)
                MovePen(e.GetPosition(this));
        };
        Scroller.LostMouseCapture += (_, _) =>
        {
            if (penContact is { Device: null } && !Scroller.IsMouseCaptured) EndGesture();
        };
        penHold.Tick += (_, _) =>
        {
            penHold.Stop();
            if (penContact is { Scrolling: false, Index: >= 0 } contact && PenDown && gesture == null)
                BeginGesture(contact.Index, contact.Start);
        };
    }

    private void StartPen(Point start, StylusDevice? device)
    {
        if (activeRun == null || gesture?.Started == true) return;
        EndGesture();
        var point = TranslatePoint(start, Cards);
        int index = visibleTiles.Keys.FirstOrDefault(i => positions[i].Contains(point), -1);
        penContact = new(start, index, Scroller.VerticalOffset, device);
        if (index >= 0 && items[index].Video == null) penHold.Start();
    }

    private static PenAction ChoosePenAction(Vector delta, bool image, bool held)
    {
        if (Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) < 8) return PenAction.Wait;
        return image && (held || Math.Abs(delta.X) > Math.Abs(delta.Y))
            ? PenAction.Export : PenAction.Scroll;
    }

    private void MovePen(Point point)
    {
        if (penContact is not { } contact || gesture?.Started == true) return;
        if (!contact.Scrolling)
        {
            bool image = contact.Index >= 0 && items[contact.Index].Video == null;
            var action = ChoosePenAction(point - contact.Start, image, gesture != null);
            if (action == PenAction.Wait) return;
            penHold.Stop();
            // Lock the direction once. A deliberate hold allows vertical exports too.
            if (action == PenAction.Export)
            {
                if (gesture == null) BeginGesture(contact.Index, contact.Start);
                _ = ContinueGesture(contact.Index, point, pen: true);
                return;
            }
            contact.Scrolling = true;
        }
        double distance = contact.LastY - point.Y;
        contact.LastY = point.Y;
        contact.Offset = Math.Clamp(contact.Offset + distance, 0, Scroller.ScrollableHeight);
        Scroller.ScrollToVerticalOffset(contact.Offset);
        if (!contact.RequestedPage && distance > 0 && contact.Offset >= Scroller.ScrollableHeight - 1)
        {
            contact.RequestedPage = true;
            ScrollForward();
        }
    }

    private void FinishPen()
    {
        var tap = penContact is { Scrolling: false, Index: >= 0 } contact ? items[contact.Index] : null;
        EndGesture();
        if (tap?.Video != null) _ = PlayVideo(tap);
    }

    private void ReleasePen()
    {
        if (penContact is not { } contact) return;
        penContact = null;
        penHold.Stop();
        if (contact.Device?.Captured == Scroller) contact.Device.Capture(null);
        if (Scroller.IsMouseCaptured) Scroller.ReleaseMouseCapture();
    }
}
