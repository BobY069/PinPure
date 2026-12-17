using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PinPure;

public partial class ArtworkFeed : UserControl, IDisposable
{
    private const int Gap = 8, Overscan = 280;
    private static readonly Brush CardBackground = new SolidColorBrush(Color.FromRgb(35, 38, 44));
    private readonly DispatcherTimer hideHeader = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool headerShown, keyboardNavigation;
    private readonly SettingsStore settings;
    private string feedColor = "Mint";

    internal void ApplyFeedColor(string name)
    {
        feedColor = FeedPalette.Normalize(name);
        FeedPalette.Apply(Resources, feedColor);
    }
    private readonly BrowserController? browser;
    private readonly PinTransfer transfer;
    private readonly HttpClient api = Client(4 * 1024 * 1024);
    private readonly HttpClient images = Client(20 * 1024 * 1024);
    private ArtworkPreviews previews;
    private IReadOnlyList<ArtworkSource> configured;
    private readonly List<SourceCursor> sources = [];
    private TrendWindow? trendingAt;
    private TrendRange? SelectedTrend => WeekFilter.IsChecked == true ? TrendRange.Week
        : MonthFilter.IsChecked == true ? TrendRange.Month
        : YearFilter.IsChecked == true ? TrendRange.Year : null;
    private FeedOptions options;
    private string savedExclusions;
    private string? previousFirstId;
    private bool shuffleFirstBatch;
    private readonly List<Artwork> items = [];
    private readonly HashSet<string> keys = [];
    private readonly List<Rect> positions = [];
    private readonly Dictionary<int, Tile> visibleTiles = [];
    private CancellationTokenSource? activeRun;
    private Gesture? gesture;
    private Rule34Access? rule34Access;
    private bool rememberKey = true;
    private double[] columns = [];
    private double layoutWidth;
    private bool loading, paused, rendering, disposed;

    private sealed class SourceCursor(ArtworkSource source)
    {
        public ArtworkSource Source { get; } = source;
        public int Page { get; set; } = 1;
        public bool HasMore { get; set; } = true;
        public string? Error { get; set; }
        public Uri? Next { get; set; }
        public HashSet<Uri> VisitedPages { get; } = [];
        public Queue<Artwork>? Pins { get; set; }
    }

    private sealed class Tile(Border card, Image image, CancellationTokenSource lifetime, int index)
    {
        public readonly Border Card = card;
        public readonly Image Image = image;
        public readonly CancellationTokenSource Lifetime = lifetime;
        public int Index = index;
    }
    private sealed record Gesture(int Index, Point Start, CancellationTokenSource Lifetime, Task<byte[]> Bytes)
    {
        public bool Started { get; set; }
    }

    internal ArtworkFeed(SettingsStore settings, PinTransfer transfer, Action back, BrowserController? browser = null)
    {
        InitializeComponent();
        previews = new ArtworkPreviews(images);
        this.settings = settings;
        ApplyFeedColor(settings.LoadAppearance().FeedColor);
        this.browser = browser;
        savedExclusions = FeedOptions.SearchTags("", settings.LoadExcludedTags()).Excluded;
        HideAi.IsChecked = settings.HideAi;
        this.transfer = transfer;
        configured = settings.ArtworkWebsites.Select(ArtworkSource.FromWebsite).OfType<ArtworkSource>()
            .DistinctBy(source => source.Website).ToList();
        SelectSources();
        ConfigureHeader();
        ConfigurePen();
        TrendPicker.ToolTip = $"Choose a period for Rule34 uploads scoring {ArtworkSource.TrendingScore} or more.";
        FilterToggle.Checked += (_, _) => { UpdateFilterVisibility(); SlideHeader(true); };
        FilterToggle.Unchecked += (_, _) => { UpdateFilterVisibility(); ScheduleHeaderHide(); };
        foreach (var button in new[] { WeekFilter, MonthFilter, YearFilter })
        {
            button.Checked += (_, _) => ApplyOptions();
            button.Click += (_, _) => ApplyOptions();
        }
        AllFilter.Checked += (_, _) => ApplyOptions();
        RandomFilter.Click += (_, _) => ApplyOptions(reshuffle: true);
        RollDice.Click += (_, _) =>
        {
            if (options.Shuffle) RestartFeed(shuffleFirst: true);
        };
        PoseFilter.Click += (_, _) => ChooseFocus(ReferenceFocus.Poses);
        IntenseFilter.Click += (_, _) => ChooseFocus(ReferenceFocus.Intense);
        AngleFilter.Click += (_, _) => ChooseFocus(ReferenceFocus.Angles);
        CompositionFilter.Click += (_, _) => ChooseFocus(ReferenceFocus.Composition);
        ClearFocus.Click += (_, _) => ApplyOptions(focus: ReferenceFocus.None);
        VideosOnly.Click += (_, _) => ApplyOptions();
        HideAi.Click += (_, _) =>
        {
            try { settings.SaveHideAi(HideAi.IsChecked == true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                HideAi.IsChecked = options.HideAi;
                Message.Text = "Could not save the AI filter.";
                return;
            }
            ApplyOptions();
        };
        ApplyTags.Click += (_, _) => ApplyOptions();
        ClearTags.Click += (_, _) => { TagBox.Clear(); ApplyOptions(); };
        ClearExcludedTags.Click += (_, _) => { ExcludeBox.Clear(); ApplyOptions(); };
        ConfigureTagHints();
        if (sources.Any(cursor => cursor.Source.NeedsRule34Access))
            (rule34Access, rememberKey) = settings.LoadRule34();
        BackButton.Click += (_, _) => back();
        AddSource.Click += (_, _) => EditSources();
        SourcesButton.Click += (_, _) => EditSources();
        LoadButton.Click += (_, _) =>
        {
            paused = false;
            foreach (var source in sources) source.Error = null;
            RequestPage();
        };
        Scroller.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange > 0 && e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
            {
                ResumeOnScroll();
            }
            QueueViewport();
        };
        // At the bottom (including an empty feed) another wheel tick has no ScrollChanged event.
        Scroller.PreviewMouseWheel += (_, e) =>
        {
            if (e.Delta < 0) ScrollForward();
        };
        Scroller.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.PageDown or Key.End) ResumeOnScroll();
        };
        SizeChanged += (_, _) => QueueViewport();
        PreviewMouseLeftButtonUp += (_, _) => FinishPen();
        LostMouseCapture += (_, _) => { if (gesture?.Started == false) EndGesture(); };
    }

    private void ScrollForward()
    {
        ResumeOnScroll(); QueueViewport();
    }

    private void ConfigureHeader()
    {
        HeaderArea.MouseEnter += (_, _) =>
        {
            if (gesture == null && Mouse.LeftButton == MouseButtonState.Released) SlideHeader(true);
        };
        HeaderEdge.PreviewMouseLeftButtonDown += (_, e) => { SlideHeader(true); e.Handled = true; };
        HeaderEdge.StylusDown += (_, _) => SlideHeader(true);
        HeaderArea.MouseLeave += (_, _) => ScheduleHeaderHide();
        hideHeader.Tick += (_, _) =>
        {
            hideHeader.Stop();
            if (!HeaderArea.IsMouseOver && !keyboardNavigation && FilterToggle.IsChecked != true)
                SlideHeader(false);
        };

        HeaderBar.GotKeyboardFocus += (_, _) =>
        {
            keyboardNavigation = !HeaderArea.IsMouseOver || Keyboard.IsKeyDown(Key.Tab);
            SlideHeader(true);
        };
        HeaderBar.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (HeaderBar.IsKeyboardFocusWithin) return;
            keyboardNavigation = false;
            ScheduleHeaderHide();
        };
        HeaderArea.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (TagPopup.IsOpen) { CancelHints(); e.Handled = true; return; }
            DismissHeader();
            e.Handled = true;
        };
        HeaderArea.PreviewMouseDown += (_, _) => keyboardNavigation = false;
        FeedBody.PreviewMouseDown += (_, _) => DismissHeader();
        FeedBody.PreviewMouseWheel += (_, _) => DismissHeader();
        AllFilter.Click += (_, _) => ApplyOptions();
        IsVisibleChanged += (_, _) => { if (!IsVisible) DismissHeader(); };
    }

    private void ScheduleHeaderHide()
    {
        if (headerShown && !HeaderArea.IsMouseOver && FilterToggle.IsChecked != true && !keyboardNavigation)
            hideHeader.Start();
    }

    private void DismissHeader()
    {
        keyboardNavigation = false;
        FilterToggle.IsChecked = false;
        if (IsVisible && HeaderArea.IsKeyboardFocusWithin) Scroller.Focus();
        SlideHeader(false);
    }

    private void SlideHeader(bool show)
    {
        hideHeader.Stop();
        if (headerShown == show) return;
        headerShown = show;
        double from = HeaderSlide.Y, to = show ? 0 : -HeaderBar.Height;
        HeaderSlide.Y = to;
        // Animate the overlay only. The scroll viewport and card positions stay fixed.
        HeaderSlide.BeginAnimation(TranslateTransform.YProperty,
            IsVisible && SystemParameters.ClientAreaAnimation
                ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(145))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                } : null);
    }

    private static HttpClient Client(int limit) => new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = limit
    };

    internal void SetActive(bool active)
    {
        if (disposed || active == (activeRun != null)) return;
        if (active)
        {
            activeRun = new();
            foreach (var cursor in sources.Where(c => c.Source == ArtworkSource.Pinterest))
            {
                cursor.Pins = null;
                cursor.Error = null;
                cursor.HasMore = true;
            }
            ShowState();
            QueueViewport();
        }
        else
        {
            var run = activeRun;
            activeRun = null;
            run?.Cancel();
            run?.Dispose();
            previews.Clear();
            loading = false;
            EndGesture();
            StopVideo();
            ClearTiles();
        }
    }

    private void ShowState()
    {
        EmptyFeed.Visibility = sources.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Message.Text = sources.Count == 0 ? ""
            : loading ? "Loading artwork…"
            : sources.Select(s => s.Error).FirstOrDefault(error => error != null) is { } failure ? failure
            : paused ? "Scroll down to look for more matches."
            : !sources.Any(s => s.HasMore) ? items.Count == 0 ? "No matching artwork." : "You’re all caught up."
            : "";
        bool failed = sources.Any(s => s.Error != null);
        LoadButton.Content = failed ? "Retry" : "Load more";
        LoadButton.Visibility = !loading && (failed || paused) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ResumeOnScroll()
    {
        if (!paused || activeRun == null || !sources.Any(s => s.HasMore && s.Error == null)) return;
        paused = false;
        QueueViewport();
    }

    private void QueueViewport()
    {
        if (activeRun == null || rendering) return;
        rendering = true;
        Dispatcher.InvokeAsync(() =>
        {
            rendering = false;
            if (activeRun == null) return;
            LayoutCards();
            RealizeViewport();
            // Use the freshly laid-out height. ScrollableHeight still describes the last page here.
            double viewport = Scroller.ViewportHeight;
            double remaining = Cards.Height - Scroller.VerticalOffset - viewport;
            if (!paused && viewport > 0 && remaining <= Math.Max(Overscan, viewport))
                RequestPage();
        }, DispatcherPriority.Background);
    }

    private async void RequestPage()
    {
        if (activeRun == null || loading || !sources.Any(s => s.HasMore && s.Error == null)) return;
        var run = activeRun;
        var token = run.Token;
        loading = true;
        ShowState();
        try
        {
            int added = 0;
            for (int attempt = 0; attempt < 3 && added == 0; attempt++)
            {
                var pages = await Task.WhenAll(sources.Where(s => s.HasMore && s.Error == null).Select(async cursor =>
                {
                    try
                    {
                        if (cursor.Source == ArtworkSource.Pinterest)
                        {
                            if (cursor.Pins == null)
                            {
                                var snapshot = await PinterestFeed.Read(browser, token);
                                token.ThrowIfCancellationRequested();
                                if (snapshot.Count == 0)
                                    return (Cursor: cursor, Page: (ArtworkPage?)null, Error: (string?)"Open Pinterest in PinPure and scroll to load pins first.");
                                cursor.Pins = new(snapshot.Where(pin => !keys.Contains(pin.Id)));
                            }
                            var pins = new List<Artwork>();
                            while (pins.Count < 24 && cursor.Pins.TryDequeue(out var pin)) pins.Add(pin);
                            return (Cursor: cursor, Page: new ArtworkPage(pins, cursor.Pins.Count > 0), Error: (string?)null);
                        }
                        return (Cursor: cursor, Page: await cursor.Source.FetchAsync(api, cursor.Page, token, rule34Access, cursor.Next, trendingAt, options), Error: (string?)null);
                    }
                    catch (Rule34FeedException error)
                    {
                        return (Cursor: cursor, Page: (ArtworkPage?)null, Error: (string?)error.Message);
                    }
                    catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or System.Text.Json.JsonException or OperationCanceledException)
                    {
                        string message = cursor.Source.IsPixiv
                            ? "Pixiv could not load. Check that the link is public or retry later."
                            : "A site could not load. Use an authorized image feed URL.";
                        return (Cursor: cursor, Page: (ArtworkPage?)null, Error: (string?)message);
                    }
                }));
                if (activeRun != run) return;
                foreach (var (cursor, page, error) in pages)
                {
                    if (page == null) { cursor.Error = error; continue; }
                    cursor.Page++;
                    cursor.Next = page.Next;
                    cursor.HasMore = page.HasMore && (page.Next == null || cursor.VisitedPages.Add(page.Next));
                }
                int batchStart = items.Count;
                int longest = pages.Select(page => page.Page?.Items.Count ?? 0).DefaultIfEmpty().Max();
                for (int i = 0; i < longest; i++)
                    foreach (var (_, page, _) in pages)
                        if (page != null && i < page.Items.Count &&
                            options.Includes(page.Items[i]) && keys.Add(page.Items[i].Id))
                        {
                            items.Add(page.Items[i]);
                            added++;
                        }
                if (options.Shuffle || (shuffleFirstBatch && batchStart == 0))
                    ShuffleBatch(items, batchStart, previousFirstId);
                if (!sources.Any(s => s.HasMore && s.Error == null)) break;
            }
            paused = added == 0 && sources.Any(s => s.HasMore && s.Error == null);
        }
        finally
        {
            if (activeRun == run)
            {
                loading = false;
                ShowState();
                QueueViewport();
            }
        }
    }

    private void LayoutCards()
    {
        double width = Math.Floor(Scroller.ViewportWidth);
        if (!double.IsFinite(width) || width < 40) return;
        if (width != layoutWidth)
        {
            layoutWidth = width;
            Cards.Width = width;
            ClearTiles();
            positions.Clear();
            columns = new double[Math.Max(1, Math.Min(6, (int)(width / 135)))];
            Array.Fill(columns, Gap);
        }

        double tileWidth = Math.Min(220, (width - Gap * (columns.Length + 1)) / columns.Length);
        double inset = (width - columns.Length * (tileWidth + Gap) + Gap) / 2;
        for (int i = positions.Count; i < items.Count; i++)
        {
            int column = Array.IndexOf(columns, columns.Min());
            double height = Math.Round(tileWidth * items[i].Aspect);
            positions.Add(new Rect(inset + column * (tileWidth + Gap), columns[column], tileWidth, height));
            columns[column] += height + Gap;
        }
        double extent = positions.Count == 0 ? 0 : columns.Max();
        if (Cards.Height != extent) Cards.Height = extent;
    }

    private void RealizeViewport()
    {
        // Wait for the first ranking before fetching cards that might immediately disappear.
        if (positions.Count == 0 || Scroller.ViewportHeight <= 0) return;
        double top = Scroller.VerticalOffset - Overscan;
        double bottom = Scroller.VerticalOffset + Scroller.ViewportHeight + Overscan * 2;
        foreach (int index in visibleTiles.Keys.ToArray())
            if (positions[index].Bottom < top || positions[index].Top > bottom) ReleaseTile(index);
        int lo = 0, hi = positions.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (positions[mid].Top < top - 220 * 1.9) lo = mid + 1;
            else hi = mid;
        }
        // Start the visible row before prefetching rows just outside the viewport.
        for (int pass = 0; pass < 2; pass++)
            for (int i = lo; i < positions.Count && positions[i].Top <= bottom; i++)
            {
                var rect = positions[i];
                bool onScreen = rect.Bottom >= Scroller.VerticalOffset &&
                    rect.Top <= Scroller.VerticalOffset + Scroller.ViewportHeight;
                if (onScreen == (pass == 0) && rect.Bottom >= top && !visibleTiles.ContainsKey(i)) CreateTile(i);
            }
    }

    private void CreateTile(int index)
    {
        var artwork = items[index];
        var position = positions[index];
        var image = new Image { Stretch = Stretch.UniformToFill, Height = position.Height, ClipToBounds = true };
        UIElement contents = image;
        if (artwork.Video != null)
        {
            var poster = new Grid { Height = image.Height };
            poster.Children.Add(image);
            poster.Children.Add(new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(195, 16, 18, 24)),
                Child = new TextBlock { Text = "\u25B6", Foreground = Brushes.White, FontSize = 16,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
            contents = poster;
        }
        string credit = string.IsNullOrWhiteSpace(artwork.Title) ? artwork.Museum : $"{artwork.Title}\n{artwork.Museum}";
        var card = new Border
        {
            Width = position.Width, Height = position.Height, Background = CardBackground,
            CornerRadius = new CornerRadius(10), Clip = new RectangleGeometry(new Rect(0, 0, position.Width, position.Height), 10, 10), Cursor = Cursors.Hand, Child = contents,
            ToolTip = artwork.Video != null ? "Play video" : credit + "\nDrag into PureRef. Hold before moving for a file. Right-click for source."
        };
        card.ContextMenu = CreateCardMenu(artwork);
        Stylus.SetIsPressAndHoldEnabled(card, false);
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(activeRun!.Token);
        var tile = new Tile(card, image, lifetime, index);
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (artwork.Video != null) _ = PlayVideo(artwork);
            else BeginGesture(tile.Index, e.GetPosition(this));
            e.Handled = true;
        };
        card.PreviewMouseMove += async (_, e) =>
        {
            if (penContact == null && e.LeftButton == MouseButtonState.Pressed)
                await ContinueGesture(tile.Index, e.GetPosition(this), e.StylusDevice != null);
        };
        Canvas.SetLeft(card, position.X);
        Canvas.SetTop(card, position.Y);
        visibleTiles.Add(index, tile);
        Cards.Children.Add(card);
        if (artwork.Preview != artwork.Video) _ = LoadThumbnail(image, artwork, lifetime.Token);
    }

    private async Task LoadThumbnail(Image image, Artwork artwork, CancellationToken token)
    {
        try
        {
            var bitmap = await previews.Get(artwork, token);
            if (!token.IsCancellationRequested) image.Source = bitmap;
        }
        catch (Exception error) when (IsPreviewError(error)) { }
    }

    private void BeginGesture(int index, Point start)
    {
        if (activeRun == null) return;
        if (penContact == null) EndGesture();
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(activeRun.Token);
        var bytes = DownloadForDrag(items[index], lifetime.Token);
        _ = ObserveDownload(bytes);
        gesture = new Gesture(index, start, lifetime, bytes);
        if (penContact == null) visibleTiles[index].Card.CaptureMouse();
    }

    private async Task<byte[]> DownloadForDrag(Artwork artwork, CancellationToken token)
    {
        if (PixivSource.IsPixiv(artwork)) return await PixivSource.DownloadForDrag(api, images, artwork, token);
        try { return await images.GetByteArrayAsync(artwork.Image, token); }
        catch (HttpRequestException) when (artwork.Image != artwork.Preview)
        { return await images.GetByteArrayAsync(artwork.Preview, token); }
    }

    private static async Task ObserveDownload(Task<byte[]> download)
    {
        try { await download; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or OperationCanceledException) { }
    }

    // PureRef accepts a direct image URL. Do not wait for a slow download on a quick flick.
    internal static bool UseImageLink(Task<byte[]> download) =>
        !download.IsCompletedSuccessfully || ImageExtension(download.Result) == null;

    private async Task ContinueGesture(int index, Point current, bool pen)
    {
        if (gesture is not { Started: false } drag || index != drag.Index) return;
        var delta = current - drag.Start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        drag.Started = true;
        string? path = null;
        try
        {
            // PureRef cannot load Pixiv CDN links directly. Keep capture until the file is ready.
            bool pixiv = PixivSource.IsPixiv(items[index]);
            if (!pixiv && UseImageLink(drag.Bytes))
            {
                var image = items[index].Image;
                drag.Lifetime.Cancel();
                ReleasePen();
                Mouse.Capture(null);
                transfer.DragArtworkLink(image, pen);
                return;
            }
            if (pixiv && !drag.Bytes.IsCompleted) Message.Text = PreparingPixiv;
            var bytes = await drag.Bytes;
            if (gesture == drag && Message.Text == PreparingPixiv) ShowState();
            if (gesture != drag || (!pen && !PureRefDock.IsLeftButtonDown())) return;
            string extension = ImageExtension(bytes) ?? throw new InvalidDataException("The source did not return a supported image.");
            Directory.CreateDirectory(settings.Images);
            path = Path.Combine(settings.Images, "artwork-" + Guid.NewGuid().ToString("N") + extension);
            await File.WriteAllBytesAsync(path, bytes, drag.Lifetime.Token);
            if (gesture == drag && (pen ? PenDown : PureRefDock.IsLeftButtonDown()))
            {
                ReleasePen();
                Mouse.Capture(null);
                if (transfer.DragFile(path, button: 1, pen: pen) != DragDropEffects.None) path = null;
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            if (gesture == drag && error is not OperationCanceledException)
                Message.Text = "Could not download that image. Try dragging it again.";
        }
        finally
        {
            if (path != null)
            {
                try { File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (gesture == drag) EndGesture();
        }
    }

    internal static string? ImageExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0xff, 0xd8, 0xff })) return ".jpg";
        if (bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a })) return ".png";
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return ".gif";
        return null;
    }

    private const string PreparingPixiv = "Preparing Pixiv image… Keep holding.";

    private void EndGesture()
    {
        ReleasePen();
        if (gesture is not { } drag) return;
        gesture = null;
        if (Message.Text == PreparingPixiv) ShowState();
        drag.Lifetime.Cancel();
        drag.Lifetime.Dispose();
        if (visibleTiles.TryGetValue(drag.Index, out var tile) && tile.Card.IsMouseCaptured)
            tile.Card.ReleaseMouseCapture();
    }

    private void ReleaseTile(int index)
    {
        var tile = visibleTiles[index];
        visibleTiles.Remove(index);
        RemoveTile(tile);
    }

    private void RemoveTile(Tile tile)
    {
        tile.Lifetime.Cancel();
        tile.Lifetime.Dispose();
        Cards.Children.Remove(tile.Card);
    }

    private void ClearTiles()
    {
        foreach (int index in visibleTiles.Keys.ToArray()) ReleaseTile(index);
    }

    private void EditSources()
    {
        var dialog = new ArtworkSourcesDialog(configured, rule34Access);
        FeedPalette.Apply(dialog.Resources, feedColor);
        dialog.RememberKey.IsChecked = rememberKey;
        dialog.Owner = Window.GetWindow(this);
        if (dialog.ShowDialog() != true) return;
        bool remember = dialog.RememberKey.IsChecked == true;
        try
        {
            if (dialog.Selected.Any(source => source.NeedsRule34Access) ||
                configured.Any(source => source.NeedsRule34Access))
                settings.SaveRule34(dialog.Access, remember);
            settings.SaveArtworkWebsites(dialog.Selected.Select(source => source.Website).ToList());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Message.Text = "Could not save sources or API settings. Check your profile folder.";
            return;
        }
        rememberKey = remember;
        rule34Access = dialog.Access;
        configured = dialog.Selected.ToArray();
        if (SelectedTrend.HasValue && !configured.Any(source => source.NeedsRule34Access))
            AllFilter.IsChecked = true;
        else
            RestartFeed();
    }

    internal static void ShuffleBatch(List<Artwork> cards, int start, string? previousFirst)
    {
        // Leave previously displayed pages alone as more results arrive.
        for (int i = cards.Count - 1; i > start; i--)
        {
            int j = Random.Shared.Next(start, i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
        if (start == 0 && cards.Count > 1 && cards[0].Id == previousFirst)
        {
            int other = Random.Shared.Next(1, cards.Count);
            (cards[0], cards[other]) = (cards[other], cards[0]);
        }
    }

    private void ChooseFocus(ReferenceFocus focus)
    {
        // A second click mixes the first results without changing the feed's sort mode.
        ApplyOptions(reshuffle: options.Focus == focus, focus: focus);
    }

    private void ApplyOptions(bool reshuffle = false, ReferenceFocus? focus = null)
    {
        var tags = FeedOptions.SearchTags(TagBox.Text, ExcludeBox.Text);
        if (tags.Excluded != savedExclusions && configured.Any(source => source.NeedsRule34Access))
        {
            try
            {
                settings.SaveExcludedTags(tags.Excluded);
                savedExclusions = tags.Excluded;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Message.Text = "Could not save excluded tags. Check your profile folder.";
                return;
            }
        }
        var next = new FeedOptions(RandomFilter.IsChecked == true,
            tags.Query, VideosOnly.IsChecked == true, HideAi.IsChecked == true,
            focus ?? options.Focus);
        bool changed = next != options || SelectedTrend != trendingAt?.Range;
        TagBox.Text = tags.Included;
        ExcludeBox.Text = tags.Excluded;
        options = next;
        if (changed || reshuffle) RestartFeed(shuffleFirst: reshuffle && !changed);
        DismissHeader();
    }

    private void UpdateFilterVisibility()
    {
        if (FilterToggle.IsChecked != true)
        {
            CancelHints();
            TrendPicker.IsChecked = false;
        }
        Filters.Visibility = FilterToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectSources()
    {
        bool supported = configured.Any(source => source.NeedsRule34Access);
        bool hasVideo = configured.Any(s => s.SupportsVideo);
        FilterToggle.Visibility = configured.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReferenceRow.Visibility = TrendPicker.Visibility = TagRow.Visibility = ExcludeRow.Visibility =
            supported ? Visibility.Visible : Visibility.Collapsed;
        VideosOnly.Visibility = hasVideo ? Visibility.Visible : Visibility.Collapsed;
        if (!supported) { TagBox.Clear(); ExcludeBox.Clear(); }
        else if (string.IsNullOrEmpty(options.Tags) && savedExclusions.Length > 0)
        {
            // Restore exclusions on startup or when the tag source is added back.
            ExcludeBox.Text = savedExclusions;
            options = options with { Tags = FeedOptions.SearchTags("", savedExclusions).Query };
        }
        if (!hasVideo) VideosOnly.IsChecked = false;
        if (configured.Count == 0) FilterToggle.IsChecked = false;
        options = new(RandomFilter.IsChecked == true, supported ? options.Tags ?? "" : "",
            VideosOnly.IsChecked == true, HideAi.IsChecked == true, supported ? options.Focus : ReferenceFocus.None);
        RollDice.Visibility = options.Shuffle ? Visibility.Visible : Visibility.Collapsed;
        ClearFocus.Visibility = options.Focus == ReferenceFocus.None ? Visibility.Collapsed : Visibility.Visible;
        PoseFilter.IsChecked = options.Focus == ReferenceFocus.Poses;
        IntenseFilter.IsChecked = options.Focus == ReferenceFocus.Intense;
        AngleFilter.IsChecked = options.Focus == ReferenceFocus.Angles;
        CompositionFilter.IsChecked = options.Focus == ReferenceFocus.Composition;
        trendingAt = supported && SelectedTrend is { } range ? new TrendWindow(DateTimeOffset.UtcNow, range) : null;
        string trendLabel = trendingAt is { } window ? $"Trending · {window.Label}" : "Trending";
        TrendPicker.Content = trendLabel + "  ▾";
        TrendPicker.SetResourceReference(ForegroundProperty, trendingAt != null ? "Accent" : "FilterText");
        string title = trendingAt.HasValue ? trendLabel : options.Shuffle ? "Random" : "Artwork";
        if (options.Focus != ReferenceFocus.None)
            title = title == "Artwork" ? options.Focus.ToString() : title + " / " + options.Focus;
        FeedTitle.Text = title + (options.VideosOnly ? " / Videos" : "") +
            (options.Tags.Length > 0 ? " / " + options.Tags : "");
        if (options.Focus != ReferenceFocus.None || options.HideAi || trendingAt.HasValue || options.Shuffle || options.VideosOnly || options.Tags.Length > 0)
            FilterGlyph.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
        else FilterGlyph.Fill = null;
        UpdateFilterVisibility();
        sources.Clear();
        // Remembered exclusions alone should not hide the other sites in a mixed feed.
        bool hasIncludedTags = options.Tags.Length > 0 && !options.Tags.StartsWith('-');
        foreach (var source in configured)
        {
            if ((trendingAt != null || hasIncludedTags || options.Focus != ReferenceFocus.None) && !source.NeedsRule34Access) continue;
            if (options.VideosOnly && !source.SupportsVideo) continue;
            sources.Add(new SourceCursor(source));
        }
    }

    private void RestartFeed(bool shuffleFirst = false)
    {
        bool wasActive = activeRun != null;
        SetActive(false);
        shuffleFirstBatch = shuffleFirst;
        SelectSources();
        positions.Clear();
        if (items.Count > 0) previousFirstId = items[0].Id;
        items.Clear();
        keys.Clear();
        layoutWidth = 0;
        paused = false;
        Scroller.ScrollToTop();
        if (wasActive) SetActive(true);
    }

    private static bool IsPreviewError(Exception error) => error is HttpRequestException or IOException or
        OperationCanceledException or NotSupportedException or ArgumentException or FormatException or
        System.Runtime.InteropServices.COMException;

    internal int LoadedArtworkCount => items.Count;
    internal int LoadedMuseumCount => items.Select(item => item.Museum).Distinct().Count();
    internal int LoadedThumbnailCount => visibleTiles.Values.Count(tile =>
        tile.Card.Child is Image { Source: not null });

    public void Dispose()
    {
        SetActive(false);
        hideHeader.Stop();
        CancelHints();
        disposed = true;
        api.Dispose();
        images.Dispose();
    }
}
