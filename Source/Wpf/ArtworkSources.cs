using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PinPure;

internal enum TrendRange { Week, Month, Year }

internal readonly record struct TrendWindow(DateTimeOffset End, TrendRange Range)
{
    public DateTimeOffset Start => Range switch
    {
        TrendRange.Month => End.AddMonths(-1),
        TrendRange.Year => End.AddYears(-1),
        _ => End.AddDays(-7)
    };
    public string Label => Range switch
    {
        TrendRange.Month => "1 mo",
        TrendRange.Year => "1 yr",
        _ => "7d"
    };
}

internal sealed record Artwork(string Id, string Title, string Museum, Uri Page, Uri Preview, Uri Image, double Aspect,
    Uri? Video = null, string? Tags = null, bool AiCategory = false);

internal readonly record struct FeedOptions(bool Shuffle = false, string Tags = "", bool VideosOnly = false, bool HideAi = false,
    ReferenceFocus Focus = ReferenceFocus.None)
{
    public static string NormalizeTags(string? input) => string.Join(" ",
        (input ?? "").Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(tag => tag.Trim().ToLowerInvariant())
            .Where(tag => tag.Length > 0 && tag.IndexOfAny([':', '&', '=', '?', '/', '#']) < 0)
            .Distinct(StringComparer.OrdinalIgnoreCase));

    public static (string Included, string Excluded, string Query) SearchTags(string input, string exclusions)
    {
        var terms = NormalizeTags(input).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var excluded = NormalizeTags(exclusions).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Concat(terms.Where(tag => tag.StartsWith('-')))
            .Select(tag => tag.TrimStart('-'))
            .Where(tag => tag.Length > 0)
            .Distinct().ToArray();
        var included = terms.Where(tag => !tag.StartsWith('-')).Except(excluded).ToArray();
        return (string.Join(" ", included), string.Join(" ", excluded),
            string.Join(" ", included.Concat(excluded.Select(tag => "-" + tag))));
    }

    public static bool AiLabel(string? label) => label?.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_') is
        "ai_generated" or "ai_assisted" or "ai_art" or "ai_generated_art" or "aiart" or "aigenerated" or "aiassisted";

    public bool Includes(Artwork item)
    {
        if ((VideosOnly && item.Video == null) || (HideAi && item.AiCategory)) return false;
        bool hasExclusions = Tags?.StartsWith('-') == true || Tags?.Contains(" -") == true;
        if (item.Tags == null || (!HideAi && !hasExclusions)) return true;
        var labels = item.Tags.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (HideAi && labels.Any(AiLabel)) return false;
        // Also check exact tags locally in case a source returns a post that matched an excluded tag.
        return !hasExclusions || !Tags!.Split(' ').Any(tag =>
            tag.StartsWith('-') && labels.Contains(tag[1..], StringComparer.OrdinalIgnoreCase));
    }

    public string Query(bool trending)
    {
        string sort = trending ? $"score:>={ArtworkSource.TrendingScore} sort:id:desc" : Shuffle ? "sort:random" : "";
        var tags = NormalizeTags(Tags);
        if (VideosOnly && !tags.Split(' ').Contains("video")) tags = (tags + " video").Trim();
        if (HideAi) tags = NormalizeTags(tags + " -ai_generated -ai_assisted");
        string query = string.Join(" ", new[] { tags, Focus.SearchGroup(), sort }.Where(term => term.Length > 0));
        return query.Length == 0 ? "" : "&tags=" + Uri.EscapeDataString(query);
    }
}
internal sealed record ArtworkPage(IReadOnlyList<Artwork> Items, bool HasMore, Uri? Next = null);
internal sealed record Rule34Access(string UserId, string ApiKey);
internal sealed class Rule34FeedException(string message) : Exception(message);

internal sealed class ArtworkSource(string name, string website, bool met, bool rule34 = false, Uri? feedAddress = null,
    PixivSource? pixiv = null)
{
    public static readonly ArtworkSource Met = new("The Metropolitan Museum of Art", "https://www.metmuseum.org/", true);
    public static readonly ArtworkSource Pinterest = new("Pinterest · open page", "https://www.pinterest.com/", false);
    public static readonly ArtworkSource Cleveland = new("Cleveland Museum of Art", "https://www.clevelandart.org/", false);
    public static readonly ArtworkSource Rule34 = new("Rule34", "https://rule34.xxx/index.php?page=post&s=list&tags=all", false, rule34: true);
    internal const int TrendingScore = 50;
    private const int MetPageSize = 8, ClevelandPageSize = 20;
    public string Name => name;
    public string Website => website;
    public bool NeedsRule34Access => rule34;
    public bool SupportsVideo => rule34 || feedAddress != null;
    public bool IsPixiv => pixiv != null;

    public static ArtworkSource? FromWebsite(string address)
    {
        var uri = FloatingControls.ParseWebsite(address);
        if (uri == null || !uri.IsDefaultPort) return null;
        if (BrowserController.PinterestHost(uri.IdnHost) &&
            Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is not (".rss" or ".xml" or ".atom" or ".json"))
            return Pinterest;
        return uri.IdnHost switch
        {
            "metmuseum.org" or "www.metmuseum.org" or "collectionapi.metmuseum.org" => Met,
            "clevelandart.org" or "www.clevelandart.org" or "openaccess-api.clevelandart.org" => Cleveland,
            "rule34.xxx" or "www.rule34.xxx" or "api.rule34.xxx" => Rule34,
            "pixiv.net" or "www.pixiv.net" => PixivSource.FromWebsite(uri),
            _ when SyndicatedArtwork.IsFeedAddress(uri) => new ArtworkSource(uri.IdnHost, uri.AbsoluteUri, false, feedAddress: uri),
            _ => null
        };
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client, string address, CancellationToken token) =>
        JsonDocument.Parse(await client.GetByteArrayAsync(address, token));

    public async Task<ArtworkPage> FetchAsync(HttpClient client, int page, CancellationToken token, Rule34Access? access = null, Uri? next = null, TrendWindow? trendingAt = null, FeedOptions options = default)
    {
        if (this == Pinterest) throw new InvalidOperationException("Pinterest uses the open browser page.");
        if (rule34)
        {
            var batch = await FetchRule34(client, page, access, token, trendingAt, options);
            return options.Focus.Filter(batch, rank: !options.Shuffle && trendingAt == null);
        }
        if (pixiv != null) return await pixiv.FetchAsync(client, page, token);
        if (feedAddress != null) return await SyndicatedArtwork.Fetch(client, next ?? feedAddress, token);
        if (!met)
        {
            using var json = await ReadAsync(client,
                $"https://openaccess-api.clevelandart.org/api/artworks/?cc0=1&has_image=1&type=Painting&title=landscape&limit={ClevelandPageSize}&skip={(page - 1) * ClevelandPageSize}", token);
            return ParseClevelandPage(json.RootElement, page);
        }

        const string endpoint = "https://collectionapi.metmuseum.org/public/collection/";
        using var results = await ReadAsync(client,
            $"{endpoint}v1.1/search?hasImages=true&title=true&q=landscape&departmentId=11&offset={(page - 1) * MetPageSize}&limit={MetPageSize}", token);
        var ids = Property(results.RootElement, "objectIDs");
        if (ids.ValueKind == JsonValueKind.Null || Number(results.RootElement, "total") == 0) return new([], false);
        if (ids.ValueKind != JsonValueKind.Array) throw new InvalidDataException("The Met returned an unexpected feed.");

        var items = new List<Artwork>(MetPageSize);
        foreach (var batch in ids.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.Number)
                     .Select(id => id.TryGetInt32(out int number) ? number : 0).Where(id => id > 0).Take(MetPageSize).Chunk(3))
        {
            var artworks = await Task.WhenAll(batch.Select(async id =>
            {
                try
                {
                    using var json = await ReadAsync(client, $"{endpoint}v1/objects/{id}", token);
                    return ParseMetArtwork(json.RootElement);
                }
                catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.NotFound)
                { return null; }
            }));
            items.AddRange(artworks.OfType<Artwork>());
        }
        return new(items, ids.GetArrayLength() != 0 && (long)page * MetPageSize < Number(results.RootElement, "total"));
    }

    private async Task<ArtworkPage> FetchRule34(HttpClient client, int page, Rule34Access? access, CancellationToken token, TrendWindow? trendingAt, FeedOptions options)
    {
        if (access == null) throw new Rule34FeedException("Enter your Rule34 user ID and API key in Sources, then click Save.");
        const int limit = 30;
        string filter = options.Query(trendingAt != null);
        string key = Uri.EscapeDataString(access.ApiKey);
        string user = Uri.EscapeDataString(access.UserId);
        // Each random request is a new sample, including for small tag searches.
        int offset = options.Shuffle ? 0 : page - 1;
        try
        {
            async Task<string> Request(bool json)
            {
                string format = json ? "&json=1" : "";
                using var response = await client.GetAsync(
                    $"https://api.rule34.xxx/index.php?page=dapi&s=post&q=index{format}&limit={limit}&pid={offset}{filter}&api_key={key}&user_id={user}", token);
                if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                    throw new Rule34FeedException("Rule34 is rate limiting requests. Wait a little before retrying.");
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                    throw new Rule34FeedException("Rule34 rejected the user ID or API key. Check the pair in Sources.");
                if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                    throw new Rule34FeedException("Rule34 blocked this API request (HTTP 403). Check the account’s API access.");
                if (!response.IsSuccessStatusCode)
                    throw new Rule34FeedException($"Rule34 returned HTTP {(int)response.StatusCode}. Try again later.");
                return await response.Content.ReadAsStringAsync(token);
            }

            // The JSON feed omits created_at. Only the XML feed supplies upload dates.
            if (trendingAt != null)
                return ParseRule34Reply(await Request(false), limit, trendingAt);

            var body = await Request(true);
            if (string.IsNullOrWhiteSpace(body))
            {
                await Task.Delay(1000, token);
                body = await Request(false);
                if (string.IsNullOrWhiteSpace(body))
                    throw new Rule34FeedException("Rule34 sent empty replies for both JSON and XML. Check API access in Account Options.");
            }
            return ParseRule34Reply(body, limit);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new Rule34FeedException("Rule34 took too long to answer. Try again."); }
        catch (HttpRequestException)
        { throw new Rule34FeedException("Could not connect to the Rule34 API. Try again."); }
    }

    internal ArtworkPage ParseRule34Reply(string body, int limit, TrendWindow? trendingAt = null)
    {
        string text = body.Trim().TrimStart('\uFEFF').TrimStart();
        if (text.Length == 0)
            throw new Rule34FeedException("Rule34 sent an empty reply. Retry in a minute.");
        if (text.StartsWith('<'))
        {
            if (text.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) || text.StartsWith("<posts", StringComparison.OrdinalIgnoreCase))
                return ParseRule34Xml(text, limit, trendingAt);
            throw new Rule34FeedException("Rule34 returned a web page. Check API access in your browser.");
        }
        try
        {
            using var json = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true });
            return ParseRule34(json.RootElement, limit, trendingAt);
        }
        catch (JsonException)
        {
            if (text[0] is not ('[' or '{'))
                throw new Rule34FeedException(Rule34Reason(text));
            throw new Rule34FeedException("Rule34 sent incomplete or malformed JSON. Retry in a minute.");
        }
    }

    private ArtworkPage ParseRule34Xml(string text, int limit, TrendWindow? trendingAt)
    {
        try
        {
            using var reader = System.Xml.XmlReader.Create(new StringReader(text),
                new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
            var root = System.Xml.Linq.XElement.Load(reader);
            if (root.Name != "posts" || (string?)root.Attribute("success") == "false")
                throw new Rule34FeedException(Rule34Reason((string?)root.Attribute("reason") ?? root.Value));
            var posts = root.Elements("post").Take(limit).Select(post =>
                post.Attributes().Where(a => a.Name.NamespaceName.Length == 0)
                    .ToDictionary(a => a.Name.LocalName, a => a.Value));
            return ParseRule34(JsonSerializer.SerializeToElement(posts), limit, trendingAt);
        }
        catch (System.Xml.XmlException)
        {
            throw new Rule34FeedException("Rule34 sent malformed XML. Retry later.");
        }
    }

    internal static string Rule34Error(JsonElement root) =>
        Rule34Reason(root.ValueKind == JsonValueKind.String ? root.GetString() ?? ""
            : root.ValueKind == JsonValueKind.Object ? String(root, "message") ?? String(root, "error") ?? "" : "");

    private static string Rule34Reason(string reason)
    {
        if (reason.Contains("rate limit", StringComparison.OrdinalIgnoreCase))
            return "Rule34 is rate limiting requests. Wait a little before retrying.";
        if (reason.Contains("auth", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("api key", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("api_key", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("user id", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("user_id", StringComparison.OrdinalIgnoreCase))
            return "Rule34 rejected the user ID or API key. Check the pair in Sources.";
        if (reason.Contains("search", StringComparison.OrdinalIgnoreCase))
            return "Rule34’s search API is temporarily unavailable. Try again later.";
        return "Rule34 returned an unexpected API response. Try again later.";
    }

    private static DateTimeOffset? UploadedAt(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds))
            return seconds is >= 0 and <= 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        // The feed can return a compact UTC offset such as +0000.
        value = Regex.Replace(value, @"([+-]\d{2})(\d{2})(?= \d{4}$)", "$1:$2");
        const DateTimeStyles styles = DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal;
        return DateTimeOffset.TryParseExact(value, "ddd MMM d HH:mm:ss zzz yyyy",
                   CultureInfo.InvariantCulture, styles, out var date) ||
               DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, styles, out date) ? date : null;
    }

    internal ArtworkPage ParseRule34(JsonElement root, int limit, TrendWindow? trendingAt = null)
    {
        if (root.ValueKind == JsonValueKind.Object && Property(root, "posts").ValueKind == JsonValueKind.Array)
            root = Property(root, "posts");
        if (root.ValueKind != JsonValueKind.Array) throw new Rule34FeedException(Rule34Error(root));
        bool hasUploadDate = false;
        bool hasMore = root.GetArrayLength() >= limit;
        var items = new List<Artwork>(limit);
        foreach (var item in root.EnumerateArray().Take(limit))
        {
            int id = Number(item, "id");
            if (trendingAt is { } window)
            {
                if (UploadedAt(String(item, "created_at")) is not { } uploaded) continue;
                hasUploadDate = true;
                if (uploaded < window.Start)
                {
                    hasMore = false;
                    continue;
                }
                if (uploaded > window.End || Number(item, "score") < TrendingScore) continue;
            }
            var sample = Rule34Image(String(item, "sample_url"));
            string? file = String(item, "file_url");
            var video = Rule34Media(file, video: true) ?? Rule34Media(String(item, "sample_url"), video: true);
            var image = Rule34Image(file) ?? sample ?? video;
            var preview = Rule34Image(String(item, "preview_url")) ?? sample ?? image;
            if (id <= 0 || image == null || preview == null) continue;
            items.Add(new($"rule34:{id}", string.Empty, Name,
                new($"https://rule34.xxx/index.php?page=post&s=view&id={id}"), preview, image,
                Aspect(Dimension(item, "width"), Dimension(item, "height")), video, String(item, "tags")));
        }
        if (trendingAt != null && root.GetArrayLength() > 0 && !hasUploadDate)
            throw new Rule34FeedException("Rule34 omitted upload dates. Switch to All or retry Trending.");
        return new(items, hasMore);
    }

    private static Uri? Rule34Image(string? address) => Rule34Media(address, video: false);

    private static Uri? Rule34Media(string? address, bool video) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.IdnHost == "rule34.xxx" || uri.IdnHost.EndsWith(".rule34.xxx", StringComparison.Ordinal)) &&
        (video ? SyndicatedArtwork.IsVideoAddress(uri) : SyndicatedArtwork.IsImageAddress(uri)) ? uri : null;

    internal Artwork? ParseMetArtwork(JsonElement item)
    {
        string? title = FilteredTitle(item);
        int id = Number(item, "objectID");
        if (id <= 0 || title == null || Property(item, "isPublicDomain").ValueKind != JsonValueKind.True ||
            String(item, "objectName") is not ("Painting" or "Drawing" or "Print")) return null;
        var small = TrustedImage(String(item, "primaryImageSmall"), "images.metmuseum.org");
        if (small == null) return null;
        Uri full = TrustedImage(String(item, "primaryImage"), "images.metmuseum.org") ?? small;
        double aspect = 0.8;
        if (Property(item, "measurements") is { ValueKind: JsonValueKind.Array } measurements)
        {
            foreach (var measurement in measurements.EnumerateArray())
            {
                var dimensions = Property(measurement, "elementMeasurements");
                double width = Dimension(dimensions, "Width"), height = Dimension(dimensions, "Height");
                if (width <= 0 || height <= 0) continue;
                aspect = Aspect(width, height);
                break;
            }
        }
        return new($"met:{id}", title, Name, new($"https://www.metmuseum.org/art/collection/search/{id}"), small, full, aspect);
    }

    internal ArtworkPage ParseClevelandPage(JsonElement root, int page)
    {
        if (Property(root, "data") is not { ValueKind: JsonValueKind.Array } data)
            throw new InvalidDataException("Cleveland Museum of Art returned an unexpected feed.");
        var items = new List<Artwork>(ClevelandPageSize);
        foreach (var item in data.EnumerateArray())
        {
            string? title = FilteredTitle(item);
            int id = Number(item, "id");
            if (id <= 0 || title == null ||
                !string.Equals(String(item, "share_license_status"), "CC0", StringComparison.OrdinalIgnoreCase)) continue;
            var images = Property(item, "images");
            var web = Property(images, "web");
            var preview = TrustedImage(String(web, "url"), "openaccess-cdn.clevelandart.org");
            string? accession = String(item, "accession_number");
            if (preview == null || accession == null || !Regex.IsMatch(accession, @"^\d{4}\.[A-Za-z0-9.:-]+$")) continue;
            var full = TrustedImage(String(Property(images, "print"), "url"), "openaccess-cdn.clevelandart.org") ?? preview;
            items.Add(new($"cma:{id}", title, Name, new($"https://www.clevelandart.org/art/{accession}"),
                preview, full, Aspect(Dimension(web, "width"), Dimension(web, "height"))));
        }
        int total = Number(Property(root, "info"), "total");
        return new(items, data.GetArrayLength() != 0 &&
            (total > 0 ? (long)page * ClevelandPageSize < total : data.GetArrayLength() == ClevelandPageSize));
    }

    private static string? FilteredTitle(JsonElement item)
    {
        var title = String(item, "title");
        if (title == null || title.Length > 250 ||
            !Regex.IsMatch(title, @"\blandscapes?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            Regex.IsMatch(title, @"\b(nude[sd]?|naked|erotic|sexual|bathing|bathers?|brothel|orgy|baptist|venus|nymphs?)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;
        return title;
    }

    private static Uri? TrustedImage(string? text, string host) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.IdnHost == host &&
        uri.AbsolutePath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? uri : null;

    private static double Aspect(double width, double height) =>
        width > 0 && height > 0 ? Math.Clamp(height / width, 0.45, 1.9) : 0.8;

    private static JsonElement Property(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var found) ? found : default;

    private static string? String(JsonElement value, string key) => Property(value, key) switch
    {
        { ValueKind: JsonValueKind.String } found => found.GetString(),
        { ValueKind: JsonValueKind.Number } found => found.GetRawText(),
        _ => null
    };

    private static int Number(JsonElement item, string key) =>
        int.TryParse(String(item, key), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static double Dimension(JsonElement item, string key) =>
        double.TryParse(String(item, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
        double.IsFinite(number) ? number : 0;
}
