using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace PinPure;

public partial class PanelWindow : Window, IDisposable
{
    private readonly Window controls;
    private readonly DockController dock;
    private readonly BrowserController browser;
    private readonly PinTransfer transfer;
    private readonly FloatingControls commands;
    private readonly Dictionary<Side, Thumb> grips;
    private readonly DispatcherTimer toggle = new() { Interval = TimeSpan.FromMilliseconds(95) };
    private bool pendingToggle, disposed;
    private Side? displayedSide;
    private bool? hadRoom;
    private string? stagedFile;
    private Point? dragOrigin;
    private (double Width, double Height) corner;

    internal PanelWindow(SettingsStore settings, int? testPid = null)
    {
        InitializeComponent();
        ((DockPanel)Content).Children.Remove(DockControls);
        controls = new Window
        {
            Title = Title, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowActivated = false, ShowInTaskbar = true, Topmost = true,
            Width = 28, Background = Background, Content = DockControls, Left = -32000, Top = -32000
        };
        var buttonStyle = (Style)FindResource(typeof(Button));
        foreach (var button in new[] { Collapse, CloseDock, AppLauncher }) button.Style = buttonStyle;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            PureRefDock.SuppressBorder(handle);
            PureRefDock.SetToolWindow(handle);
        };
        var taskbarMessage = PureRefDock.RegisterWindowMessage("TaskbarButtonCreated");
        controls.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(controls).Handle;
            PureRefDock.SuppressBorder(handle);
            HwndSource.FromHwnd(handle).AddHook((nint _, int message, nint _, nint _, ref bool _) =>
            {
                if (message == taskbarMessage) PureRefDock.RemoveTaskbarButton(handle);
                return 0;
            });
        };
        controls.ContentRendered += (_, _) => PureRefDock.RemoveTaskbarButton(new WindowInteropHelper(controls).Handle);
        controls.Closing += (_, e) => e.Cancel = !disposed;
        Closed += (_, _) => Dispose();

        browser = new(settings.BrowserProfile, testPid.HasValue);
        BrowserHost.Content = browser.View;
        BrowserHost.Visibility = Visibility.Collapsed;
        browser.Notice += (message, retry) =>
        {
            LoadText.Text = message ?? "";
            LoadNotice.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
            RetryPage.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        };
        transfer = new(this, browser, settings.Images, message => Status.Text = message);
        grips = new() { [Side.Right] = RightGrip, [Side.Left] = LeftGrip, [Side.Up] = TopGrip, [Side.Down] = BottomGrip };
        dock = new(this, controls, ApplyDock, testPid);
        commands = new(this, controls, settings, dock, browser);
        foreach (var grip in grips.Values) grip.ContextMenu = commands.Menu;

        toggle.Tick += (_, _) =>
        {
            toggle.Stop();
            if (!pendingToggle) return;
            pendingToggle = false;
            if (dock.Available.Length == 0) return;
            dock.Collapsed = !dock.Collapsed;
            dock.Refresh();
        };
        Collapse.Click += (_, _) =>
        {
            if (dock.Available.Length == 0) return;
            pendingToggle = !pendingToggle;
            toggle.Stop();
            toggle.Start();
        };
        Collapse.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                commands.Menu.PlacementTarget = Collapse;
                commands.Menu.IsOpen = true;
            }
            else dock.Cycle();
            e.Handled = true;
        };
        CloseDock.Click += (_, _) => Close();
        ClosePanel.Click += (_, _) => Close();
        controls.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.T || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift) || !IsVisible) return;
            SidebarMenu.Visibility = SidebarMenu.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            e.Handled = true;
        };
        Back.Click += (_, _) => browser.Back();
        Home.Click += async (_, _) => await browser.Navigate(BrowserController.Pinterest);
        RetryPage.Click += async (_, _) => await browser.Navigate(browser.RequestedPage);
        ConfigureStaging();
        ConfigureGrips();
    }

    internal DockController Dock => dock;
    internal BrowserController Browser => browser;
    internal Window ControlsWindow => controls;

    internal void Start()
    {
        new WindowInteropHelper(this).EnsureHandle();
        dock.Start();
    }

    private void ApplyDock(Side? side, bool room)
    {
        if (side == displayedSide && room == hadRoom) return;
        displayedSide = side;
        hadRoom = room;
        bool show = side.HasValue;
        Collapse.Content = show ? "−" : "+";
        Collapse.ToolTip = (show ? "Hide Pinterest sidebar" : room ? "Show Pinterest sidebar" : "Make room beside PureRef to show Pinterest")
            + "\nRight-click to change docking direction\nShift + right-click for options";
        System.Windows.Automation.AutomationProperties.SetName(Collapse, Collapse.ToolTip.ToString()!.Split('\n')[0]);
        BrowserHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) SidebarMenu.Visibility = Visibility.Collapsed;
        foreach (var (direction, grip) in grips) grip.Visibility = direction == side ? Visibility.Visible : Visibility.Collapsed;
        TopCornerStrip.Visibility = side == Side.Up ? Visibility.Visible : Visibility.Collapsed;
        BottomCornerStrip.Visibility = side is not null and not Side.Up ? Visibility.Visible : Visibility.Collapsed;
        BottomCorner.HorizontalAlignment = side == Side.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        BottomCorner.Cursor = side == Side.Left ? Cursors.SizeNESW : Cursors.SizeNWSE;
        Dispatcher.InvokeAsync(() => _ = browser.SetActive(displayedSide.HasValue), DispatcherPriority.Loaded);
    }

    private void ConfigureGrips()
    {
        foreach (var (direction, grip) in grips)
        {
            grip.DragDelta += (_, e) =>
            {
                if (DockController.Horizontal(direction))
                    dock.PanelHeight = Math.Clamp(dock.PanelHeight + (direction == Side.Up ? -e.VerticalChange : e.VerticalChange), 120, 900);
                else
                    dock.PanelWidth = Math.Clamp(dock.PanelWidth + (direction == Side.Left ? -e.HorizontalChange : e.HorizontalChange), 180, 1200);
                dock.Refresh();
            };
        }
        foreach (var thumb in new[] { TopCorner, BottomCorner })
        {
            thumb.DragStarted += (_, _) => corner = dock.PanelSize();
            thumb.DragDelta += (_, e) =>
            {
                if (dock.ActualSide is not { } side) return;
                corner.Width = Math.Clamp(corner.Width + (side == Side.Left ? -e.HorizontalChange : e.HorizontalChange), 180, 1200);
                corner.Height = Math.Clamp(corner.Height + (side == Side.Up ? -e.VerticalChange : e.VerticalChange), 120, 900);
                if (DockController.Horizontal(side))
                {
                    dock.HorizontalWidth = corner.Width;
                    dock.PanelHeight = corner.Height;
                }
                else
                {
                    dock.PanelWidth = corner.Width;
                    dock.SideHeight = corner.Height;
                }
                dock.Refresh();
            };
        }
    }

    private void ConfigureStaging()
    {
        Status.Text = "Drag images directly or use Copy image, then Stage copied image.";
        Stage.Click += (_, _) =>
        {
            try
            {
                var image = Clipboard.GetImage();
                if (image == null) { Status.Text = "Copy an image first."; return; }
                stagedFile = transfer.Save(image);
                DragImage.IsEnabled = true;
                Status.Text = "Drag the staged image into PureRef.";
            }
            catch (Exception ex) { Status.Text = ex.Message; }
        };
        DragImage.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragOrigin = e.GetPosition(DragImage);
            DragImage.CaptureMouse();
        };
        DragImage.PreviewMouseLeftButtonUp += (_, _) => DragImage.ReleaseMouseCapture();
        DragImage.LostMouseCapture += (_, _) => dragOrigin = null;
        DragImage.PreviewMouseMove += (_, e) =>
        {
            if (dragOrigin is not { } origin || stagedFile == null || e.LeftButton != MouseButtonState.Pressed) return;
            var offset = e.GetPosition(DragImage) - origin;
            if (Math.Abs(offset.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            DragImage.ReleaseMouseCapture();
            transfer.DragFile(stagedFile);
        };
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        toggle.Stop();
        dock.Dispose();
        transfer.Dispose();
        browser.Dispose();
        controls.Close();
    }
}
