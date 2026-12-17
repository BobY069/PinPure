using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace PinPure;

internal sealed record AppearanceSettings(bool Fade = true, int FadeDelay = 5, int FadeOpacity = 12, int SlideDuration = 140,
    string FeedColor = "Mint")
{
    public AppearanceSettings Normalize() => this with
    {
        FeedColor = FeedPalette.Normalize(FeedColor),
        FadeDelay = Math.Clamp(FadeDelay, 1, 30),
        FadeOpacity = Math.Clamp(FadeOpacity, 5, 100),
        SlideDuration = Math.Clamp(SlideDuration, 0, 350)
    };
}

internal sealed class SettingsStore(string root)
{
    private string? IsolationId { get; init; }
    public string CompanionMutex => @"Local\PureRefPinterest.Companion" + IsolationId;
    public string WatcherMutex => @"Local\PureRefPinterest.PortableWatcher" + IsolationId;
    private bool IsDesktopPreview { get; init; }
    public string StartupLink => Path.Combine(
        IsolationId == null || IsDesktopPreview ? Environment.GetFolderPath(Environment.SpecialFolder.Startup) : root,
        IsDesktopPreview ? "PinPure Artwork Preview.lnk" : "PureRef Pinterest Portable Auto-start.lnk");

    public static SettingsStore ForRuntime()
    {
        var preview = Environment.GetEnvironmentVariable("PINPURE_PREVIEW_PROFILE");
        bool desktopPreview = false;
        if (string.IsNullOrWhiteSpace(preview))
        {
            desktopPreview = true;
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "PinPure.preview"))) return new SettingsStore(DefaultRoot);
            preview = DefaultRoot + ".WpfPreview";
        }

        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(preview));
        if (string.Equals(fullPath, DefaultRoot, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a separate folder for a PinPure preview profile.");
        Directory.CreateDirectory(fullPath);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()));
        return new SettingsStore(fullPath)
        {
            IsolationId = "." + Convert.ToHexString(hash.AsSpan(0, 12)),
            IsDesktopPreview = desktopPreview
        };
    }
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PureRefPinterest");
    public string BrowserProfile => Path.Combine(root, "Browser");
    public string Images => Path.Combine(root, "Images");
    public string? PureRefPath => Read("PureRef.path")?.Trim() is { } path && IsPureRef(path) ? path : null;
    public bool AutoOpen => PureRefPath != null && !File.Exists(Path.Combine(root, "PortableAutoOpen.disabled"));
    public List<string> Shortcuts => ReadList("Shortcuts.json");
    public List<string> Websites => ReadList("Websites.json");
    public List<string>? PaletteSchemes => File.Exists(Path.Combine(root, "PaletteSchemes.json"))
        ? ReadList("PaletteSchemes.json")
        : File.Exists(Path.Combine(root, "PaletteHarmony.enabled")) ? null : [];
    public void SavePaletteSchemes(IEnumerable<string> names) =>
        Write("PaletteSchemes.json", JsonSerializer.Serialize(names));

    public int PaletteCount
    {
        get
        {
            try { return int.TryParse(Read("PaletteCount.txt"), out int n) ? Math.Clamp(n, 2, 10) : 5; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 5; }
        }
    }
    public void SavePaletteCount(int n) => Write("PaletteCount.txt", n.ToString());

    public bool ShowPoses => File.Exists(Path.Combine(root, "Posemaniacs.enabled"));
    public bool ShowPalette => File.Exists(Path.Combine(root, "Palette.enabled"));
    public bool ArtworkEnabled => File.Exists(Path.Combine(root, "Artwork.enabled"));
    public void SetShowPoses(bool enabled) => SetIcon("Posemaniacs.enabled", enabled);
    public void SetShowPalette(bool enabled) => SetIcon("Palette.enabled", enabled);
    public void SetArtworkEnabled(bool enabled) => SetIcon("Artwork.enabled", enabled);

    private void SetIcon(string name, bool enabled)
    {
        if (enabled) Write(name, "enabled");
        else File.Delete(Path.Combine(root, name));
    }

    public bool HideAi => File.Exists(Path.Combine(root, "ArtworkHideAi.enabled"));
    public void SaveHideAi(bool enabled)
    {
        if (enabled) Write("ArtworkHideAi.enabled", "enabled");
        else File.Delete(Path.Combine(root, "ArtworkHideAi.enabled"));
    }

    public List<string> ArtworkWebsites => ReadList("ArtworkWebsites.json");

    private const string ExclusionsFile = "ArtworkExcludedTags.txt";
    public string LoadExcludedTags()
    {
        try { return Read(ExclusionsFile) ?? ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    public void SaveExcludedTags(string excluded)
    {
        if (excluded.Length == 0) File.Delete(Path.Combine(root, ExclusionsFile));
        else Write(ExclusionsFile, excluded);
    }

    public static bool IsPureRef(string? path) => File.Exists(path) &&
        string.Equals(Path.GetFileName(path), "PureRef.exe", StringComparison.OrdinalIgnoreCase);

    public void SavePureRef(string path)
    {
        if (!IsPureRef(path)) throw new ArgumentException("Choose the PureRef.exe file.");
        if (!File.Exists(Path.Combine(root, "PureRef.path"))) SetAutoOpen(false);
        Write("PureRef.path", path);
    }

    public void SaveShortcuts(List<string> items) => Write("Shortcuts.json", JsonSerializer.Serialize(items));
    public void SaveWebsites(List<string> items) => Write("Websites.json", JsonSerializer.Serialize(items));
    public void SaveArtworkWebsites(List<string> items) => Write("ArtworkWebsites.json", JsonSerializer.Serialize(items));

    private const string AccessFile = "Rule34.access";

    public (Rule34Access? Access, bool Remember) LoadRule34()
    {
        try
        {
            var stored = Read(AccessFile);
            if (stored == null) return (null, true);
            if (stored == "session") return (null, false);
            var clear = ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser);
            try { return (JsonSerializer.Deserialize<Rule34Access>(clear), true); }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException or IOException or UnauthorizedAccessException)
        {
            return (null, true);
        }
    }

    public void SaveRule34(Rule34Access? access, bool remember)
    {
        if (!remember) { Write(AccessFile, "session"); return; }
        if (access == null) { File.Delete(Path.Combine(root, AccessFile)); return; }
        var clear = JsonSerializer.SerializeToUtf8Bytes(access);
        try
        {
            var encrypted = ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser);
            Write(AccessFile, Convert.ToBase64String(encrypted));
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    public AppearanceSettings LoadAppearance()
    {
        try
        {
            return Read("Appearance.json") is { } json
                ? JsonSerializer.Deserialize<AppearanceSettings>(json)?.Normalize() ?? new()
                : new();
        }
        catch (JsonException) { return new(); }
        catch (IOException) { return new(); }
    }

    public void SaveAppearance(AppearanceSettings value) =>
        Write("Appearance.json", JsonSerializer.Serialize(value.Normalize()));

    public void SetAutoOpen(bool enabled)
    {
        if (enabled && PureRefPath == null)
            throw new InvalidOperationException("Find the PureRef path first. Choose Browse for PureRef... and select PureRef.exe.");
        if (enabled) File.Delete(Path.Combine(root, "PortableAutoOpen.disabled"));
        else Write("PortableAutoOpen.disabled", "disabled");
    }

    private string? Read(string name)
    {
        var path = Path.Combine(root, name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    private List<string> ReadList(string name)
    {
        try
        {
            var value = Read(name);
            return value == null ? [] : JsonSerializer.Deserialize<List<string>>(value)?.Where(x => !string.IsNullOrWhiteSpace(x)).ToList() ?? [];
        }
        catch (JsonException) { return []; }
        catch (IOException) { return []; }
    }

    private void Write(string name, string value)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, value);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
