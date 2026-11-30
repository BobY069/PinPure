using System.IO;
using System.Text.Json;

namespace PinPure;

internal sealed record AppearanceSettings(bool Fade = true, int FadeDelay = 5, int FadeOpacity = 12, int SlideDuration = 140)
{
    public AppearanceSettings Normalize() => this with
    {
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
    public string StartupLink => Path.Combine(
        IsolationId == null ? Environment.GetFolderPath(Environment.SpecialFolder.Startup) : root,
        "PureRef Pinterest Portable Auto-start.lnk");

    public static SettingsStore ForRuntime()
    {
        var preview = Environment.GetEnvironmentVariable("PINPURE_PREVIEW_PROFILE");
        if (string.IsNullOrWhiteSpace(preview))
        {
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "PinPure.preview"))) return new SettingsStore(DefaultRoot);
            preview = DefaultRoot + ".WpfPreview";
        }

        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(preview));
        if (string.Equals(fullPath, DefaultRoot, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a separate folder for a PinPure preview profile.");
        Directory.CreateDirectory(fullPath);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()));
        return new SettingsStore(fullPath) { IsolationId = "." + Convert.ToHexString(hash.AsSpan(0, 12)) };
    }
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PureRefPinterest");
    public string BrowserProfile => Path.Combine(root, "Browser");
    public string Images => Path.Combine(root, "Images");
    public string? PureRefPath => Read("PureRef.path")?.Trim() is { } path && IsPureRef(path) ? path : null;
    public bool AutoOpen => PureRefPath != null && !File.Exists(Path.Combine(root, "PortableAutoOpen.disabled"));
    public List<string> Shortcuts => ReadList("Shortcuts.json");
    public List<string> Websites => ReadList("Websites.json");

    public static bool IsPureRef(string? path) => File.Exists(path) &&
        string.Equals(Path.GetFileName(path), "PureRef.exe", StringComparison.OrdinalIgnoreCase);

    public void SavePureRef(string path)
    {
        if (!IsPureRef(path)) throw new ArgumentException("Choose the PureRef.exe file.");
        Write("PureRef.path", path);
    }

    public void SaveShortcuts(List<string> items) => Write("Shortcuts.json", JsonSerializer.Serialize(items));
    public void SaveWebsites(List<string> items) => Write("Websites.json", JsonSerializer.Serialize(items));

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
