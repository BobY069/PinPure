using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace PinPure;

// Pixiv's public website JSON only. Never forward a pasted query, cookies or other source credentials.
internal sealed class PixivSource
{
    private const string Site = "https://www.pixiv.net";
    private const int ArtistPageSize = 20;
    private enum Kind { Ranking, Artist, Tag, Artwork }
    private readonly Kind kind;
    private readonly string value;
    private long[]? artistIds;

    private PixivSource(Kind kind, string value) => (this.kind, this.value) = (kind, value);

    internal static ArtworkSource? FromWebsite(Uri uri)
    {
        ArtworkSource Source(string label, string path, Kind type, string key) =>
            new($"Pixiv · {label}", Site + path, false, pixiv: new PixivSource(type, key));

        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["en", ..]) parts = parts[1..];
        if (parts is [] or ["ranking.php"])
        {
            string mode = System.Web.HttpUtility.ParseQueryString(uri.Query)["mode"] ?? "daily";
            if (mode is not ("daily" or "weekly" or "monthly")) return null;
            return Source($"{mode} illustrations", mode == "daily" ? "/" : $"/ranking.php?mode={mode}", Kind.Ranking, mode);
        }
        if (parts is ["artworks", var work] && ValidId(work))
            return Source($"artwork {work}", $"/artworks/{work}", Kind.Artwork, work);
        if (parts.Length == 3 && parts[2] is "artworks" or "illustrations") parts = parts[..2];
        if (parts is ["users", var user] && ValidId(user))
            return Source($"artist {user}", $"/users/{user}", Kind.Artist, user);
        if (parts is ["tags", var encoded])
        {
            string tag = Uri.UnescapeDataString(encoded).Trim();
            if (tag.Length is 0 or > 100 || tag is "." or ".." || tag.Any(char.IsControl) ||
                tag.IndexOfAny(['/', '\\', '?', '#']) >= 0) return null;
            string key = Uri.EscapeDataString(tag);
            return Source($"#{tag}", $"/tags/{key}/artworks", Kind.Tag, key);
        }
        return null;
    }

    private static bool ValidId(string id) => id.Length is > 0 and <= 18 && id[0] != '0' && id.All(char.IsAsciiDigit);

    private static async Task<JsonDocument> ReadAsync(HttpClient client, string path, CancellationToken token)
    {
        var bytes = await client.GetByteArrayAsync(Site + path, token).ConfigureAwait(false);
        return JsonDocument.Parse(bytes);
    }

    private static JsonElement Body(JsonDocument json) =>
        Field(json.RootElement, "body") is { ValueKind: JsonValueKind.Object } body && !Flag(json.RootElement, "error")
            ? body : throw new InvalidDataException("Pixiv source unavailable.");

    internal async Task<ArtworkPage> FetchAsync(HttpClient client, int page, CancellationToken token)
    {
        switch (kind)
        {
            case Kind.Artist:
                return await ArtistPage(client, page, token).ConfigureAwait(false);
            case Kind.Artwork:
                var work = await Detail(client, value, token).ConfigureAwait(false);
                return new(work == null ? [] : [work], false);
            case Kind.Tag:
                using (var json = await ReadAsync(client, $"/ajax/search/artworks/{value}?word={value}&mode=safe&p={page}", token).ConfigureAwait(false))
                {
                    var results = Field(Body(json), "illustManga");
                    var data = Field(results, "data");
                    if (data.ValueKind != JsonValueKind.Array) throw new InvalidDataException();
                    return new(data.EnumerateArray().Select(item => Parse(item)).OfType<Artwork>().ToList(),
                        data.GetArrayLength() > 0 && page * 60L < Number(results, "total"));
                }
            default:
                using (var json = await ReadAsync(client, $"/ranking.php?mode={value}&content=illust&format=json&p={page}", token).ConfigureAwait(false))
                {
                    var data = Field(json.RootElement, "contents");
                    if (data.ValueKind != JsonValueKind.Array) throw new InvalidDataException();
                    return new(data.EnumerateArray().Select(item => Parse(item, ranking: true)).OfType<Artwork>().ToList(),
                        Number(json.RootElement, "next") > page);
                }
        }
    }

    private async Task<ArtworkPage> ArtistPage(HttpClient client, int page, CancellationToken token)
    {
        // Fetch the index once per run and request only the visible batch of metadata.
        if (page == 1 || artistIds == null)
        {
            using var index = await ReadAsync(client, $"/ajax/user/{value}/profile/all", token).ConfigureAwait(false);
            var works = Field(Body(index), "illusts");
            if (works.ValueKind == JsonValueKind.Array && works.GetArrayLength() == 0) return new([], false);
            if (works.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
            artistIds = works.EnumerateObject().Where(p => ValidId(p.Name)).Select(p => long.Parse(p.Name))
                .OrderDescending().ToArray();
        }
        int offset = (page - 1) * ArtistPageSize;
        var ids = artistIds.Skip(offset).Take(ArtistPageSize).ToArray();
        if (ids.Length == 0) return new([], false);
        string query = string.Join("&", ids.Select(id => $"ids%5B%5D={id}"));
        using var json = await ReadAsync(client, $"/ajax/user/{value}/profile/illusts?{query}&work_category=illustManga&is_first_page={(page == 1 ? 1 : 0)}", token).ConfigureAwait(false);
        var batch = Field(Body(json), "works");
        if (batch.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) throw new InvalidDataException();
        return new(ids.Select(id => Parse(Field(batch, id.ToString()))).OfType<Artwork>().ToList(),
            offset + ids.Length < artistIds.Length);
    }

    private static async Task<Artwork?> Detail(HttpClient client, string id, CancellationToken token)
    {
        using var json = await ReadAsync(client, $"/ajax/illust/{id}", token).ConfigureAwait(false);
        var item = Parse(Body(json));
        return item?.Id == "pixiv:" + id ? item : null;
    }

    private static JsonElement Field(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var field) ? field : default;
    private static int Number(JsonElement obj, string name) =>
        int.TryParse(Field(obj, name).ToString(), out int n) ? n : -1;
    private static bool Flag(JsonElement obj, string name) =>
        Field(obj, name).ToString() is "True" or "true" or "1";
    private static Uri? ImageUrl(JsonElement obj, string name) =>
        Uri.TryCreate(Field(obj, name).ToString(), UriKind.Absolute, out var url) &&
        url.Scheme == "https" && url.IsDefaultPort && url.UserInfo.Length == 0 && url.IdnHost == "i.pximg.net" &&
        SyndicatedArtwork.IsImageAddress(url) ? url : null;

    internal static Artwork? Parse(JsonElement item, bool ranking = false)
    {
        string id = Field(item, ranking ? "illust_id" : "id").ToString();
        if (!ValidId(id) || Number(item, ranking ? "illust_type" : "illustType") != 0) return null;
        if (ranking)
        {
            var flags = Field(item, "illust_content_type");
            if (Flag(item, "is_masked") || Number(flags, "sexual") != 0 || Flag(flags, "grotesque") ||
                Flag(flags, "violent") || Flag(flags, "lo")) return null;
        }
        else if (Number(item, "restrict") != 0 || Number(item, "xRestrict") != 0 ||
            Number(item, "sl") is < 0 or > 2 || Flag(item, "isMasked") || Flag(item, "isLoginOnly") ||
            Flag(item, "isUnlisted")) return null;

        var urls = Field(item, "urls");
        var preview = ImageUrl(item, "url") ?? ImageUrl(urls, "small") ?? ImageUrl(urls, "thumb");
        if (preview == null) return null;
        var image = ImageUrl(urls, "original") ?? ImageUrl(urls, "regular") ?? preview;
        int width = Number(item, "width"), height = Number(item, "height");
        double aspect = width > 0 && height > 0 ? Math.Clamp((double)height / width, 0.45, 1.9) : 0.8;
        var tags = Field(item, "tags");
        if (tags.ValueKind == JsonValueKind.Object) tags = Field(tags, "tags");
        bool ai = Number(item, "aiType") == 2 || (tags.ValueKind == JsonValueKind.Array &&
            tags.EnumerateArray().Any(t => FeedOptions.AiLabel(t.ValueKind == JsonValueKind.String ? t.ToString() : Field(t, "tag").ToString())));
        var artist = Field(item, ranking ? "user_name" : "userName").ToString();
        return new("pixiv:" + id, Field(item, "title").ToString(), $"Pixiv · {artist}",
            new Uri($"{Site}/artworks/{id}"), preview, image, aspect, AiCategory: ai);
    }

    internal static bool IsPixiv(Artwork item) => item.Id.StartsWith("pixiv:", StringComparison.Ordinal);

    internal static Task<byte[]> DownloadPreview(HttpClient images, Artwork item, CancellationToken token) =>
        Download(images, item, item.Preview, token);

    private static async Task<byte[]> Download(HttpClient images, Artwork item, Uri url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Referrer = item.Page;
        using var response = await images.SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }

    internal static async Task<byte[]> DownloadForDrag(HttpClient api, HttpClient images, Artwork item, CancellationToken token)
    {
        // List entries only include previews. Resolve a full image on demand, never for every tile.
        var full = item;
        if (item.Image == item.Preview)
        {
            try { full = await Detail(api, item.Id["pixiv:".Length..], token).ConfigureAwait(false); }
            catch (JsonException ex) { throw new InvalidDataException("Invalid Pixiv response.", ex); }
            if (full == null) throw new InvalidDataException("Pixiv image unavailable.");
        }
        try { return await Download(images, full, full.Image, token).ConfigureAwait(false); }
        catch (HttpRequestException) when (full.Image != full.Preview)
        { return await Download(images, full, full.Preview, token).ConfigureAwait(false); }
    }
}
