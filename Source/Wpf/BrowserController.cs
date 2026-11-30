using System.IO;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PinPure;

internal sealed class BrowserController : IDisposable
{
    public static readonly Uri Pinterest = new("https://www.pinterest.com/");
    private readonly DispatcherTimer sleep = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer timeout = new() { Interval = TimeSpan.FromSeconds(12) };
    private Task? initialization;
    private bool visible, disposed, showNavigation, pending = true;
    private int request;
    private readonly bool offlinePage;

    public BrowserController(string profile, bool offline = false)
    {
        offlinePage = offline;
        View = new()
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(21, 23, 27),
            ZoomFactor = 0.35,
            CreationProperties = new() { UserDataFolder = profile }
        };
        sleep.Tick += async (_, _) =>
        {
            sleep.Stop();
            var core = View.CoreWebView2;
            if (core == null || visible) return;
            try
            {
                await core.TrySuspendAsync();
                if (!disposed && visible && core.IsSuspended) core.Resume();
            }
            catch (InvalidOperationException) { }
            catch (System.Runtime.InteropServices.COMException) { }
        };
        timeout.Tick += (_, _) =>
        {
            timeout.Stop();
            Notice?.Invoke("This page is taking longer than usual.", true, true);
        };
    }

    public WebView2 View { get; }
    public Uri RequestedPage { get; private set; } = Pinterest;
    public event Action<string?, bool, bool>? Notice;
    public event Action<string, string>? Message;
    public event Action<bool>? NavigationFinished;

    public void Back() { if (View.CanGoBack) View.GoBack(); }
    public static bool PinterestHost(string host) => host.Equals("pinterest.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".pinterest.com", StringComparison.OrdinalIgnoreCase);

    public async Task SetActive(bool active)
    {
        if (disposed || visible == active) return;
        visible = active;
        if (!active) { sleep.Start(); return; }
        sleep.Stop();
        if (View.CoreWebView2 is { IsSuspended: true } core) core.Resume();
        if (pending) await Navigate(RequestedPage);
    }

    public async Task Navigate(Uri uri)
    {
        RequestedPage = uri;
        pending = true;
        if (!visible || disposed) return;
        int current = ++request;
        Notice?.Invoke("Loading " + uri.Host + "...", false, false);
        try
        {
            await (initialization ??= Initialize());
            if (disposed || request != current || !visible) return;
            timeout.Stop();
            timeout.Start();
            var core = View.CoreWebView2;
            if (core.IsSuspended) core.Resume();
            if (offlinePage) core.NavigateToString("<!doctype html><title>PinPure comparison</title><main>Reference board browser fixture</main>");
            else core.Navigate(uri.AbsoluteUri);
            pending = false;
        }
        catch (Exception) when (!disposed)
        {
            initialization = null;
            Notice?.Invoke("The browser could not open.", true, false);
        }
        catch (Exception) when (disposed) { }
    }

    private async Task Initialize()
    {
        await View.EnsureCoreWebView2Async();
        if (disposed) return;
        var core = View.CoreWebView2;
        core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
        core.Settings.IsStatusBarEnabled = false;
        using var script = new StreamReader(UiAssets.Open("Pinterest.js"));
        await core.AddScriptToExecuteOnDocumentCreatedAsync(await script.ReadToEndAsync());
        try { await core.CallDevToolsProtocolMethodAsync("Emulation.setAutoDarkModeOverride", "{\"enabled\":true}"); }
        catch (System.Runtime.InteropServices.COMException) { }

        core.WebMessageReceived += (_, e) => Message?.Invoke(e.Source, e.WebMessageAsJson);
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var url) && url.Scheme == "https")
                core.Navigate(url.AbsoluteUri);
        };
        View.NavigationStarting += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                View.ZoomFactor = PinterestHost(uri.Host) ? 0.35 : 1;
        };
        View.NavigationCompleted += async (_, e) =>
        {
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
            timeout.Stop();
            Notice?.Invoke(e.IsSuccess ? null : "The page did not load.", !e.IsSuccess, false);
            if (e.IsSuccess) await SetNavigation(showNavigation);
            NavigationFinished?.Invoke(e.IsSuccess);
        };
    }

    public async Task SetNavigation(bool show)
    {
        showNavigation = show;
        if (View.CoreWebView2 == null || View.Source is not { } source || !PinterestHost(source.Host)) return;
        string value = show ? "true" : "false";
        await Execute("window.dispatchEvent(new CustomEvent('pureref-pinterest-navigation',{detail:" + value + "}));");
    }

    public async Task Execute(string javascript)
    {
        if (disposed || View.CoreWebView2 == null) return;
        try { await View.ExecuteScriptAsync(javascript); }
        catch (InvalidOperationException) { }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    public void Dispose()
    {
        disposed = true;
        sleep.Stop();
        timeout.Stop();
        View.Dispose();
    }
}
