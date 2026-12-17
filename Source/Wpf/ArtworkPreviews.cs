using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace PinPure;

// Requests and the hot cache belong to the feed dispatcher. Only decoding runs on a worker.
internal sealed class ArtworkPreviews(HttpClient images)
{
    private const int Budget = 20 * 1024 * 1024;
    private readonly SemaphoreSlim slots = new(6);
    private readonly Dictionary<Uri, Request> pending = [];
    private readonly Dictionary<Uri, Entry> recent = [];
    private int bytesHeld;
    private long sequence;

    private sealed record Entry(BitmapSource Image, int Cost)
    {
        public long LastUse;
    }

    private sealed class Request
    {
        public readonly CancellationTokenSource Lifetime = new();
        public readonly Task<BitmapSource> Result;
        public int Readers;

        public Request(ArtworkPreviews owner, Artwork art) => Result = owner.Load(art, Lifetime.Token);
    }

    internal void Clear()
    {
        recent.Clear();
        bytesHeld = 0;
        foreach (var request in pending.Values.ToArray()) request.Lifetime.Cancel();
        pending.Clear();
    }

    internal async Task<BitmapSource> Get(Artwork art, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var uri = art.Preview;
        if (recent.TryGetValue(uri, out var hit))
        {
            hit.LastUse = ++sequence;
            return hit.Image;
        }
        if (!pending.TryGetValue(uri, out var request))
        {
            request = new Request(this, art);
            pending.Add(uri, request);
        }
        // Preview requests can share a transfer and cancel independently.
        request.Readers++;
        try { return await request.Result.WaitAsync(token); }
        finally
        {
            if (--request.Readers == 0)
            {
                if (pending.GetValueOrDefault(uri) == request) pending.Remove(uri);
                if (!request.Result.IsCompleted) request.Lifetime.Cancel();
                request.Lifetime.Dispose();
            }
        }
    }

    private async Task<BitmapSource> Load(Artwork art, CancellationToken token)
    {
        await slots.WaitAsync(token);
        try
        {
            byte[] bytes = PixivSource.IsPixiv(art)
                ? await PixivSource.DownloadPreview(images, art, token)
                : await images.GetByteArrayAsync(art.Preview, token);
            var result = await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes, writable: false);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 360;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }, token);
            token.ThrowIfCancellationRequested();
            long cost = bytes.Length + (long)result.PixelWidth * result.PixelHeight * 4;
            if (cost <= Budget / 8)
            {
                while (bytesHeld + cost > Budget || recent.Count >= 64)
                {
                    var oldest = recent.MinBy(entry => entry.Value.LastUse);
                    recent.Remove(oldest.Key);
                    bytesHeld -= oldest.Value.Cost;
                }
                recent.Add(art.Preview, new(result, (int)cost) { LastUse = ++sequence });
                bytesHeld += (int)cost;
            }
            return result;
        }
        finally { slots.Release(); }
    }
}
