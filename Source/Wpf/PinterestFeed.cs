using System.Text.Json;

namespace PinPure;

// Snapshot the pins already displayed in the user's open WebView. Never navigate,
// forward credentials, or request additional Pinterest pages in the background.
internal static class PinterestFeed
{
    internal const string Snapshot = """
        (() => {
          if (location.protocol !== 'https:' || !/(^|\.)pinterest\.com$/i.test(location.hostname)) return [];
          const pins = new Map();
          for (const img of document.images) {
            if (!img.complete || img.naturalWidth < 100 || img.naturalHeight < 100) continue;
            const card = img.closest('[data-test-id="pin"],[data-grid-item]');
            const link = img.closest('a[href*="/pin/"]') || card?.querySelector('a[href*="/pin/"]');
            const id = link?.pathname?.match(/^\/pin\/(\d{1,24})\/?$/)?.[1];
            const src = img.currentSrc || img.src;
            if (id && /^https:\/\/i\.pinimg\.com\//i.test(src) && !pins.has(id)) {
              pins.set(id,[id, src, img.naturalWidth, img.naturalHeight]);
              if (pins.size === 250) break;
            }
          }
          return [...pins.values()];
        })()
        """;

    internal static IReadOnlyList<Artwork> Parse(string data)
    {
        if (data.Length > 1_000_000) return [];
        using var json = JsonDocument.Parse(data);
        if (json.RootElement.ValueKind != JsonValueKind.Array) return [];
        var cards = new List<Artwork>();
        foreach (var row in json.RootElement.EnumerateArray().Take(250))
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 4 ||
                row[0].ValueKind != JsonValueKind.String || row[1].ValueKind != JsonValueKind.String ||
                row[0].GetString() is not { Length: > 0 and <= 24 } id || !id.All(char.IsAsciiDigit) ||
                PinTransfer.PinUri(row[1].GetString()) is not { IdnHost: "i.pinimg.com" } preview ||
                !SyndicatedArtwork.IsImageAddress(preview) ||
                row[2].ValueKind != JsonValueKind.Number || row[3].ValueKind != JsonValueKind.Number ||
                !row[2].TryGetInt32(out var width) || !row[3].TryGetInt32(out var height) ||
                width < 100 || height < 100) continue;
            cards.Add(new("pin:" + id, "", "Pinterest", new Uri($"https://www.pinterest.com/pin/{id}/"),
                preview, PinTransfer.Original(preview), Math.Clamp((double)height / width, .45, 1.9)));
        }
        return cards.DistinctBy(a => a.Id).ToArray();
    }

    internal static async Task<IReadOnlyList<Artwork>> Read(BrowserController? browser, CancellationToken token)
    {
        if (browser == null) return [];
        bool suspended = false;
        try
        {
            if (browser.View.CoreWebView2 is not { } core || browser.View.Source is not { Scheme: "https" } page ||
                !BrowserController.PinterestHost(page.IdnHost)) return [];
            suspended = core.IsSuspended;
            if (suspended) core.Resume();
            return Parse(await core.ExecuteScriptAsync(Snapshot).WaitAsync(TimeSpan.FromSeconds(4), token));
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or
            JsonException or TimeoutException) { return []; }
        finally
        {
            if (suspended) browser.ScheduleSleep();
        }
    }
}
