using System.Windows;
using Microsoft.Web.WebView2.Wpf;

namespace PinPure;

public partial class ArtworkFeed
{
    private Artwork? playing;
    private WebView2? playerView;

    internal async Task PlayVideo(Artwork artwork)
    {
        if (activeRun == null || artwork.Video is not { } video ||
            !SyndicatedArtwork.IsFeedAddress(video) || !SyndicatedArtwork.IsVideoAddress(video)) return;
        DismissHeader();
        StopVideo();
        playing = artwork;
        Player.Visibility = Visibility.Visible;
        var view = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(16, 17, 20),
            CreationProperties = new() { UserDataFolder = settings.BrowserProfile }
        };
        playerView = view;
        PlayerHost.Content = view;
        try
        {
            await view.EnsureCoreWebView2Async();
            if (view != playerView) return;
            var core = view.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.WebMessageReceived += (_, e) =>
            {
                if (view != playerView || e.Source != "about:blank") return;
                // Only fixed commands from the local player. Never launch a URL from a message.
                if (e.WebMessageAsJson == "\"back\"")
                    Dispatcher.InvokeAsync(() => { if (view == playerView) StopVideo(); });
                else if (e.WebMessageAsJson == "\"source\"")
                    Program.Launch(artwork.Page.AbsoluteUri)?.Dispose();
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            // NavigateToString issues the initial internal navigation. Block subsequent page navigation.
            bool initialDocument = true;
            core.NavigationStarting += (_, e) =>
            {
                e.Cancel = !initialDocument;
                initialDocument = false;
            };
            core.NavigateToString(VideoDocument(video, feedColor));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or
            System.Runtime.InteropServices.COMException or Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
        {
            if (view != playerView) return;
            StopVideo();
            Message.Text = "Video player unavailable. Right-click the card to open its source.";
        }
    }

    internal static string VideoDocument(Uri video, string color) => $$"""
        <!doctype html><meta charset="utf-8">
        <meta name="referrer" content="no-referrer">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; media-src https:; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
        <style>
          body { margin:0; background:#101114; color:#ddd; font:13px "Segoe UI"; display:grid;
                 place-items:center; height:100vh; overflow:hidden }
          video { width:100%; height:100vh; object-fit:contain }
          p { padding:15px; text-align:center }
          nav { position:fixed; inset:0 0 auto; display:flex; justify-content:space-between;
                padding:7px; background:linear-gradient(#0009,transparent); opacity:0;
                pointer-events:none; transition:opacity 130ms }
          .shown nav, video[hidden] ~ nav { opacity:1; pointer-events:auto }
          button { background:#1b1e24e6; color:#eee; border:1px solid #ffffff22; border-radius:8px;
                   padding:5px 10px; cursor:pointer; font:600 12px "Segoe UI" }
          #back, button:hover { color:{{FeedPalette.Hex(color)}} }
          @media (prefers-reduced-motion:reduce) { nav { transition:none } }
        </style>
        <video muted autoplay loop playsinline src="{{System.Net.WebUtility.HtmlEncode(video.AbsoluteUri)}}"
               onerror="this.hidden=true;document.querySelector('p').hidden=false"></video>
        <p hidden>Can't play this video. Use Source to open the original post.</p>
        <nav><button id="back">Back</button><button id="source">Source</button></nav>
        <script>
          const v = document.querySelector('video');
          function controls(show) {
            if (show === v.controls && document.body.classList.contains('shown') === show) return;
            v.controls = show;
            document.body.classList.toggle('shown', show);
          }
          const root = document.documentElement;
          root.onpointerenter = root.onpointermove = root.onpointerdown = () => controls(true);
          root.onpointerleave = root.onpointercancel = window.onblur = () => controls(false);
          document.onkeydown = e => {
            if (e.key === 'Escape') window.chrome.webview.postMessage('back');
            else controls(true);
          };
          for (const button of document.querySelectorAll('button')) {
            button.onfocus = () => controls(true);
            button.onclick = () => window.chrome.webview.postMessage(button.id);
          }
          controls(root.matches(':hover'));
        </script>
        """;

    internal void StopVideo()
    {
        if (playing == null) return;
        playing = null;
        var view = playerView;
        playerView = null;
        PlayerHost.Content = null;
        Player.Visibility = Visibility.Collapsed;
        view?.Dispose();
    }
}
