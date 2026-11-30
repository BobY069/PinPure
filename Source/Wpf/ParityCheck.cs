using System.IO;

namespace PinPure;

internal static class ParityCheck
{
    public static int Run()
    {
        var bounds = new PureRefDock.Rect { Left = 300, Top = 200, Right = 900, Bottom = 700 };
        var area = new PureRefDock.Rect { Right = 1600, Bottom = 1000 };
        var expected = new Dictionary<Side, (int, int, int, int)>
        {
            [Side.Right] = (900, 200, 312, 500), [Side.Left] = (0, 200, 300, 500),
            [Side.Up] = (300, 0, 600, 200), [Side.Down] = (300, 700, 600, 260)
        };
        foreach (var (side, rectangle) in expected)
            if (DockController.MeasurePanel(bounds, area, side, 1, 312, 260, null, null) != rectangle) return 1;

        var url = PinTransfer.PinUri("https://i.pinimg.com/736x/aa/bb/cc/00112233445566778899aabbccddeeff.jpg");
        if (url == null || !PinTransfer.Original(url).AbsolutePath.StartsWith("/originals/") ||
            PinTransfer.PinUri("https://pinimg.com.example.org/image.png") != null) return 2;
        if (FloatingControls.ParseWebsite("example.com")?.AbsoluteUri != "https://example.com/" ||
            FloatingControls.ParseWebsite("file:///test") != null) return 3;

        string address = url.AbsoluteUri;
        var drop = PinTransfer.LinkDrop(address);
        if (drop.GetData(System.Windows.DataFormats.UnicodeText) as string != address ||
            drop.GetData("UniformResourceLocatorW") is not MemoryStream unicode ||
            System.Text.Encoding.Unicode.GetString(unicode.ToArray()).TrimEnd((char)0) != address ||
            drop.GetData("text/uri-list") is not MemoryStream list ||
            System.Text.Encoding.UTF8.GetString(list.ToArray()).Trim() != address) return 6;

        var root = Path.Combine(Path.GetTempPath(), "PinPure-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var store = new SettingsStore(root);
            var fake = Path.Combine(root, "PureRef.exe");
            File.WriteAllText(fake, "");
            store.SavePureRef(fake);
            store.SaveShortcuts(["sample"]);
            store.SaveWebsites(["https://example.com/"]);
            if (!store.AutoOpen || store.PureRefPath != fake || store.Shortcuts.Single() != "sample" ||
                store.Websites.Single() != "https://example.com/") return 4;
            var customAppearance = new AppearanceSettings(false, 8, 33, 220);
            store.SaveAppearance(customAppearance);
            if (store.LoadAppearance() != customAppearance) return 7;
            store.SetAutoOpen(false);
            return store.AutoOpen ? 5 : 0;
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(root)) File.Delete(file);
            Directory.Delete(root);
        }
    }
    public static int Compare(int targetPid, string profile, string report)
    {
        var process = System.Diagnostics.Process.GetCurrentProcess();
        using var panel = new PanelWindow(new SettingsStore(profile), targetPid);
        var app = System.Windows.Application.Current;
        long Elapsed() => (long)(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds;
        long controlsReady = 0, pageReady = 0;
        bool running = false;
        string? measurements = null;
        var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timeout.Tick += (_, _) =>
        {
            timeout.Stop();
            File.WriteAllText(report, "Comparison timed out before the browser fixture loaded.");
            app.Shutdown(10);
        };
        panel.Closed += (_, _) =>
        {
            if (measurements != null) File.WriteAllText(report, measurements);
            app.Shutdown(measurements == null ? 13 : 0);
        };
        panel.ControlsWindow.ContentRendered += (_, _) =>
        {
            if (controlsReady != 0) return;
            controlsReady = Elapsed();
            if (panel.IsVisible || !panel.Dock.Collapsed) { app.Shutdown(11); return; }
            panel.Dock.Collapsed = false;
            panel.Dock.Refresh();
        };
        panel.Browser.NavigationFinished += async success =>
        {
            if (running || !success) return;
            running = true;
            try
            {
                var core = panel.Browser.View.CoreWebView2;
                if (await core.ExecuteScriptAsync("Boolean(document.querySelector('main'))") != "true") throw new InvalidOperationException("Fixture has no visible content.");
                pageReady = Elapsed();
                await Task.Delay(1000);
                process.Refresh();
                var before = process.TotalProcessorTime;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                await Task.Delay(5000);
                process.Refresh();
                var result = new
                {
                    ControlsMs = controlsReady, PageMs = pageReady,
                    HostCpuMs = (process.TotalProcessorTime - before).TotalMilliseconds,
                    SampleMs = watch.ElapsedMilliseconds,
                    HostWorkingSetMiB = Math.Round(process.WorkingSet64 / 1048576d, 2)
                };

                if (!panel.ControlsWindow.IsMouseOver)
                {
                    if (panel.ControlsWindow.Opacity > 0.13)
                        throw new InvalidOperationException("The floating controls did not fade after five idle seconds.");
                    var mouseEnter = new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount)
                    {
                        RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent
                    };
                    panel.ControlsWindow.RaiseEvent(mouseEnter);
                    await Task.Delay(200);
                    if (panel.ControlsWindow.Opacity < 0.99)
                        throw new InvalidOperationException("The floating controls did not brighten on hover.");
                    panel.ControlsWindow.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount)
                    {
                        RoutedEvent = System.Windows.Input.Mouse.MouseLeaveEvent
                    });
                }

                if (Run() != 0 || Math.Abs(panel.Browser.View.ZoomFactor - 0.35) > 0.001 ||
                    core.Settings.IsStatusBarEnabled ||
                    core.Profile.PreferredColorScheme != Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Dark)
                    throw new InvalidOperationException("Browser configuration or data checks failed.");

                var target = PureRefDock.Find((uint)targetPid);
                PureRefDock.GetWindowRect(target, out var board);
                var panelHandle = new System.Windows.Interop.WindowInteropHelper(panel).Handle;
                var controlHandle = new System.Windows.Interop.WindowInteropHelper(panel.ControlsWindow).Handle;
                bool wasTopmost = PureRefDock.IsTopmost(target);
                const uint NoMoveSizeOrActivation = 0x0013;
                try
                {
                    foreach (bool topmost in new[] { true, false })
                    {
                        if (!PureRefDock.SetWindowPos(target, topmost ? -1 : -2, 0, 0, 0, 0, NoMoveSizeOrActivation))
                            throw new InvalidOperationException("Could not change the test board's Always on Top setting.");
                        panel.Dock.Refresh();
                        if (PureRefDock.IsTopmost(panelHandle) != topmost ||
                            PureRefDock.IsTopmost(controlHandle) != topmost ||
                            !PureRefDock.IsAbove(controlHandle, panelHandle))
                            throw new InvalidOperationException("PinPure did not follow PureRef's Always on Top setting.");
                    }
                }
                finally
                {
                    PureRefDock.SetWindowPos(target, wasTopmost ? -1 : -2, 0, 0, 0, 0, NoMoveSizeOrActivation);
                    panel.Dock.Refresh();
                }
                var sides = new HashSet<Side>();
                PureRefDock.GetWindowRect(controlHandle, out var originalControls);
                foreach (var _ in panel.Dock.Available)
                {
                    if (panel.Dock.ActualSide is not { } side || !sides.Add(side)) throw new InvalidOperationException("Dock cycle failed.");
                    PureRefDock.GetWindowRect(panelHandle, out var rect);
                    PureRefDock.GetWindowRect(controlHandle, out var controls);
                    if (!controls.Equals(originalControls) || (rect.Left < board.Right && rect.Right > board.Left && rect.Top < board.Bottom && rect.Bottom > board.Top))
                        throw new InvalidOperationException("Dock placement overlaps the target or moves the controls.");
                    panel.Dock.Cycle();
                }
                if (sides.Count == 0) throw new InvalidOperationException("The test window has no dock space.");
                using (var website = new TestWindow(UiAssets.Dialog("Website.xaml")))
                using (var about = new TestWindow(UiAssets.Dialog("About.xaml")))
                using (var label = new TestWindow(UiAssets.Dialog("DragLabel.xaml")))
                {
                    if (website.Window.FindName("WebsiteAddress") == null ||
                        about.Window.FindName("FacebookLink") == null || label.Window.FindName("PinUrl") == null)
                        throw new InvalidOperationException("UI assets failed to load.");
                }
                panel.Dock.Collapsed = true;
                panel.Dock.Refresh();
                await Task.Delay(2600);
                if (panel.IsVisible || !panel.ControlsWindow.IsVisible || !core.IsSuspended)
                    throw new InvalidOperationException("Collapsed sidebar did not suspend the browser.");
                panel.Dock.Collapsed = false;
                panel.Dock.Refresh();
                await Task.Delay(250);
                if (!panel.IsVisible || core.IsSuspended) throw new InvalidOperationException("Expanded sidebar did not resume the browser.");
                await CheckWebsiteButtons(panel);
                await CheckSlide(panel);
                panel.ShowBrowserNotice("Slow page", true, true);
                await Task.Delay(120);
                if (!panel.SlowRetry.IsVisible || !panel.DismissSlowNotice.IsVisible ||
                    panel.LoadText.IsVisible ||
                    (System.Windows.SystemParameters.ClientAreaAnimation && panel.LoadingRotation.Angle == 0))
                    throw new InvalidOperationException("The slow-loading spinner did not appear or animate.");
                panel.DismissSlowNotice.RaiseEvent(new System.Windows.RoutedEventArgs(
                    System.Windows.Controls.Button.ClickEvent));
                if (panel.LoadNotice.IsVisible || panel.LoadingRotation.Angle != 0)
                    throw new InvalidOperationException("The slow-loading spinner did not stop when dismissed.");
                var notice = System.Windows.Window.GetWindow(panel.LoadNotice);
                if (notice == panel || notice?.Owner != panel)
                    throw new InvalidOperationException("The loading controls did not use a sidebar overlay.");
                panel.ShowBrowserNotice("Loading www.example.com...", false, false);
                if (!panel.LoadText.IsVisible || panel.SlowRetry.IsVisible)
                    throw new InvalidOperationException("The compact loading label did not appear.");
                await Task.Delay(2700);
                if (panel.LoadNotice.IsVisible)
                    throw new InvalidOperationException("The loading label did not fade away after two seconds.");
                panel.ShowBrowserNotice("The page did not load.", true, false);
                if (!panel.SlowRetry.IsVisible || !panel.LoadText.IsVisible || panel.LoadingRotation.Angle != 0)
                    throw new InvalidOperationException("The page error did not use the top-right retry icon.");
                panel.ShowBrowserNotice(null, false, false);
                measurements = System.Text.Json.JsonSerializer.Serialize(result);
                File.WriteAllText(report + ".close-board", "ready");
            }
            catch (Exception ex)
            {
                File.WriteAllText(report, ex.ToString());
                timeout.Stop();
                app.Shutdown(12);
            }
        };
        timeout.Start();
        panel.Start();
        return app.Run();
    }

    private static async Task CheckWebsiteButtons(PanelWindow panel)
    {
        var menu = (System.Windows.Controls.ContextMenu)panel.RightGrip.ContextMenu;
        var add = menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(item => Equals(item.Header, "Add website..."));
        for (int i = 1; i <= 6; i++)
        {
            var address = $"https://site{i}.example.com/";
            var automation = panel.Dispatcher.InvokeAsync(() =>
            {
                var dialog = System.Windows.Application.Current.Windows.OfType<System.Windows.Window>()
                    .Single(window => window.Title == "Add website");
                ((System.Windows.Controls.TextBox)dialog.FindName("WebsiteAddress")).Text = address;
                var confirm = (System.Windows.Controls.Button)dialog.FindName("ConfirmWebsite");
                confirm.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            add.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            await automation.Task;
            await panel.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var button = panel.WebsiteButtons.Children.OfType<System.Windows.Controls.Button>().Last();
            var point = button.TranslatePoint(new System.Windows.Point(), panel.WebsiteList);
            if (!button.IsVisible || button.Tag is not Uri uri || uri.AbsoluteUri != address ||
                point.Y < -0.5 || point.Y + button.ActualHeight > panel.WebsiteList.ActualHeight + 0.5 ||
                !HasVisibleWebsiteGlyph(panel.WebsiteList, button))
                throw new InvalidOperationException($"Website {i} did not render. Visible={button.IsVisible}, position={point}, button height={button.ActualHeight}, viewport height={panel.WebsiteList.ActualHeight}, label={button.Content}.");
        }
    }

    private static bool HasVisibleWebsiteGlyph(System.Windows.Controls.ScrollViewer viewport, System.Windows.Controls.Button button)
    {
        if (button.ActualWidth < 1 || button.ActualHeight < 1) return false;

        int width = (int)Math.Ceiling(viewport.ActualWidth);
        int height = (int)Math.Ceiling(viewport.ActualHeight);
        if (width < 1 || height < 1) return false;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var drawing = new System.Windows.Media.DrawingVisual();
        using (var context = drawing.RenderOpen())
            context.DrawRectangle(new System.Windows.Media.VisualBrush(viewport), null, new System.Windows.Rect(0, 0, width, height));
        bitmap.Render(drawing);
        int stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        var point = button.TranslatePoint(new System.Windows.Point(), viewport);
        int top = Math.Max(0, (int)Math.Floor(point.Y));
        int bottom = Math.Min(height, (int)Math.Ceiling(point.Y + button.ActualHeight));
        for (int row = top; row < bottom; row++)
        {
            for (int i = row * stride; i < (row + 1) * stride; i += 4)
                if (pixels[i] > 175 && pixels[i + 1] > 175 &&
                    pixels[i + 2] > 175 && pixels[i + 3] > 175) return true;
        }
        return false;
    }

    private static async Task CheckSlide(PanelWindow panel)
    {
        using var dialog = new TestWindow(UiAssets.Dialog("Appearance.xaml"));
        if (dialog.Window.FindName("SlideDuration") == null || dialog.Window.FindName("FadeOpacity") == null)
            throw new InvalidOperationException("Appearance settings controls are missing.");

        var dock = panel.Dock;
        dock.SlideDuration = 250;
        var originalSize = dock.PanelSize();
        dock.Toggle();
        if (System.Windows.SystemParameters.ClientAreaAnimation && !panel.IsVisible)
            throw new InvalidOperationException("The sidebar hid before its closing animation ran.");
        await Task.Delay(360);
        if (panel.IsVisible) throw new InvalidOperationException("The closing animation did not finish.");
        dock.Toggle();
        await Task.Delay(45);
        if (System.Windows.SystemParameters.ClientAreaAnimation && dock.SlideShadeOpacity < 0.1)
            throw new InvalidOperationException("The opening slide did not start transparent.");
        await Task.Delay(360);
        if (!panel.IsVisible || dock.PanelSize() != originalSize || dock.SlideShadeOpacity != 0)
            throw new InvalidOperationException("The opening animation did not restore the sidebar at its original size.");
        dock.SlideDuration = 0;
        dock.Toggle();
        if (panel.IsVisible) throw new InvalidOperationException("A zero slide duration did not close instantly.");
        dock.Toggle();
        if (!panel.IsVisible) throw new InvalidOperationException("A zero slide duration did not open instantly.");
    }

    private sealed class TestWindow(System.Windows.Window window) : IDisposable
    {
        public System.Windows.Window Window => window;
        public void Dispose() => Window.Close();
    }
}
