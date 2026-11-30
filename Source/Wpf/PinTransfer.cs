using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PinPure;

internal sealed class PinTransfer : IDisposable
{
    private readonly Window window;
    private readonly BrowserController browser;
    private readonly string images;
    private readonly Action<string> status;
    private readonly HttpClient http = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = 20 * 1024 * 1024
    };
    private readonly DispatcherTimer cursor = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, Task<Uri>> probes = new();
    private Window? label;
    private bool downloading, pendingRight, disposed;
    private int dragButton;

    public PinTransfer(Window window, BrowserController browser, string images, Action<string> status)
    {
        this.window = window;
        this.browser = browser;
        this.images = images;
        this.status = status;
        browser.Message += Receive;
        window.QueryContinueDrag += (_, e) =>
        {
            if (dragButton == 0) return;
            bool held = dragButton == 2 ? PureRefDock.IsRightButtonDown() : PureRefDock.IsLeftButtonDown();
            e.Action = e.EscapePressed ? DragAction.Cancel : held ? DragAction.Continue : DragAction.Drop;
            e.Handled = true;
        };
        cursor.Tick += (_, _) =>
        {
            if (label?.IsVisible != true) return;
            if (PureRefDock.IsRightButtonDown()) PureRefDock.MoveDragLabel(new WindowInteropHelper(label).Handle);
            else { cursor.Stop(); label.Hide(); }
        };
        window.GiveFeedback += (_, _) =>
        {
            if (dragButton == 2 && label?.IsVisible == true)
                PureRefDock.MoveDragLabel(new WindowInteropHelper(label).Handle);
        };
    }

    internal static Uri? PinUri(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.Host == "pinimg.com" || uri.Host.EndsWith(".pinimg.com", StringComparison.OrdinalIgnoreCase)) ? uri : null;

    internal static Uri Original(Uri preview)
    {
        string path = Regex.Replace(preview.AbsolutePath,
            @"^/\d+x\d*(?:_RS)?/(?=(?:[a-f0-9]{2}/){3}[a-f0-9]{32}\.[a-z0-9]+$)",
            "/originals/", RegexOptions.IgnoreCase);
        return path == preview.AbsolutePath ? preview : new UriBuilder(preview) { Path = path }.Uri;
    }

    private async void Receive(string origin, string json)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var source) || source.Scheme != "https" ||
            !BrowserController.PinterestHost(source.Host)) return;
        try
        {
            using var payload = JsonDocument.Parse(json);
            if (payload.RootElement.ValueKind != JsonValueKind.Object ||
                !payload.RootElement.TryGetProperty("url", out var address) || address.ValueKind != JsonValueKind.String ||
                !payload.RootElement.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String ||
                PinUri(address.GetString()) is not { } uri) return;
            switch (action.GetString())
            {
                case "drag-pin-file": await DownloadAndDrag(uri); break;
                case "prepare-pin-image-link": await PreferOriginal(uri); break;
                case "copy-pin-link": await CopyOrDrag(uri, false); break;
                case "drag-pin-image-link": await CopyOrDrag(uri, true); break;
            }
        }
        catch (Exception) when (disposed) { }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        { status("Could not transfer the Pinterest image."); }
    }

    private Task<Uri> PreferOriginal(Uri uri)
    {
        if (probes.TryGetValue(uri.AbsoluteUri, out var task)) return task;
        if (probes.Count >= 64) probes.Clear();
        return probes[uri.AbsoluteUri] = Probe(uri);
    }

    private async Task<Uri> Probe(Uri preview)
    {
        var original = Original(preview);
        if (preview == original) return preview;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(850);
            using var request = new HttpRequestMessage(HttpMethod.Head, original);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.IsSuccessStatusCode &&
                response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true) return original;
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) { }
        return preview;
    }

    private async Task CopyOrDrag(Uri preview, bool drag)
    {
        if (drag && (pendingRight || dragButton != 0)) return;
        if (drag) pendingRight = true;
        try
        {
            string url = (await PreferOriginal(preview)).AbsoluteUri;
            if (disposed) return;
            if (!drag || !window.IsVisible || !PureRefDock.IsRightButtonDown())
            {
                Clipboard.SetText(url);
                status("Pinterest image link copied.");
                if (window.IsVisible && PureRefDock.IsRightButtonDown()) ShowLabel(url);
                return;
            }
            ShowLabel(url);
            Drag(LinkDrop(url), 2, DragDropEffects.Copy | DragDropEffects.Link);
        }
        finally
        {
            if (drag)
            {
                pendingRight = false;
                cursor.Stop();
                if (!disposed) label?.Hide();
                await FinishGesture();
            }
        }
    }

    internal static DataObject LinkDrop(string url)
    {
        var data = new DataObject(DataFormats.UnicodeText, url);
        data.SetData("UniformResourceLocatorW", new MemoryStream(Encoding.Unicode.GetBytes(url + '\0')));
        data.SetData("UniformResourceLocator", new MemoryStream(Encoding.ASCII.GetBytes(url + '\0')));
        data.SetData("text/uri-list", new MemoryStream(Encoding.UTF8.GetBytes(url + "\r\n")));
        return data;
    }

    private void ShowLabel(string uri)
    {
        if (label == null)
        {
            label = UiAssets.Dialog("DragLabel.xaml");
            label.SourceInitialized += (_, _) => PureRefDock.MakeDragLabelClickThrough(new WindowInteropHelper(label).Handle);
        }
        ((TextBlock)label.FindName("PinUrl")).Text = uri;
        label.Show();
        PureRefDock.MoveDragLabel(new WindowInteropHelper(label).Handle);
        cursor.Start();
    }

    private async Task DownloadAndDrag(Uri uri)
    {
        if (downloading || dragButton != 0 || !PureRefDock.IsLeftButtonDown()) return;
        downloading = true;
        string? file = null;
        try
        {
            byte[] bytes = await http.GetByteArrayAsync(uri, lifetime.Token);
            if (disposed || !window.IsVisible || !PureRefDock.IsLeftButtonDown() || dragButton != 0) return;
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand).Frames[0];
            file = Save(bitmap);
            if (PureRefDock.IsLeftButtonDown() && DragFile(file, 1) != DragDropEffects.None) file = null;
        }
        catch (Exception) when (disposed) { }
        catch (Exception) { status("Could not drag the pin. Copy the image and use Stage copied image."); }
        finally
        {
            downloading = false;
            if (file != null) File.Delete(file);
            await FinishGesture();
        }
    }

    public string Save(BitmapSource bitmap)
    {
        if ((long)bitmap.PixelWidth * bitmap.PixelHeight > 24_000_000) throw new InvalidOperationException("This image is too large to stage for dragging.");
        Directory.CreateDirectory(images);
        var path = Path.Combine(images, Guid.NewGuid().ToString("N") + ".png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    public DragDropEffects DragFile(string path, int button = 0) =>
        Drag(new DataObject(DataFormats.FileDrop, new[] { path }), button, DragDropEffects.Copy);

    private DragDropEffects Drag(DataObject data, int button, DragDropEffects effects)
    {
        dragButton = button;
        try { return DragDrop.DoDragDrop(window, data, effects); }
        finally { dragButton = 0; }
    }

    private Task FinishGesture() => browser.Execute("window.dispatchEvent(new Event('pinpure-finish-file-drag'));");

    public void Dispose()
    {
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        browser.Message -= Receive;
        http.Dispose();
        cursor.Stop();
        label?.Close();
    }
}
