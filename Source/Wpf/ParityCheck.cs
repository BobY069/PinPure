using System.IO;

namespace PinPure;

internal static class ParityCheck
{
    private sealed class Rule34FormatHandler(bool weekly = false) : System.Net.Http.HttpMessageHandler
    {
        private int calls;
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken token)
        {
            var query = request.RequestUri!.Query;
            bool correctFilter = weekly ? Uri.UnescapeDataString(query).Contains("&tags=score:>=50 sort:id:desc&") : !query.Contains("tags=");
            if (!correctFilter || !query.Contains("pid=1&") || ++calls > (weekly ? 1 : 2) || query.Contains("json=1") != (!weekly && calls == 1))
                throw new InvalidOperationException("Unexpected feed request");
            return Task.FromResult(new System.Net.Http.HttpResponseMessage
            {
                Content = new System.Net.Http.StringContent(!weekly && calls == 1 ? "" :
                    "<posts><post id='17' score='60' created_at='Mon Jun 29 21:48:39 +0000 2020' file_url='https://api-cdn.rule34.xxx/images/example.png' width='640' height='800'/></posts>")
            });
        }
    }

    public static int Run()
    {
        if (!CheckPinterestPins()) return 21;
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
            if (store.AutoOpen || store.ShowPalette || store.ShowPoses || store.ArtworkEnabled) return 22;
            store.SetAutoOpen(true);
            store.SavePureRef(fake);
            store.SaveShortcuts(["sample"]);
            store.SaveWebsites(["https://example.com/"]);
            if (!store.AutoOpen || store.PureRefPath != fake || store.Shortcuts.Single() != "sample" ||
                store.Websites.Single() != "https://example.com/") return 4;
            var customAppearance = new AppearanceSettings(false, 8, 33, 220, "Lilac");
            store.SaveAppearance(customAppearance);
            if (new SettingsStore(root).LoadAppearance() != customAppearance ||
                new AppearanceSettings(FeedColor: "invalid").Normalize().FeedColor != "Mint") return 7;
            store.SaveArtworkWebsites([ArtworkSource.Met.Website, ArtworkSource.Cleveland.Website]);
            if (store.ArtworkWebsites.Count != 2 || store.Websites.Single() != "https://example.com/") return 8;
            if (store.ArtworkEnabled) return 17;
            store.SetArtworkEnabled(true);
            if (!new SettingsStore(root).ArtworkEnabled) return 17;
            store.SetArtworkEnabled(false);
            if (new SettingsStore(root).ArtworkEnabled || store.ArtworkWebsites.Count != 2) return 17;
            if (store.HideAi) return 16;
            store.SaveHideAi(true);
            if (!new SettingsStore(root).HideAi) return 16;
            store.SaveHideAi(false);
            if (new SettingsStore(root).HideAi) return 16;
            var testAccess = new Rule34Access("123", "dummy-key-test");
            store.SaveRule34(testAccess, true);
            var reopened = new SettingsStore(root);
            if (reopened.LoadRule34() != (testAccess, true) ||
                File.ReadAllText(Path.Combine(root, "Rule34.access")).Contains(testAccess.ApiKey)) return 10;
            reopened.SaveRule34(testAccess, false);
            if (store.LoadRule34() != ((Rule34Access?)null, false)) return 10;
            store.SaveRule34(testAccess, true);
            store.SaveRule34(null, true);
            if (File.Exists(Path.Combine(root, "Rule34.access")) || reopened.LoadRule34().Access != null) return 10;
            if (!CheckArtworkSources()) return 9;
            store.SetAutoOpen(false);
            return store.AutoOpen ? 5 : 0;
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(root)) File.Delete(file);
            Directory.Delete(root);
        }
    }
    private static bool CheckPinterestPins()
    {
        var pins = PinterestFeed.Parse("""
            [["123","https://i.pinimg.com/736x/a.jpg",400,600],["123","https://i.pinimg.com/a.jpg",400,600],
             ["234","https://i.pinimg.com.example.org/a.jpg",500,700],["xyz","https://i.pinimg.com/b.jpg",400,600]]
            """);
        if (ArtworkSource.FromWebsite("pinterest.com") != ArtworkSource.Pinterest) return false;
        return pins.Count == 1 && pins[0].Id == "pin:123" && pins[0].Aspect == 1.5;
    }

    private static bool CheckPixiv()
    {
        var dialog = new ArtworkSourcesDialog([], null);
        foreach (var address in new[] { "pixiv.net", "www.pixiv.net/en/?ref=share", "pixiv.net/en/users/123/artworks",
            "pixiv.net/en/tags/青空/artworks", "pixiv.net/artworks/456?ref=share", "pixiv.net/ranking.php?mode=weekly" })
        {
            dialog.Address.Text = address;
            dialog.AddButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
        dialog.Close();
        if (dialog.Selected.Count != 5 || dialog.Selected[0].Website != "https://www.pixiv.net/" ||
            dialog.Selected.Any(s => !s.IsPixiv || s.SupportsVideo || s.NeedsRule34Access ||
                ArtworkSource.FromWebsite(s.Website)?.Website != s.Website) ||
            ArtworkSource.FromWebsite("pixiv.net/users/invalid") != null ||
            ArtworkSource.FromWebsite("pixiv.net/ranking.php?mode=daily_r18") != null ||
            ArtworkSource.FromWebsite("pixiv.net.example.org/")?.IsPixiv == true) return false;

        const string sample = """
            {"id":"456","illustType":0,"xRestrict":0,"restrict":0,"sl":2,"aiType":2,
             "title":"Sky","userName":"Artist","url":"https://i.pximg.net/image.jpg"}
            """;
        static Artwork? Parse(string data)
        {
            using var json = System.Text.Json.JsonDocument.Parse(data);
            return PixivSource.Parse(json.RootElement);
        }
        return Parse(sample) is { Id: "pixiv:456", AiCategory: true } item && !new FeedOptions(HideAi: true).Includes(item)
            && item.Page.AbsoluteUri == "https://www.pixiv.net/artworks/456"
            && Parse(sample.Replace("i.pximg.net", "other.example.org")) == null
            && Parse(sample.Replace("\"xRestrict\":0", "\"xRestrict\":1")) == null
            && Parse(sample.Replace("\"sl\":2", "\"sl\":2,\"isMasked\":true")) == null;
    }

    private static bool CheckArtworkSources()
    {
        if (!CheckPixiv()) return false;
        if (ArtworkSource.FromWebsite("www.metmuseum.org/art/collection") != ArtworkSource.Met ||
            ArtworkSource.FromWebsite("https://clevelandart.org/art/1963.262") != ArtworkSource.Cleveland ||
            ArtworkSource.FromWebsite("https://metmuseum.org.example.com/") == ArtworkSource.Met) return false;
        using var met = System.Text.Json.JsonDocument.Parse("""
            {"objectID":1,"title":"Landscape","isPublicDomain":true,"objectName":"Painting",
            "primaryImageSmall":"https://images.metmuseum.org/CRDImages/test.jpg",
            "measurements":[{"elementMeasurements":{"Height":35,"Width":50}}]}
            """);
        using var explicitTitle = System.Text.Json.JsonDocument.Parse("""
            {"objectID":2,"title":"Nude in a Landscape","isPublicDomain":true,"objectName":"Painting",
            "primaryImageSmall":"https://images.metmuseum.org/CRDImages/test.jpg"}
            """);
        using var cleveland = System.Text.Json.JsonDocument.Parse("""
            {"info":{"total":21},"data":[
            {"id":139454,"title":"Landscape","accession_number":"1963.262","share_license_status":"CC0","images":{"web":{"url":"https://openaccess-cdn.clevelandart.org/1963.262/1963.262_web.jpg","width":"900","height":"420"}}},
            {"id":1,"title":"Landscape","accession_number":"1970.1","share_license_status":"CC0","images":{"web":{"url":"https://invalid.example/image.jpg"}}}]}
            """);
        var fromCleveland = ArtworkSource.Cleveland.ParseClevelandPage(cleveland.RootElement, 1);
        using var rule34 = System.Text.Json.JsonDocument.Parse("""
            [{"id":17,"file_url":"https://api-cdn.rule34.xxx/images/example.png",
            "preview_url":"https://api-cdn.rule34.xxx/thumbnails/example.jpg","width":640,"height":800}]
            """);
        using var authError = System.Text.Json.JsonDocument.Parse("""
            "Missing authentication. Go to api.rule34.xxx for more information"
            """);
        using var searchError = System.Text.Json.JsonDocument.Parse("""
            {"success":false,"message":"search down"}
            """);
        if (!ArtworkSource.Rule34Error(authError.RootElement).Contains("rejected") ||
            !ArtworkSource.Rule34Error(searchError.RootElement).Contains("temporarily unavailable") ||
            ArtworkSourcesDialog.ReadCredentials(" user_id=123 ", "api_key=sample") != ("123", "sample") ||
            ArtworkSourcesDialog.ReadCredentials("", "https://api.rule34.xxx/?api_key=sample&amp;user_id=123") != ("123", "sample") ||
            ArtworkSourcesDialog.ReadCredentials("api_key=sample&user_id=123", "") != ("123", "sample") ||
            ArtworkSourcesDialog.ReadCredentials("", "API Key: \"demo-key\"\r\nUser ID: 123") != ("123", "demo-key") ||
            ArtworkSourcesDialog.ReadCredentials("", "API Key:\r\ndemo-key\r\nUser ID:\n123") != ("123", "demo-key") ||
            ArtworkSourcesDialog.ReadCredentials("", "API Key\ndemo-key\nUser ID\n123") != ("123", "demo-key") ||
            ArtworkSourcesDialog.ReadCredentials("", "api_key=\nuser_id=123") != ("123", "") ||
            ArtworkSourcesDialog.ReadCredentials("123", "demo?key&part") != ("123", "demo?key&part")) return false;
        var rule34Source = ArtworkSource.FromWebsite("https://rule34.xxx/index.php?page=post&s=list&tags=all");
        if (rule34Source == null) return false;
        if (rule34Source.ParseRule34Reply("\uFEFF " + rule34.RootElement.GetRawText(), 30).Items.Count != 1) return false;
        foreach (var (reply, expected) in new[] { (" ", "empty"), ("<html>private", "web page"),
            ("Invalid API key private", "rejected"), ("[", "malformed"), ("rate limit", "limiting") })
        {
            try { rule34Source.ParseRule34Reply(reply, 30); return false; }
            catch (Rule34FeedException ex) { if (!ex.Message.Contains(expected) || ex.Message.Contains("private")) return false; }
        }
        using var fallback = new System.Net.Http.HttpClient(new Rule34FormatHandler());
        var recovered = Task.Run(() => rule34Source.FetchAsync(fallback, 2, default, new Rule34Access("123", "dummy"))).GetAwaiter().GetResult();
        if (recovered.Items.Count != 1 || recovered.HasMore || recovered.Items[0].Title != "" ||
            recovered.Items[0].Id != "rule34:17" || !recovered.Items[0].Page.Query.EndsWith("&id=17")) return false;
        var weekEnd = new TrendWindow(new DateTimeOffset(2020, 7, 6, 21, 48, 39, TimeSpan.Zero), TrendRange.Week);
        using var weekly = new System.Net.Http.HttpClient(new Rule34FormatHandler(weekly: true));
        var weeklyXml = Task.Run(() => rule34Source.FetchAsync(weekly, 2, default,
            new Rule34Access("123", "dummy"), trendingAt: weekEnd)).GetAwaiter().GetResult();
        if (weeklyXml.Items.Count != 1) return false;
        try { rule34Source.ParseRule34Reply(rule34.RootElement.GetRawText(), 30, weekEnd); return false; }
        catch (Rule34FeedException error) when (error.Message.Contains("upload dates")) { }
        const string week = """
            [
              {"id":100,"score":49,"created_at":"2020-07-06T20:00:00Z","file_url":"https://api-cdn.rule34.xxx/a.jpg"},
              {"id":99,"score":70,"created_at":"2020-07-06T22:00:00Z","file_url":"https://api-cdn.rule34.xxx/b.jpg"},
              {"id":98,"score":80,"file_url":"https://api-cdn.rule34.xxx/c.jpg"},
              {"id":97,"score":50,"created_at":"2020-06-29T21:48:39Z","file_url":"https://api-cdn.rule34.xxx/d.jpg"},
              {"id":96,"score":100,"created_at":"2020-06-29T21:48:38Z","file_url":"https://api-cdn.rule34.xxx/e.jpg"}
            ]
            """;
        var filtered = rule34Source.ParseRule34Reply(week, 5, weekEnd);
        var month = weekEnd with { Range = TrendRange.Month };
        var year = weekEnd with { Range = TrendRange.Year };
        var older = week.Replace("2020-06-29T21:48:39Z", "2020-06-06T21:48:39Z")
            .Replace("2020-06-29T21:48:38Z", "2019-07-06T21:48:39Z");
        if (rule34Source.ParseRule34Reply(older, 5, month).Items.Single().Id != "rule34:97" ||
            rule34Source.ParseRule34Reply(older, 5, year).Items.Count != 2 ||
            rule34Source.ParseRule34Reply(older.Replace("2019-07-06", "2019-07-05"), 5, year).Items.Count != 1)
            return false;
        if (filtered.HasMore || filtered.Items.Single().Id != "rule34:97" ||
            rule34Source.ParseRule34Reply(week, 5).Items.Count != 5) return false;
        var pendingImage = new TaskCompletionSource<byte[]>();
        if (!ArtworkFeed.UseImageLink(pendingImage.Task)) return false;
        pendingImage.SetResult("GIF89a"u8.ToArray());
        if (ArtworkFeed.UseImageLink(pendingImage.Task)) return false;
        var artworkUrl = recovered.Items[0].Image.AbsoluteUri;
        var artworkDrop = PinTransfer.LinkDrop(artworkUrl);
        if (artworkDrop.GetData(System.Windows.DataFormats.UnicodeText) as string !=
            "https://api-cdn.rule34.xxx/images/example.png") return false;
        var example = recovered.Items[0];
        var shuffled = new List<Artwork> { example, example with { Id = "second" }, example with { Id = "third" } };
        for (int i = 0; i < 24; i++)
        {
            var first = shuffled[0];
            ArtworkFeed.ShuffleBatch(shuffled, 0, first.Id);
            if (shuffled[0] == first || shuffled.Distinct().Count() != 3) return false;
            first = shuffled[0];
            ArtworkFeed.ShuffleBatch(shuffled, 1, first.Id);
            if (shuffled[0] != first) return false;
        }
        var figure = example with { Tags = "full_body dutch_angle" };
        var gesture = example with { Tags = "action_pose foreshortening backlighting" };
        var standalone = example with { Tags = "silhouette" };
        var references = new ArtworkPage([figure, standalone, gesture], true);
        var composition = ReferenceFocus.Composition.Filter(references, rank: true);
        if (!composition.HasMore || !composition.Items.SequenceEqual([gesture, figure]) ||
            !ReferenceFocus.Composition.Filter(references, rank: false).Items.SequenceEqual([figure, gesture]) ||
            ReferenceFocus.Poses.Filter(references, true).Items.Single() != gesture ||
            ReferenceFocus.Angles.Filter(references, false).Items.Count != 2 ||
            ReferenceFocus.None.Filter(references, true) != references) return false;
        var motion = example with { Tags = "jumping full_body solo" };
        var depth = example with { Tags = "from_below perspective full_body" };
        var scene = example with { Tags = "cityscape silhouette wide_shot backlighting" };
        var studies = new ArtworkPage([figure, motion, depth, scene, example with { Tags = "running upper_body" },
            example with { Tags = "full_body wide_shot" }, example with { Tags = "full_body perspective" },
            example with { Tags = "from_above portrait" }, example with { Tags = "dynamic_pose close-up" },
            example with { Tags = "comic dynamic_pose foreshortening backlighting" }], true);
        foreach (bool rank in new[] { false, true })
        {
            var poses = ReferenceFocus.Poses.Filter(studies, rank);
            var angles = ReferenceFocus.Angles.Filter(studies, rank);
            var scenes = ReferenceFocus.Composition.Filter(studies, rank);
            if (!poses.Items.SequenceEqual([motion]) || !poses.HasMore ||
                !angles.Items.SequenceEqual(rank ? [depth, figure] : [figure, depth]) ||
                !scenes.Items.SequenceEqual(rank ? [scene, figure] : [figure, scene])) return false;
        }
        var pair = example with { Tags = "sex spooning upper_body from_above backlighting" };
        var lit = example with { Tags = "making_love silhouette" };
        var view = example with { Tags = "sex from_below" };
        var couples = new ArtworkPage([pair, lit, view, example with { Tags = "sex" },
            example with { Tags = "hugging close-up" }, example with { Tags = "comic spooning from_above" }], true);
        foreach (bool rank in new[] { false, true })
        {
            if (!ReferenceFocus.Poses.Filter(couples, rank).Items.SequenceEqual([pair]) ||
                !ReferenceFocus.Angles.Filter(couples, rank).Items.SequenceEqual([pair, view]) ||
                !ReferenceFocus.Composition.Filter(couples, rank).Items.SequenceEqual([pair, lit, view])) return false;
        }
        if (!ReferenceFocus.Poses.SearchGroup().Contains("spooning") ||
            !ReferenceFocus.Composition.SearchGroup().Contains("making_love") ||
            ReferenceFilters.Match(ReferenceFocus.Poses, pair with { Tags = "sex missionary" }) == 0) return false;
        var weak = new ArtworkPage([example with { Tags = "perspective" }, standalone], true);
        if (ReferenceFocus.Angles.Filter(weak, true) is not { HasMore: true, Items.Count: 0 } ||
            !ReferenceFocus.Poses.SearchGroup().Contains("jumping") ||
            !ReferenceFocus.Angles.SearchGroup().Contains("from_below")) return false;
        foreach (var tag in new[] { "grappling", "backbend", "rough", "hardcore" })
        {
            const ReferenceFocus focus = ReferenceFocus.Intense;
            var action = example with { Tags = tag + " full_body" };
            var page = new ArtworkPage([action, action with { Tags = tag + " portrait" }, example with { Tags = "standing" }], true);
            if (!focus.SearchGroup().Contains(tag) || !focus.Filter(page, true).Items.SequenceEqual([action]) ||
                !focus.Filter(page, false).Items.SequenceEqual([action])) return false;
        }
        var query = Uri.UnescapeDataString(new FeedOptions(true, "sky", HideAi: true,
            Focus: ReferenceFocus.Composition).Query(false));
        if (!query.Contains("sky -ai_generated -ai_assisted ( dynamic_pose") ||
            !query.Contains("cityscape") || !query.Contains(") ( foreshortening") ||
            !query.Contains("backlighting") || !query.EndsWith(") sort:random")) return false;
        var tags = FeedOptions.SearchTags("Sky comic -border", "COMIC, -watermark --comic -");
        if (tags != ("sky", "comic watermark border", "sky -comic -watermark -border") ||
            FeedOptions.SearchTags("", "comic").Query != "-comic" ||
            FeedOptions.SearchTags("sky", "").Query != "sky") return false;
        var excluded = new FeedOptions(true, tags.Query, HideAi: true, Focus: ReferenceFocus.Poses);
        if (excluded.Includes(example with { Tags = "sky COMIC" }) ||
            excluded.Includes(example with { Tags = "sky watermark" }) ||
            !excluded.Includes(example with { Tags = "sky comic_style" }) ||
            !Uri.UnescapeDataString(excluded.Query(false)).Contains("sky -comic -watermark -border -ai_generated") ||
            !Uri.UnescapeDataString(excluded.Query(true)).Contains("sky -comic -watermark -border")) return false;
        var filterAi = new FeedOptions(Shuffle: true, Tags: "sky", HideAi: true);
        if (filterAi.Includes(recovered.Items[0] with { Tags = "sky ai_generated" }) ||
            filterAi.Includes(recovered.Items[0] with { Tags = "AI_ASSISTED" }) ||
            !filterAi.Includes(recovered.Items[0] with { Tags = "sky painting" }) ||
            !Uri.UnescapeDataString(filterAi.Query(false)).Contains("sky -ai_generated -ai_assisted sort:random") ||
            !Uri.UnescapeDataString(filterAi.Query(true)).Contains("-ai_generated -ai_assisted score:>=50")) return false;
        var hints = TagHint.Parse("""[{"label":"landscape (4,416)","value":"landscape"}]""");
        if (hints.Single().Count != 4416 || ArtworkFeed.CurrentTag("sky -land rain", 9) != (5, 9, "land")) return false;
        var dialog = new ArtworkSourcesDialog([rule34Source], null);
        if (dialog.Suggestions.Visibility != System.Windows.Visibility.Collapsed) return false;
        dialog.SourceList.SelectedIndex = 0;
        dialog.RemoveButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (dialog.Suggestions.Visibility != System.Windows.Visibility.Visible || dialog.Selected.Count != 0) return false;
        dialog.Address.Text = "pixiv.net";
        dialog.AddRule34.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (dialog.Selected.Single().Website != ArtworkSource.Rule34.Website || dialog.Address.Text != "pixiv.net" ||
            dialog.Rule34Fields.Visibility != System.Windows.Visibility.Visible || dialog.KeyHelp.ToolTip == null ||
            dialog.Suggestions.Visibility != System.Windows.Visibility.Collapsed) return false;
        if (dialog.RememberKey.IsChecked != true) return false;
        dialog.Measure(new System.Windows.Size(372, 800));
        dialog.Arrange(new System.Windows.Rect(dialog.DesiredSize));
        dialog.ApplyKeyPaste("\r\ndemo-key\r\n");
        if (dialog.Rule34Key.Password != "demo-key") return false;
        dialog.ApplyKeyPaste("user_id=123&api_key=second");
        if (dialog.Rule34Key.Password != "second" || dialog.Rule34User.Text != "123") return false;
        dialog.ApplyKeyPaste("user_id=456");
        if (dialog.Rule34Key.Password != "second" || dialog.Rule34User.Text != "123") return false;
        dialog.Close();
        var post = rule34Source?.ParseRule34(rule34.RootElement, 1);
        using var jsonFeed = System.Text.Json.JsonDocument.Parse("""
            {"version":"https://jsonfeed.org/version/1.1","next_url":"/feed2.json",
             "items":[{"id":"1","url":"/entry","image":"/art.jpg"},{"id":"2","image":"https://other.example/art.jpg"}]}
            """);
        var feedUrl = new Uri("https://gallery.example/feed.json");
        var feed = SyndicatedArtwork.ParseJson(feedUrl, jsonFeed.RootElement);
        var aiXml = System.Xml.Linq.XDocument.Parse("""
            <rss><channel><item><category>AI generated</category>
            <enclosure url="/tagged.jpg" type="image/jpeg"/></item></channel></rss>
            """);
        if (filterAi.Includes(SyndicatedArtwork.ParseXml(feedUrl, aiXml).Items.Single())) return false;
        if (FeedOptions.NormalizeTags("Sky, mountain SKY sort:id test&user_id=2") != "sky mountain" ||
            Uri.UnescapeDataString(new FeedOptions(true, "sky mountain", true).Query(false)) !=
                "&tags=sky mountain video sort:random" ||
            !Uri.UnescapeDataString(new FeedOptions(false, "water").Query(true)).Contains("water score:>=50 sort:id:desc"))
            return false;
        const string videos = """
            [{"id":12,"tags":"mountain sky","file_url":"https://api-cdn.rule34.xxx/a.mp4?size=big","preview_url":"https://api-cdn.rule34.xxx/a.jpg"},
             {"id":13,"file_url":"https://other.example/unsafe.mp4"},
             {"id":14,"file_url":"https://api-cdn.rule34.xxx/b.webm"}]
            """;
        var clips = ArtworkSource.Rule34.ParseRule34Reply(videos, 30).Items;
        if (clips.Count != 2 || clips[0].Tags != "mountain sky" || clips[0].Video?.AbsolutePath != "/a.mp4" ||
            clips[0].Preview.AbsolutePath != "/a.jpg" || clips[1].Video?.AbsolutePath != "/b.webm") return false;
        using var jsonVideo = System.Text.Json.JsonDocument.Parse("""
            {"version":"https://jsonfeed.org/version/1","items":[{"id":"42","image":"/poster.jpg",
             "attachments":[{"url":"https://other.example/blocked.mp4"},{"url":"/scene.webm"}]}]}
            """);
        var attached = SyndicatedArtwork.ParseJson(feedUrl, jsonVideo.RootElement).Items.Single();
        if (attached.Video?.AbsolutePath != "/scene.webm" || attached.Preview.AbsolutePath != "/poster.jpg") return false;
        var rssVideo = System.Xml.Linq.XDocument.Parse("""
            <rss><channel><item><enclosure url="/clip.mp4" type="video/mp4"/></item></channel></rss>
            """);
        if (SyndicatedArtwork.ParseXml(feedUrl, rssVideo).Items.Single().Video?.AbsolutePath != "/clip.mp4") return false;
        var xml = System.Xml.Linq.XDocument.Parse("""
            <rss version="2.0"><channel><item><title>Landscape</title>
            <enclosure url="https://gallery.example/image.png" type="image/png"/>
            </item></channel></rss>
            """);
        if (rule34Source?.NeedsRule34Access != true || post?.Items.Count != 1 || !post.HasMore ||
            post.Items[0].Image.AbsolutePath != "/images/example.png" ||
            feed.Items.Count != 1 || feed.Next?.AbsolutePath != "/feed2.json" ||
            SyndicatedArtwork.ParseXml(feedUrl, xml).Items.Count != 1 ||
            ArtworkFeed.ImageExtension("GIF89a"u8) != ".gif" ||
            ArtworkSource.FromWebsite("https://127.0.0.1/feed") != null) return false;
        return ArtworkSource.Met.ParseMetArtwork(met.RootElement)?.Aspect == 0.7 &&
            ArtworkSource.Met.ParseMetArtwork(explicitTitle.RootElement) == null &&
            fromCleveland.Items.Count == 1 && fromCleveland.HasMore &&
            !ArtworkSource.Cleveland.ParseClevelandPage(cleveland.RootElement, 2).HasMore &&
            fromCleveland.Items[0].Page.AbsolutePath == "/art/1963.262";
    }

    private static async Task CheckFeedMenus(ArtworkFeed feed, Func<ArtworkFeed> reopen)
    {
        var address = new Uri("https://fixture.invalid/art.jpg");
        var menu = feed.CreateCardMenu(new Artwork("fixture", "Fixture", "test", address, address, address, 1,
            Tags: "sky landscape sunset"));
        menu.PlacementTarget = feed;
        menu.IsOpen = true;
        await Task.Delay(180);
        try
        {
            if (menu.Items.Count != 5 || menu.ActualWidth < 180 ||
                menu.Placement != System.Windows.Controls.Primitives.PlacementMode.MousePoint ||
                System.Windows.PresentationSource.FromVisual(menu) is not System.Windows.Interop.HwndSource popup ||
                !PureRefDock.IsTopmost(popup.Handle))
                throw new InvalidOperationException("Tag menu was not a single topmost popup at the pointer.");
        }
        finally { menu.IsOpen = false; }

        feed.FilterToggle.IsChecked = true;
        feed.TagBox.Text = "sky lan";
        feed.TagBox.CaretIndex = 7;
        feed.UpdateLayout();
        feed.Hints.ItemsSource = new[] { new TagHint("landscape", 4416) };
        feed.TagPopup.IsOpen = true;
        await Task.Delay(100);
        if (!feed.TagPopup.IsOpen || feed.Hints.ActualWidth < 100)
            throw new InvalidOperationException("Tag suggestions did not render.");
        feed.TagBox.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            System.Windows.PresentationSource.FromVisual(feed), Environment.TickCount, System.Windows.Input.Key.Tab)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        if (feed.TagBox.Text != "sky landscape " || feed.TagPopup.IsOpen)
            throw new InvalidOperationException("Selecting a tag changed the other search terms.");
        if (!feed.ExcludeBox.IsVisible || feed.ExcludeBox.ActualWidth < 40)
            throw new InvalidOperationException("The excluded tags field is missing or too narrow.");
        feed.ExcludeBox.Text = "comic, wat";
        feed.ExcludeBox.CaretIndex = feed.ExcludeBox.Text.Length;
        feed.Hints.ItemsSource = new[] { new TagHint("watermark", 100) };
        feed.TagPopup.IsOpen = true;
        void Press(System.Windows.Input.Key key) => feed.ExcludeBox.RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(feed),
            Environment.TickCount, key) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        Press(System.Windows.Input.Key.Tab);
        if (feed.ExcludeBox.Text != "comic, watermark " || feed.TagBox.Text != "sky landscape " || feed.TagPopup.IsOpen)
            throw new InvalidOperationException("Exclusion autocomplete changed the wrong field.");
        Press(System.Windows.Input.Key.Enter);
        if (!feed.FeedTitle.Text.EndsWith("sky landscape -comic -watermark"))
            throw new InvalidOperationException("Enter did not apply the excluded tags.");
        using (var restored = reopen())
        {
            if (restored.TagBox.Text != "" || restored.ExcludeBox.Text != "comic watermark" ||
                restored.FeedTitle.Text != "Artwork / -comic -watermark")
                throw new InvalidOperationException("Reopening the feed should restore only the exclusions.");
        }
        feed.FilterToggle.IsChecked = true;
        feed.ClearExcludedTags.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (feed.ExcludeBox.Text.Length != 0 || !feed.FeedTitle.Text.EndsWith("sky landscape"))
            throw new InvalidOperationException("Clearing exclusions changed the included tags.");
        using (var cleared = reopen())
        {
            if (cleared.ExcludeBox.Text != "" || cleared.TagBox.Text != "" || cleared.FeedTitle.Text != "Artwork")
                throw new InvalidOperationException("Cleared exclusions or regular tags survived reopening.");
        }
        feed.FilterToggle.IsChecked = false;
    }

    private static async Task CheckVideo(ArtworkFeed feed)
    {
        var fixture = new Uri("https://fixture.invalid/video.webm");
        await feed.PlayVideo(new Artwork("test", "test", "test", fixture, fixture, fixture, 1, fixture));
        if (feed.PlayerHost.Content is not Microsoft.Web.WebView2.Wpf.WebView2 player)
            throw new InvalidOperationException("Player did not initialize.");
        var core = player.CoreWebView2;
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(100);
            if (await core.ExecuteScriptAsync("!!document.querySelector('video')") == "true") break;
        }
        // Exercise playback offline with a local canvas stream and check that a frame actually renders.
        if (await core.ExecuteScriptAsync("""
            (() => {
              const v = document.querySelector('video');
              document.documentElement.dispatchEvent(new PointerEvent("pointerenter"));
              if (!v || !v.controls || !v.muted || !v.src.endsWith('/video.webm')) return false;
              const c = document.createElement('canvas');
              c.width = 64; c.height = 48;
              v.onerror = null; v.hidden = false; v.srcObject = c.captureStream(10);
              c.getContext('2d').fillRect(0,0,64,48); v.play();
              return true;
            })()
            """) != "true")
        {
            var state = await core.ExecuteScriptAsync("Array.from(document.querySelectorAll('video'),v=>[v.controls,v.muted,v.src.endsWith('/video.webm'),v.defaultMuted])");
            throw new InvalidOperationException("Player document failed. Video control flags " + state);
        }
        await Task.Delay(700);
        if (await core.ExecuteScriptAsync("document.querySelector('video').videoWidth") != "64")
            throw new InvalidOperationException("Video stream did not start.");
        if (await core.ExecuteScriptAsync("""
            (() => {
              const video = document.querySelector('video'), root = document.documentElement;
              const height = video.clientHeight;
              root.dispatchEvent(new PointerEvent("pointerleave"));
              if (video.controls || document.body.classList.contains("shown")) return false;
              root.dispatchEvent(new PointerEvent("pointermove"));
              return video.controls && document.body.classList.contains("shown") && height === video.clientHeight;
            })()
            """) != "true") throw new InvalidOperationException("Video controls did not hide and return.");
        await core.ExecuteScriptAsync("document.querySelector('#back').click()");
        await Task.Delay(200);
        if (feed.Player.IsVisible || feed.PlayerHost.Content != null || !feed.FeedTitle.Text.StartsWith("Random"))
            throw new InvalidOperationException("Closing the player lost the active feed.");
    }

    public static int Compare(int targetPid, string profile, string report)
    {
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var settings = new SettingsStore(profile);
        bool checkFilters = settings.ArtworkWebsites.SequenceEqual([ArtworkSource.Rule34.Website]);
        bool liveArtwork = !checkFilters && settings.ArtworkWebsites.Count > 0;
        using var panel = new PanelWindow(settings, targetPid);
        var app = System.Windows.Application.Current;
        long Elapsed() => (long)(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds;
        long controlsReady = 0, pageReady = 0;
        bool running = false;
        string? measurements = null;
        var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(liveArtwork ? 55 : 30) };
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
                string pinFixture = """
                    ({protocol:'https:',hostname:'www.pinterest.com'}, {images:[
                      {complete:true,naturalWidth:320,naturalHeight:480,currentSrc:'https://i.pinimg.com/736x/a.jpg',
                       closest:()=>({pathname:'/pin/12345/'})},
                      {complete:true,naturalWidth:24,naturalHeight:24,currentSrc:'https://i.pinimg.com/logo.jpg'}
                    ]})
                    """;
                var pins = await core.ExecuteScriptAsync("((location,document) => " + PinterestFeed.Snapshot + ")" + pinFixture);
                if (PinterestFeed.Parse(pins).Single().Id != "pin:12345")
                    throw new InvalidOperationException("The Pinterest snapshot did not isolate the artwork.");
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
                var sides = new HashSet<Side>();
                PureRefDock.GetWindowRect(controlHandle, out var originalControls);
                var options = panel.RightGrip.ContextMenu;
                void ToggleIcon(string name, bool enabled)
                {
                    var row = options.Items.OfType<System.Windows.Controls.MenuItem>().Single(i => Equals(i.Header, name));
                    row.IsChecked = enabled;
                    row.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                }
                if (panel.PoseLauncher.IsVisible || panel.PaletteLauncher.IsVisible) throw new InvalidOperationException("New icon defaults failed.");
                options.PlacementTarget = panel.Collapse;
                options.IsOpen = true;
                await Task.Delay(100);
                ToggleIcon("Posemaniacs", true);
                ToggleIcon("Color palette", true);
                if (!settings.ShowPalette || !settings.ShowPoses || !panel.PaletteLauncher.IsVisible || !panel.PoseLauncher.IsVisible)
                    throw new InvalidOperationException("Icon options failed.");
                ToggleIcon("Posemaniacs", false);
                options.IsOpen = false;
                void PaletteClick() => panel.PaletteLauncher.RaiseEvent(
                    new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                PaletteClick();
                await panel.Dispatcher.InvokeAsync(() => panel.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ContextIdle);
                var palette = panel.Palette!;
                string Colors() => string.Join(",", palette.Swatches.Children.Cast<System.Windows.Controls.Button>().Select(b => b.Tag));
                string initial = Colors();
                PaletteClick();
                if (!palette.IsVisible || initial == Colors() || palette.Swatches.Children.Count != 5)
                    throw new InvalidOperationException("Palette did not shuffle.");
                palette.Harmony.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if (!palette.Choices.IsOpen) throw new InvalidOperationException("Palette menu did not open.");
                await Task.Delay(100);
                var menuOrigin = palette.Checks.PointToScreen(new System.Windows.Point());
                var buttonEdge = palette.Harmony.PointToScreen(new System.Windows.Point(palette.Harmony.ActualWidth, 0));
                if (menuOrigin.X < buttonEdge.X || palette.Choices.Child.RenderSize.Width > 126 ||
                    System.Windows.PresentationSource.FromVisual(palette.Checks) is not System.Windows.Interop.HwndSource menuWindow ||
                    !PureRefDock.IsTopmost(menuWindow.Handle) || !PureRefDock.IsAbove(menuWindow.Handle, target))
                    throw new InvalidOperationException("Palette settings must open to the right above the board.");
                void Choose(int index) => ((System.Windows.Controls.RadioButton)palette.Checks.Children[index]).IsChecked = true;
                Choose(2);
                PaletteClick();
                if (palette.Caption != "Complementary") throw new InvalidOperationException("Wrong harmony.");
                Choose(4);
                PaletteClick();
                if (palette.Caption != "Triadic" || settings.PaletteSchemes?.Single() != "Triadic" ||
                    palette.Checks.Children.Cast<System.Windows.Controls.RadioButton>().Count(b => b.IsChecked == true) != 1)
                    throw new InvalidOperationException("Harmony selection failed.");
                void Adjust(System.Windows.Controls.Button button) =>
                    button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                for (int i = 0; i < 5; i++) Adjust(palette.More);
                if (palette.More.IsEnabled || settings.PaletteCount != 10 || palette.Swatches.Children.Count != 10)
                    throw new InvalidOperationException("Palette increase failed.");
                for (int i = 0; i < 8; i++) Adjust(palette.Fewer);
                if (palette.Fewer.IsEnabled || settings.PaletteCount != 2 || palette.Swatches.Children.Count != 2)
                    throw new InvalidOperationException("Palette decrease failed.");
                Choose(0);
                if (palette.Caption != "Random") throw new InvalidOperationException("Random mode failed.");
                palette.Choices.IsOpen = false;
                palette.Height += 20;
                await Task.Delay(150);
                var savedColors = Colors();
                if (Math.Abs(palette.ActualWidth - panel.BrowserHost.ActualWidth) > 2 ||
                    palette.TranslatePoint(new System.Windows.Point(), panel).Y < panel.BrowserHost.ActualHeight - 1)
                    throw new InvalidOperationException("Palette did not dock below the browser.");
                panel.Dock.Collapsed = true;
                panel.Dock.Refresh();
                if (palette.IsVisible) throw new InvalidOperationException("Palette stayed visible.");
                panel.Dock.Open();
                await Task.Delay(200);
                if (!palette.IsVisible || Colors() != savedColors)
                    throw new InvalidOperationException("Palette did not restore with the sidebar.");
                panel.ApplyAppearance(settings.LoadAppearance() with { FeedColor = "Rose" });
                if (palette.Shuffle.Foreground.ToString() != "#FFFFA4CA" || Colors() != savedColors)
                    throw new InvalidOperationException("Palette accent failed.");
                ToggleIcon("Color palette", false);
                if (palette.IsVisible || panel.PaletteLauncher.IsVisible || settings.ShowPalette || settings.ShowPoses)
                    throw new InvalidOperationException("Disabling palette failed.");
                panel.ApplyAppearance(settings.LoadAppearance());
                await Task.Delay(100);
                foreach (var _ in panel.Dock.Available)
                {
                    if (panel.Dock.ActualSide is not { } side || !sides.Add(side)) throw new InvalidOperationException("Dock cycle failed.");
                    panel.UpdateResizeEdges(new Uri("https://www.posemaniacs.com/tools/viewer/poses/test"));
                    panel.UpdateLayout();
                    if (panel.BottomCornerStrip.IsVisible || panel.PoseLeftCorner.IsVisible != (side == Side.Left)
                        || panel.PoseRightCorner.IsVisible != (side == Side.Right))
                        throw new InvalidOperationException("Incorrect pose viewer resize edges.");
                    panel.UpdateResizeEdges(new Uri("https://www.posemaniacs.com/poses"));
                    panel.UpdateLayout();
                    if (!panel.BottomCornerStrip.IsVisible || panel.PoseLeftCorner.IsVisible || panel.PoseRightCorner.IsVisible)
                        throw new InvalidOperationException("Regular resize edges did not return.");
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
                var artworkOption = panel.RightGrip.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>()
                    .Single(row => Equals(row.Header, "Artwork feed"));
                var stripHeight = panel.ControlsWindow.Height;
                if (!artworkOption.IsCheckable || artworkOption.IsChecked || panel.ArtworkLauncher.IsVisible)
                    throw new InvalidOperationException("Artwork shortcut was enabled by default.");
                void SetArtwork(bool enabled)
                {
                    artworkOption.IsChecked = enabled;
                    artworkOption.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                    panel.ControlsWindow.UpdateLayout();
                    if (settings.ArtworkEnabled != enabled || panel.ArtworkLauncher.IsVisible != enabled ||
                        panel.ControlsWindow.Height != stripHeight + (enabled ? 23 : 0))
                        throw new InvalidOperationException("Artwork option did not resize the shortcut strip.");
                }
                void ClickArtwork() => panel.ArtworkLauncher.RaiseEvent(
                    new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                SetArtwork(true);
                if (panel.ArtworkHost.IsVisible) throw new InvalidOperationException("Enabling the icon opened the feed.");
                ClickArtwork();
                await Task.Delay(130);
                if (panel.ArtworkHost.Content is not ArtworkFeed feed || !panel.ArtworkHost.IsVisible ||
                    panel.BrowserHost.IsVisible || panel.BrowserHost.Content != panel.Browser.View)
                    throw new InvalidOperationException("Artwork feed did not switch without removing WebView2.");
                panel.ApplyAppearance(settings.LoadAppearance() with { FeedColor = "Lilac" });
                if (feed.ApplyTags.Foreground.ToString() != "#FFC8AAFF")
                    throw new InvalidOperationException("Feed color did not update live.");
                if (checkFilters)
                {
                    void HeaderPointer(System.Windows.RoutedEvent input) =>
                        feed.HeaderArea.RaiseEvent(new System.Windows.Input.MouseEventArgs(
                            System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = input });
                    double viewport = feed.Scroller.ViewportHeight;
                    if (feed.Scroller.TranslatePoint(new System.Windows.Point(), feed).Y > 1 ||
                        (!feed.HeaderArea.IsMouseOver && feed.HeaderSlide.Y > -34))
                        throw new InvalidOperationException("Artwork header reserved space or failed to start hidden.");
                    HeaderPointer(System.Windows.Input.Mouse.MouseEnterEvent);
                    await Task.Delay(260);
                    if (Math.Abs(feed.HeaderSlide.Y) > 1 || feed.Scroller.ViewportHeight != viewport)
                        throw new InvalidOperationException($"Header offset {feed.HeaderSlide.Y}, viewport {viewport} to {feed.Scroller.ViewportHeight}.");
                    HeaderPointer(System.Windows.Input.Mouse.MouseLeaveEvent);
                    await Task.Delay(620);
                    if (!feed.HeaderArea.IsMouseOver && feed.HeaderSlide.Y > -34)
                        throw new InvalidOperationException("Idle artwork header stayed open.");
                    HeaderPointer(System.Windows.Input.Mouse.MouseEnterEvent);
                    if (feed.Filters.IsVisible || !feed.FilterToggle.IsVisible || !feed.FeedTitle.IsVisible)
                        throw new InvalidOperationException("Filter choices should start hidden.");
                    feed.FilterToggle.IsChecked = true;
                    feed.TrendPicker.IsChecked = true;
                    feed.UpdateLayout();
                    if (!feed.Filters.IsVisible || !feed.TrendPeriods.IsVisible || feed.RollDice.IsVisible || feed.AllFilter.IsChecked != true ||
                        feed.SourcesButton.ActualWidth is < 22 or > 26 || feed.WeekFilter.ActualWidth < 60)
                        throw new InvalidOperationException("Compact artwork header failed to render.");
                    HeaderPointer(System.Windows.Input.Mouse.MouseLeaveEvent);
                    await Task.Delay(620);
                    if (Math.Abs(feed.HeaderSlide.Y) > 1)
                        throw new InvalidOperationException("Open filters slid out of view.");
                    feed.WeekFilter.IsChecked = true;
                    await Task.Delay(160);
                    if (feed.AllFilter.IsChecked == true || !feed.Message.Text.Contains("API key"))
                        throw new InvalidOperationException("Weekly feed did not activate without credentials.");
                    feed.WeekFilter.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    await Task.Delay(260);
                    if (feed.HeaderSlide.Y > -34)
                        throw new InvalidOperationException("Choosing a filter did not dismiss the header.");
                    if (feed.Filters.IsVisible || !feed.FeedTitle.Text.Contains("Trending") || feed.WeekFilter.IsChecked != true)
                        throw new InvalidOperationException("Hiding the filter cleared the weekly selection.");
                    feed.MonthFilter.IsChecked = true;
                    if (!feed.FeedTitle.Text.Contains("1 mo") || feed.WeekFilter.IsChecked == true)
                        throw new InvalidOperationException("Monthly trending did not replace weekly.");
                    feed.YearFilter.IsChecked = true;
                    if (!feed.FeedTitle.Text.Contains("1 yr") || feed.MonthFilter.IsChecked == true)
                        throw new InvalidOperationException("Yearly trending did not replace monthly.");
                    feed.FilterToggle.IsChecked = true;
                    feed.AllFilter.IsChecked = true;
                    await Task.Delay(160);
                    if (feed.WeekFilter.IsChecked == true || !settings.ArtworkWebsites.SequenceEqual([ArtworkSource.Rule34.Website]))
                        throw new InvalidOperationException("Switching back changed the saved sources.");
                    feed.FilterToggle.IsChecked = true;
                    feed.TagBox.Text = "sky, landscape sky";
                    feed.RandomFilter.IsChecked = true;
                    feed.RandomFilter.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if (feed.FeedTitle.Text != "Random / sky landscape") throw new InvalidOperationException("Random tag filter failed.");
                    if (!feed.RollDice.IsVisible) throw new InvalidOperationException("Missing random shortcut.");
                    feed.RollDice.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if (feed.FeedTitle.Text != "Random / sky landscape") throw new InvalidOperationException("Dice lost tags.");
                    if (feed.TrendPeriods.IsVisible) throw new InvalidOperationException("Trending choices stayed open.");
                    feed.FilterToggle.IsChecked = true;
                    feed.VideosOnly.IsChecked = true;
                    feed.VideosOnly.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if (feed.FeedTitle.Text != "Random / Videos / sky landscape") throw new InvalidOperationException("Video filtering failed.");
                    feed.FilterToggle.IsChecked = true;
                    feed.HideAi.IsChecked = true;
                    feed.HideAi.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if (!settings.HideAi || feed.RandomFilter.IsChecked != true || feed.VideosOnly.IsChecked != true)
                        throw new InvalidOperationException("AI setting was lost or reset the other filters.");
                    void ChoosePreset(System.Windows.Controls.Primitives.ToggleButton button)
                    {
                        feed.FilterToggle.IsChecked = true;
                        feed.UpdateLayout();
                        if (!button.IsVisible || button.ActualWidth < 35)
                            throw new InvalidOperationException("Reference preset did not render.");
                        button.IsChecked = button.IsChecked != true;
                        button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    }
                    feed.AllFilter.IsChecked = true;
                    ChoosePreset(feed.IntenseFilter);
                    ChoosePreset(feed.IntenseFilter);
                    if (feed.IntenseFilter.IsChecked != true ||
                        feed.FeedTitle.Text != "Intense / Videos / sky landscape" || !settings.HideAi)
                        throw new InvalidOperationException("Intense preset lost other filters.");
                    ChoosePreset(feed.PoseFilter);
                    if (feed.AllFilter.IsChecked != true || feed.RandomFilter.IsChecked == true)
                        throw new InvalidOperationException("Poses changed All to Random.");
                    ChoosePreset(feed.PoseFilter);
                    if (feed.PoseFilter.IsChecked != true || feed.AllFilter.IsChecked != true)
                        throw new InvalidOperationException("Repeated pose click lost All or the preset.");
                    ChoosePreset(feed.AngleFilter);
                    if (feed.AngleFilter.IsChecked != true || feed.AllFilter.IsChecked != true)
                        throw new InvalidOperationException("Angles changed the feed mode.");
                    ChoosePreset(feed.CompositionFilter);
                    if (feed.AllFilter.IsChecked != true || feed.PoseFilter.IsChecked == true || feed.AngleFilter.IsChecked == true ||
                        feed.FeedTitle.Text != "Composition / Videos / sky landscape" || !settings.HideAi)
                        throw new InvalidOperationException("Reference presets interfered with other filters.");
                    ChoosePreset(feed.CompositionFilter);
                    if (feed.CompositionFilter.IsChecked != true) throw new InvalidOperationException("Repeat click removed composition.");
                    feed.WeekFilter.IsChecked = true;
                    ChoosePreset(feed.AngleFilter);
                    ChoosePreset(feed.AngleFilter);
                    if (feed.WeekFilter.IsChecked != true || feed.AngleFilter.IsChecked != true)
                        throw new InvalidOperationException("Repeated angle shuffle lost the weekly filter.");
                    feed.RandomFilter.IsChecked = true;
                    feed.RandomFilter.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if (feed.AngleFilter.IsChecked != true || feed.FeedTitle.Text != "Random / Angles / Videos / sky landscape")
                        throw new InvalidOperationException("Changing mode cleared the preset.");
                    ChoosePreset(feed.CompositionFilter);
                    if (feed.RandomFilter.IsChecked != true || feed.FeedTitle.Text != "Random / Composition / Videos / sky landscape")
                        throw new InvalidOperationException("Composition lost the selected Random mode.");
                    feed.FilterToggle.IsChecked = true;
                    feed.UpdateLayout();
                    if (!feed.ClearFocus.IsVisible) throw new InvalidOperationException("Missing clear preset action.");
                    feed.TrendPicker.IsChecked = true;
                    await Task.Delay(230);
                    var snapshot = new System.Windows.Media.Imaging.RenderTargetBitmap(
                        (int)feed.ActualWidth, (int)feed.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    snapshot.Render(feed);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(snapshot));
                    using (var file = File.Create(Path.Combine(profile, "filter-preview.png"))) encoder.Save(file);
                    feed.ClearFocus.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if (feed.FeedTitle.Text != "Random / Videos / sky landscape")
                        throw new InvalidOperationException("Reference preset did not clear.");
                    using var transfer = new PinTransfer(panel, panel.Browser, settings.Images, _ => { });
                    await CheckFeedMenus(feed, () => new ArtworkFeed(new SettingsStore(profile), transfer, () => { }));
                    await CheckVideo(feed);
                }
                if (liveArtwork)
                {
                    bool pixiv = settings.ArtworkWebsites.SequenceEqual(["https://www.pixiv.net/"]);
                    bool Ready() => (pixiv ? feed.LoadedArtworkCount > 0 : feed.LoadedMuseumCount >= 2)
                        && feed.LoadedThumbnailCount > 0;
                    var deadline = DateTime.UtcNow.AddSeconds(32);
                    while (!Ready() && DateTime.UtcNow < deadline)
                        await Task.Delay(200);
                    if (!Ready())
                        throw new InvalidOperationException($"Live feed showed {feed.LoadedArtworkCount} works and {feed.LoadedThumbnailCount} decoded thumbnails. {feed.Message.Text}");
                    int initialArtwork = feed.LoadedArtworkCount;
                    if (feed.LoadButton.IsVisible)
                        throw new InvalidOperationException("A healthy feed should load more without a button.");
                    double distance = Math.Min(feed.Scroller.ViewportHeight * 0.75, feed.Scroller.ScrollableHeight / 2);
                    feed.Scroller.ScrollToVerticalOffset(feed.Scroller.ScrollableHeight - distance);
                    var nextPageDeadline = DateTime.UtcNow.AddSeconds(10);
                    while (feed.LoadedArtworkCount == initialArtwork && DateTime.UtcNow < nextPageDeadline)
                        await Task.Delay(150);
                    if (feed.LoadedArtworkCount <= initialArtwork)
                        throw new InvalidOperationException("Scrolling near the end did not prefetch another artwork page.");
                }
                ClickArtwork();
                if (panel.ArtworkHost.IsVisible || !panel.BrowserHost.IsVisible)
                    throw new InvalidOperationException("Artwork shortcut did not switch back to the browser.");
                panel.Dock.Collapsed = true;
                panel.Dock.Refresh();
                ClickArtwork();
                if (!panel.ArtworkHost.IsVisible || panel.Dock.Collapsed || panel.ArtworkHost.Content != feed)
                    throw new InvalidOperationException("Artwork shortcut did not reopen the collapsed feed.");
                var savedSources = settings.ArtworkWebsites;
                SetArtwork(false);
                if (!settings.ArtworkWebsites.SequenceEqual(savedSources))
                    throw new InvalidOperationException("Disabling Artwork removed sources.");
                await Task.Delay(130);
                if (panel.ArtworkHost.IsVisible || !panel.BrowserHost.IsVisible ||
                    await core.ExecuteScriptAsync("Boolean(document.querySelector('main'))") != "true")
                    throw new InvalidOperationException("Returning from the feed did not restore the browser.");
                bool wasTopmost = PureRefDock.IsTopmost(target);
                const uint NoMoveSizeOrActivation = 0x0013;
                try
                {
                    foreach (bool topmost in new[] { true, false })
                    {
                        if (!PureRefDock.SetWindowPos(target, topmost ? -1 : -2, 0, 0, 0, 0, NoMoveSizeOrActivation))
                            throw new InvalidOperationException("Could not change the test board's Always on Top setting.");
                        panel.Dock.Refresh();
                        // The separate test board pumps messages every 80 ms. Allow the board
                        // and the dock to finish their own refresh cycles before failing.
                        await Task.Delay(150);
                        bool InOrder() => PureRefDock.IsTopmost(target) == topmost &&
                            PureRefDock.IsTopmost(panelHandle) == topmost &&
                            PureRefDock.IsTopmost(controlHandle) == topmost &&
                            PureRefDock.IsAbove(controlHandle, panelHandle);
                        for (int retry = 0; retry < 8 && !InOrder(); retry++) await Task.Delay(80);
                        if (!InOrder())
                            throw new InvalidOperationException($"Expected topmost={topmost}. Board={PureRefDock.IsTopmost(target)}, panel={PureRefDock.IsTopmost(panelHandle)}, controls={PureRefDock.IsTopmost(controlHandle)}, above={PureRefDock.IsAbove(controlHandle, panelHandle)}.");
                    }
                }
                finally
                {
                    PureRefDock.SetWindowPos(target, wasTopmost ? -1 : -2, 0, 0, 0, 0, NoMoveSizeOrActivation);
                    panel.Dock.Refresh();
                }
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
        // Simulate a board movement notification during WPF window creation.
        panel.ControlsWindow.SourceInitialized += (_, _) => panel.Dock.Refresh();
        try { panel.Start(); }
        catch (Exception ex) { File.WriteAllText(report, ex.ToString()); return 12; }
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
        var selected = FeedPalette.AddChoices(dialog.Window, "Mint");
        var swatches = (System.Windows.Controls.Panel)dialog.Window.FindName("AccentChoices");
        dialog.Window.Measure(new System.Windows.Size(290, 600));
        dialog.Window.Arrange(new System.Windows.Rect(dialog.Window.DesiredSize));
        if (selected() != "Mint" || swatches.Children.Count != 8) throw new InvalidOperationException("Missing feed colors.");
        ((System.Windows.Controls.RadioButton)swatches.Children[4]).IsChecked = true;
        if (selected() != "Lilac") throw new InvalidOperationException("Feed color selection failed.");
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
        for (int i = 0; i < 20; i++)
        {
            panel.ShowBrowserNotice("Reopen", false, false);
            dock.Toggle();
            await Task.Delay(16);
            dock.Toggle();
            await Task.Delay(16);
            if (!panel.IsVisible || !panel.ControlsWindow.IsVisible || panel.LoadNotice.IsVisible)
                throw new InvalidOperationException($"Sidebar failed to reopen on cycle {i + 1}.");
        }
    }

    private sealed class TestWindow(System.Windows.Window window) : IDisposable
    {
        public System.Windows.Window Window => window;
        public void Dispose() => Window.Close();
    }
}
