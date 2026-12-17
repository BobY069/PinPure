using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PinPure;

public partial class PanelWindow : Window, IDisposable
{
    private readonly SettingsStore settings;
    private ArtworkFeed? artworkFeed;
    internal PalettePanel? Palette { get; private set; }
    private bool showingArtwork;
    private readonly Window controls;
    private readonly Window browserNotice;
    private readonly DispatcherTimer loadingLabelDelay = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool spinNotice, fadingLoadingLabel;
    private readonly DockController dock;
    private readonly BrowserController browser;
    private readonly PinTransfer transfer;
    private readonly FloatingControls commands;
    private readonly Dictionary<Side, Thumb> grips;
    private readonly DispatcherTimer toggle = new() { Interval = TimeSpan.FromMilliseconds(95) };
    private readonly DispatcherTimer controlsIdle = new() { Interval = TimeSpan.FromSeconds(5) };
    private AppearanceSettings appearance = new();
    private bool pendingToggle, disposed;
    private Side? displayedSide;
    private bool? hadRoom;
    private string? stagedFile;
    private Point? dragOrigin;
    private (double Width, double Height) corner;

    internal PanelWindow(SettingsStore settings, int? testPid = null)
    {
        this.settings = settings;
        InitializeComponent();
        ((DockPanel)Content).Children.Remove(DockControls);
        ((DockPanel)Content).Children.Remove(LoadNotice);
        browserNotice = new Window
        {
            Title = "PinPure page status", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true, ShowActivated = false, ShowInTaskbar = false, Focusable = false,
            SizeToContent = SizeToContent.WidthAndHeight, Background = System.Windows.Media.Brushes.Transparent,
            Content = LoadNotice, Left = -32000, Top = -32000
        };
        controls = new Window
        {
            Title = Title, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowActivated = false, ShowInTaskbar = true, AllowsTransparency = true,
            Width = 28, Background = Background, Content = DockControls, Left = -32000, Top = -32000
        };
        var buttonStyle = (Style)FindResource(typeof(Button));
        foreach (var button in new[] { Collapse, CloseDock, ArtworkLauncher, PoseLauncher, PaletteLauncher, AppLauncher, SlowRetry, DismissSlowNotice }) button.Style = buttonStyle;
        PaletteLauncher.Click += (_, _) =>
        {
            if (Dock.Available.Length == 0) return;
            if (Dock.Collapsed) Dock.Open();
            if (Palette == null)
            {
                PaletteHost.Content = Palette = new PalettePanel(settings);
                FeedPalette.Apply(Palette.Resources, appearance.FeedColor);
                void LimitHeight() => Palette.MaxHeight = Math.Max(Palette.MinHeight, ActualHeight * .45);
                SizeChanged += (_, _) => LimitHeight();
                LimitHeight();
            }
            Palette.OpenOrShuffle();
        };
        PaletteLauncher.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Palette?.Hide();
        };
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
        Stylus.SetIsFlicksEnabled(browser.View, false);
        BrowserHost.Content = browser.View;
        BrowserHost.Visibility = Visibility.Collapsed;
        browser.Notice += ShowBrowserNotice;
        browser.View.SourceChanged += (_, _) => UpdateResizeEdges(browser.View.Source);
        transfer = new(this, browser, settings.Images, message => Status.Text = message);
        grips = new() { [Side.Right] = RightGrip, [Side.Left] = LeftGrip, [Side.Up] = TopGrip, [Side.Down] = BottomGrip };
        dock = new(this, controls, ApplyDock, testPid);
        commands = new(this, controls, settings, dock, browser);
        foreach (var grip in grips.Values) grip.ContextMenu = commands.Menu;
        ConfigureControlsFade();
        ApplyAppearance(settings.LoadAppearance());

        toggle.Tick += (_, _) =>
        {
            toggle.Stop();
            if (!pendingToggle) return;
            pendingToggle = false;
            if (dock.Available.Length == 0) return;
            dock.Toggle();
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
        ArtworkLauncher.Click += (_, _) =>
        {
            pendingToggle = false;
            toggle.Stop();
            if (showingArtwork && !dock.Collapsed) ReturnToBrowser();
            else ShowArtworkFeed();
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
        SlowRetry.Click += async (_, _) => await browser.Navigate(browser.RequestedPage);
        DismissSlowNotice.Click += (_, _) => HideBrowserNotice();
        LocationChanged += (_, _) => PositionBrowserNotice();
        SizeChanged += (_, _) => PositionBrowserNotice();
        browserNotice.SizeChanged += (_, _) => PositionBrowserNotice();
        IsVisibleChanged += (_, _) => { if (!IsVisible) HideBrowserNotice(); };
        loadingLabelDelay.Tick += (_, _) => FadeLoadingLabel();
        SlowRetry.IsVisibleChanged += (_, _) =>
        {
            var animation = SlowRetry.IsVisible && spinNotice && SystemParameters.ClientAreaAnimation
                ? new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever }
                : null;
            LoadingRotation.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, animation);
        };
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

    internal void ShowBrowserNotice(string? message, bool retry, bool slow)
    {
        HideBrowserNotice();
        if (message == null || !IsVisible || showingArtwork) return;

        spinNotice = slow;
        LoadText.Text = message;
        LoadText.Visibility = slow ? Visibility.Collapsed : Visibility.Visible;
        SlowRetry.Visibility = DismissSlowNotice.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        SlowRetry.ToolTip = slow ? "Still loading. Click to reload." : "Reload page";
        System.Windows.Automation.AutomationProperties.SetName(SlowRetry, (string)SlowRetry.ToolTip);
        LoadNotice.Visibility = Visibility.Visible;
        browserNotice.Owner = this;
        browserNotice.Opacity = 0;
        browserNotice.Show();
        PositionBrowserNotice();
        browserNotice.Opacity = 1;
        if (!retry)
        {
            loadingLabelDelay.Interval = TimeSpan.FromSeconds(2);
            loadingLabelDelay.Start();
        }
    }

    private void PositionBrowserNotice()
    {
        if (!browserNotice.IsVisible || !IsVisible) return;
        var panelHandle = new WindowInteropHelper(this).Handle;
        var noticeHandle = new WindowInteropHelper(browserNotice).Handle;
        if (!PureRefDock.GetWindowRect(panelHandle, out var panel) ||
            !PureRefDock.GetWindowRect(noticeHandle, out var notice)) return;
        browserNotice.MaxWidth = Math.Max(60, ActualWidth - 16);
        var margin = (int)Math.Round(6 * Math.Max(1, PureRefDock.GetDpiForWindow(panelHandle) / 96.0));
        PureRefDock.SetWindowPos(noticeHandle, 0, panel.Right - (notice.Right - notice.Left) - margin,
            panel.Top + margin, 0, 0, 0x0015);
    }

    private void FadeLoadingLabel()
    {
        loadingLabelDelay.Stop();
        if (fadingLoadingLabel || !SystemParameters.ClientAreaAnimation)
        {
            HideBrowserNotice();
            return;
        }
        fadingLoadingLabel = true;
        var duration = TimeSpan.FromMilliseconds(180);
        browserNotice.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, duration));
        loadingLabelDelay.Interval = duration;
        loadingLabelDelay.Start();
    }

    private void HideBrowserNotice()
    {
        loadingLabelDelay.Stop();
        fadingLoadingLabel = false;
        if (browserNotice.IsVisible) browserNotice.Hide();
        LoadNotice.Visibility = Visibility.Collapsed;
        browserNotice.BeginAnimation(OpacityProperty, null);
    }

    private void ShowArtworkFeed()
    {
        if (dock.Available.Length == 0) return;
        artworkFeed ??= new ArtworkFeed(settings, transfer, ReturnToBrowser, browser);
        showingArtwork = true;
        HideBrowserNotice();
        ArtworkHost.Content = artworkFeed;
        dock.Open();
        UpdateContentActivity();
    }

    internal void ReturnToBrowser()
    {
        if (!showingArtwork) return;
        showingArtwork = false;
        UpdateContentActivity();
    }

    private void UpdateContentActivity()
    {
        UpdateResizeEdges(browser.View.Source);
        bool visible = displayedSide.HasValue;
        string artworkAction = visible && showingArtwork ? "Return to browser" : "Open Artwork feed";
        ArtworkLauncher.ToolTip = artworkAction;
        System.Windows.Automation.AutomationProperties.SetName(ArtworkLauncher, artworkAction);
        BrowserHost.Visibility = visible && !showingArtwork ? Visibility.Visible : Visibility.Collapsed;
        ArtworkHost.Visibility = visible && showingArtwork ? Visibility.Visible : Visibility.Collapsed;
        artworkFeed?.SetActive(visible && showingArtwork);
        Dispatcher.InvokeAsync(() => _ = browser.SetActive(displayedSide.HasValue && !showingArtwork), DispatcherPriority.Loaded);
    }

    internal void UpdateResizeEdges(Uri? source)
    {
        bool model = !showingArtwork && source is { IsAbsoluteUri: true } &&
            source.Host is "posemaniacs.com" or "www.posemaniacs.com" &&
            source.AbsolutePath.Contains("/tools/viewer/poses/", StringComparison.Ordinal);
        BottomCornerStrip.Visibility = displayedSide.HasValue && !model ? Visibility.Visible : Visibility.Collapsed;
        PoseLeftCorner.Visibility = model && displayedSide == Side.Left ? Visibility.Visible : Visibility.Collapsed;
        PoseRightCorner.Visibility = model && displayedSide == Side.Right ? Visibility.Visible : Visibility.Collapsed;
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
        if (!show) SidebarMenu.Visibility = Visibility.Collapsed;
        foreach (var (direction, grip) in grips) grip.Visibility = direction == side ? Visibility.Visible : Visibility.Collapsed;
        TopCornerStrip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        TopCorner.HorizontalAlignment = side == Side.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        TopCorner.Cursor = side == Side.Left ? Cursors.SizeNWSE : Cursors.SizeNESW;
        BottomCorner.HorizontalAlignment = side == Side.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        BottomCorner.Cursor = side == Side.Left ? Cursors.SizeNESW : Cursors.SizeNWSE;
        UpdateContentActivity();
    }

    internal void ApplyAppearance(AppearanceSettings value)
    {
        appearance = value.Normalize();
        artworkFeed?.ApplyFeedColor(appearance.FeedColor);
        FeedPalette.Apply(commands.Menu.Resources, appearance.FeedColor);
        if (Palette != null) FeedPalette.Apply(Palette.Resources, appearance.FeedColor);
        dock.SlideDuration = appearance.SlideDuration;
        controlsIdle.Stop();
        controlsIdle.Interval = TimeSpan.FromSeconds(appearance.FadeDelay);
        controls.BeginAnimation(OpacityProperty, null);
        if (appearance.Fade && controls.IsVisible && !controls.IsMouseOver) controlsIdle.Start();
    }

    private void ConfigureControlsFade()
    {
        void RestartIdleDelay()
        {
            controlsIdle.Stop();
            if (appearance.Fade && controls.IsVisible && !controls.IsMouseOver) controlsIdle.Start();
        }

        void FadeTo(double opacity, int milliseconds)
        {
            controls.BeginAnimation(OpacityProperty,
                new DoubleAnimation(controls.Opacity, opacity, TimeSpan.FromMilliseconds(milliseconds)));
        }

        controlsIdle.Tick += (_, _) =>
        {
            if (controls.IsMouseOver || commands.Menu.IsOpen ||
                controls.OwnedWindows.Cast<Window>().Any(dialog => dialog.IsVisible)) return;
            controlsIdle.Stop();
            FadeTo(appearance.FadeOpacity / 100.0, 240);
        };
        controls.MouseEnter += (_, _) =>
        {
            controlsIdle.Stop();
            FadeTo(1, 100);
        };
        controls.MouseLeave += (_, _) => RestartIdleDelay();
        commands.Menu.Opened += (_, _) =>
        {
            controlsIdle.Stop();
            if (controls.IsVisible) FadeTo(1, 100);
        };
        commands.Menu.Closed += (_, _) => RestartIdleDelay();

        controls.IsVisibleChanged += (_, _) =>
        {
            controls.BeginAnimation(OpacityProperty, null);
            RestartIdleDelay();
        };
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
        foreach (var thumb in new[] { TopCorner, BottomCorner, PoseLeftCorner, PoseRightCorner })
        {
            thumb.DragStarted += (_, _) => corner = dock.PanelSize();
            thumb.DragDelta += (_, e) =>
            {
                if (dock.ActualSide is not { } side) return;
                corner.Width = Math.Clamp(corner.Width + (side == Side.Left ? -e.HorizontalChange : e.HorizontalChange), 180, 1200);
                bool horizontal = DockController.Horizontal(side);
                bool growsUp = horizontal ? side == Side.Up : thumb == TopCorner;
                double previousHeight = corner.Height;
                corner.Height = Math.Clamp(corner.Height + (growsUp ? -e.VerticalChange : e.VerticalChange), 120, 900);
                if (horizontal)
                {
                    dock.HorizontalWidth = corner.Width;
                    dock.PanelHeight = corner.Height;
                }
                else
                {
                    dock.PanelWidth = corner.Width;
                    dock.SideHeight = corner.Height;
                    if (growsUp) dock.SideTopOffset += previousHeight - corner.Height;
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
        controlsIdle.Stop();
        loadingLabelDelay.Stop();
        artworkFeed?.Dispose();
        dock.Dispose();
        transfer.Dispose();
        browser.Dispose();
        controls.Close();
    }
}
