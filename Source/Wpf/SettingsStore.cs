using System.IO;
using System.Text.Json;

namespace PinPure;

internal sealed class SettingsStore(string root)
{
    public const string CompanionMutex = @"Local\PureRefPinterest.Companion";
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
