using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace PinPure;

internal static class SyndicatedArtwork
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace Media = "http://search.yahoo.com/mrss/";

    internal static bool IsFeedAddress(Uri uri) =>
        uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.HostNameType == UriHostNameType.Dns && uri.IdnHost.Contains('.') &&
        !uri.IdnHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase) &&
        !uri.IdnHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

    internal static bool IsImageAddress(Uri uri) => Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is
        ".jpg" or ".jpeg" or ".png" or ".gif";

    internal static bool IsVideoAddress(Uri uri) =>
        Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is ".mp4" or ".webm";

    private static Uri? FirstVideo(Uri feed, IEnumerable<string?> urls) => urls
        .Select(address => Resolve(feed, address, imageOnly: false))
        .FirstOrDefault(link => link != null && IsVideoAddress(link));

    internal static async Task<ArtworkPage> Fetch(HttpClient client, Uri uri, CancellationToken token)
    {
        using var response = await client.GetAsync(uri, token);
        response.EnsureSuccessStatusCode();
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(token);
        using var stream = new MemoryStream(bytes, writable: false);
        var media = response.Content.Headers.ContentType?.MediaType;
        if (media?.EndsWith("json", StringComparison.OrdinalIgnoreCase) == true ||
            uri.AbsolutePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            using var json = JsonDocument.Parse(stream);
            return ParseJson(uri, json.RootElement);
        }
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4_000_000
            });
            return ParseXml(uri, XDocument.Load(reader));
        }
        catch (XmlException error) { throw new InvalidDataException("Use a direct RSS, Atom, or JSON Feed URL.", error); }
    }

    internal static ArtworkPage ParseJson(Uri uri, JsonElement root)
    {
        if (String(root, "version")?.StartsWith("https://jsonfeed.org/version/", StringComparison.Ordinal) != true ||
            Property(root, "items") is not { ValueKind: JsonValueKind.Array } items)
            throw new InvalidDataException("This address did not return a JSON Feed.");
        var cards = new List<Artwork>();
        foreach (var item in items.EnumerateArray().Take(300))
        {
            string? image = String(item, "image");
            if (Resolve(uri, image, imageOnly: true) == null &&
                Property(item, "attachments") is { ValueKind: JsonValueKind.Array } attachments)
                image = attachments.EnumerateArray()
                    .Where(value => String(value, "mime_type")?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true)
                    .Select(value => String(value, "url")).FirstOrDefault(url => Resolve(uri, url, imageOnly: true) != null);
            var video = Property(item, "attachments") is { ValueKind: JsonValueKind.Array } files
                ? FirstVideo(uri, files.EnumerateArray().Select(file => String(file, "url"))) : null;
            bool ai = Property(item, "tags") is { ValueKind: JsonValueKind.Array } tags &&
                tags.EnumerateArray().Any(t => t.ValueKind == JsonValueKind.String && FeedOptions.AiLabel(t.GetString()));
            Add(cards, uri, String(item, "id"), String(item, "title"), String(item, "url"), image, video, ai);
        }
        return Finish(uri, String(root, "next_url"), cards);
    }

    internal static ArtworkPage ParseXml(Uri uri, XDocument document)
    {
        var root = document.Root;
        if (root?.Name != "rss" && root?.Name != Atom + "feed")
            throw new InvalidDataException("This address did not return RSS or Atom.");
        bool atom = root.Name == Atom + "feed";
        var channel = atom ? root : root.Element("channel");
        if (channel == null) throw new InvalidDataException("The RSS feed has no channel.");
        var cards = new List<Artwork>();
        foreach (var entry in channel.Elements(atom ? Atom + "entry" : "item").Take(300))
        {
            string? image = entry.Descendants(Media + "content").Concat(entry.Descendants(Media + "thumbnail"))
                .Select(element => (string?)element.Attribute("url"))
                .FirstOrDefault(url => Resolve(uri, url, imageOnly: true) != null);
            if (image == null)
                image = entry.Elements(atom ? Atom + "link" : "enclosure")
                    .Where(element => (!atom || (string?)element.Attribute("rel") == "enclosure") &&
                        ((string?)element.Attribute("type"))?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true)
                    .Select(element => (string?)element.Attribute(atom ? "href" : "url"))
                    .FirstOrDefault(url => Resolve(uri, url, imageOnly: true) != null);
            var video = FirstVideo(uri, entry.Descendants(Media + "content").Select(e => (string?)e.Attribute("url"))
                .Concat(entry.Elements(atom ? Atom + "link" : "enclosure")
                    .Where(e => !atom || (string?)e.Attribute("rel") == "enclosure")
                    .Select(e => (string?)e.Attribute(atom ? "href" : "url"))));
            string? link = atom
                ? (string?)entry.Elements(Atom + "link").FirstOrDefault(e => (string?)e.Attribute("rel") is null or "alternate")?.Attribute("href")
                : entry.Element("link")?.Value;
            bool ai = entry.Elements(atom ? Atom + "category" : "category")
                .Any(c => FeedOptions.AiLabel(atom ? (string?)c.Attribute("term") : c.Value));
            Add(cards, uri, entry.Element(atom ? Atom + "id" : "guid")?.Value,
                entry.Element(atom ? Atom + "title" : "title")?.Value, link, image, video, ai);
        }

        string? next = (string?)channel.Elements(Atom + "link")
            .FirstOrDefault(element => (string?)element.Attribute("rel") == "next")?.Attribute("href");
        return Finish(uri, next, cards);
    }

    private static ArtworkPage Finish(Uri uri, string? nextAddress, List<Artwork> cards)
    {
        var next = Resolve(uri, nextAddress, imageOnly: false);
        if (next == uri) next = null;
        return new ArtworkPage(cards, next != null, next);
    }

    private static void Add(List<Artwork> cards, Uri feed, string? id, string? title, string? page, string? imageAddress, Uri? video, bool ai)
    {
        var image = Resolve(feed, imageAddress, imageOnly: true) ?? video;
        if (image == null) return;
        title = string.IsNullOrWhiteSpace(title) ? feed.IdnHost : title.Trim();
        cards.Add(new Artwork($"{feed.IdnHost}:{id ?? image.AbsoluteUri}", title[..Math.Min(title.Length, 250)],
            feed.IdnHost, Resolve(feed, page, imageOnly: false) ?? feed, image, image, video == null ? 0.8 : 0.65, video, AiCategory: ai));
    }

    private static Uri? Resolve(Uri origin, string? address, bool imageOnly)
    {
        if (string.IsNullOrWhiteSpace(address) || !Uri.TryCreate(origin, address, out var uri) ||
            !IsFeedAddress(uri) || uri.IdnHost != origin.IdnHost || (imageOnly && !IsImageAddress(uri))) return null;
        return uri;
    }

    private static JsonElement Property(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var found) ? found : default;

    private static string? String(JsonElement value, string key) =>
        Property(value, key) is { ValueKind: JsonValueKind.String } found ? found.GetString() : null;
}
