using System.Collections.ObjectModel;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PinPure;

public partial class ArtworkSourcesDialog : Window
{
    private readonly ObservableCollection<ArtworkSource> selected;
    internal IReadOnlyList<ArtworkSource> Selected => selected;
    internal Rule34Access? Access { get; private set; }

    internal ArtworkSourcesDialog(IEnumerable<ArtworkSource> initial, Rule34Access? access)
    {
        InitializeComponent();
        selected = new(initial);
        SourceList.ItemsSource = selected;
        Rule34User.Text = access?.UserId ?? "";
        Rule34Key.Password = access?.ApiKey ?? "";
        UpdateCredentials();
        DataObject.AddPastingHandler(Rule34User, PasteCredentials);
        DataObject.AddPastingHandler(Rule34Key, PasteCredentials);
        Rule34Key.PasswordChanged += (_, _) => UpdateKeyStatus();
        UpdateKeyStatus();
        PasteKey.Click += (_, _) =>
        {
            try { ApplyKeyPaste(Clipboard.GetText()); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                Error.Text = "Clipboard busy. Try Paste key again.";
            }
        };
        RemoveButton.IsEnabled = false;
        SourceList.SelectionChanged += (_, _) => RemoveButton.IsEnabled = SourceList.SelectedItem != null;
        AddButton.Click += (_, _) => AddAddress();
        AddRule34.Click += (_, _) =>
        {
            AddSource(ArtworkSource.Rule34);
            Rule34User.Focus();
        };
        Address.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            AddAddress();
        };
        RemoveButton.Click += (_, _) =>
        {
            if (SourceList.SelectedItem is ArtworkSource source) selected.Remove(source);
            UpdateCredentials();
        };
        SaveButton.Click += (_, _) =>
        {
            if (Address.Text.Trim().Length > 0 && !AddAddress()) return;
            var (id, key) = ReadCredentials(Rule34User.Text, Rule34Key.Password);
            if (selected.Any(source => source.NeedsRule34Access) && (id.Length > 0 || key.Length > 0))
            {
                if (id.Length is < 1 or > 20 || !id.All(char.IsAsciiDigit))
                {
                    Error.Text = "User ID needs the digits after user_id=, or paste the full line into API key.";
                    Rule34User.Focus();
                    return;
                }
                if (key.Length == 0 || key.Length > 2048 || key.Any(char.IsControl))
                {
                    Error.Text = key.Length == 0 ? "No API key was found. Copy the key from Rule34 Account Options."
                        : "That paste contains extra text. Copy just the API key or the API line from Rule34.";
                    Rule34Key.Focus();
                    return;
                }
                Access = new Rule34Access(id, key);
            }
            DialogResult = true;
        };
        Loaded += (_, _) => Address.Focus();
    }

    private void UpdateKeyStatus()
    {
        KeyStatus.Text = ReadCredentials("", Rule34Key.Password).ApiKey.Length > 0
            ? "API key entered (unverified)" : "API key required";
        Error.Text = "";
    }

    private void PasteCredentials(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText) ||
            e.DataObject.GetData(DataFormats.UnicodeText) is not string text) return;
        if (ReferenceEquals(sender, Rule34Key))
        {
            e.CancelCommand();
            ApplyKeyPaste(text);
            return;
        }
        string input = CleanCredential(text);
        string? id = NamedCredential(input, "user_id"), key = NamedCredential(input, "api_key");
        if (id == null && key == null) return;

        e.CancelCommand();
        if (id != null) Rule34User.Text = id;
        if (key != null) Rule34Key.Password = key;
        Error.Text = "";
    }

    internal void ApplyKeyPaste(string text)
    {
        var (id, key) = ReadCredentials("", text);
        if (key.Length == 0 || key.Any(char.IsControl) || key.Length > 2048 ||
            Regex.IsMatch(key, @"^(?:api[ _-]*key\s*[:=]?|[*•]+)$", RegexOptions.IgnoreCase))
        {
            Error.Text = string.IsNullOrWhiteSpace(text) ? "Clipboard has no text. Copy the key first."
                : id.Length > 0 ? "Found a user ID without a usable key. Copy the key separately."
                : "Copy the actual key, without the page address, label or masked dots.";
            return;
        }
        if (id.Length > 0) Rule34User.Text = id;
        Rule34Key.Password = key;
        UpdateKeyStatus();
    }
    internal static (string UserId, string ApiKey) ReadCredentials(string userField, string keyField)
    {
        string user = CleanCredential(userField);
        string key = CleanCredential(keyField);
        return (NamedCredential(user, "user_id") ?? NamedCredential(key, "user_id") ?? (NamedCredential(user, "api_key") == null ? PlainCredential(user) : ""),
            NamedCredential(key, "api_key") ?? NamedCredential(user, "api_key") ?? (NamedCredential(key, "user_id") == null ? PlainCredential(key) : ""));
    }

    private static string CleanCredential(string input) =>
        WebUtility.HtmlDecode(input).Replace("\u200b", "").Replace("\ufeff", "")
            .Replace('“', '"').Replace('”', '"').Replace('‘', '\'').Replace('’', '\'').Trim();

    private static string? NamedCredential(string input, string name)
    {
        string label = name == "user_id" ? @"user[\s_-]*id" : @"api[\s_-]*key";
        var match = Regex.Match(input,
            $"""(?<![\w-]){label}["']?(?:[ \t]*[:=][ \t]*|[ \t]*(?=\r?\n))(?:\r?\n[ \t]*)?(?!(?:user[ _-]*id|api[ _-]*key)\s*[:=])(?:"([^"\r\n]*)"|'([^'\r\n]*)'|([^\s&#<>"']+))""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        string value = match.Groups[1].Success ? match.Groups[1].Value :
            match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
        return Uri.UnescapeDataString(value.Trim().Trim((char)96));
    }

    private static string PlainCredential(string input) =>
        input.Contains("://", StringComparison.Ordinal) ? "" : input.Trim('"', '\'', (char)96);

    private void UpdateCredentials()
    {
        bool enabled = selected.Any(source => source.NeedsRule34Access);
        Rule34Fields.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        Suggestions.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool AddAddress()
    {
        if (ArtworkSource.FromWebsite(Address.Text) is not { } source)
        {
            Error.Text = FloatingControls.ParseWebsite(Address.Text)?.IdnHost is "pixiv.net" or "www.pixiv.net"
                ? "Try pixiv.net or a public Pixiv artist, artwork, tag or ranking link."
                : "Enter an HTTPS website or feed URL.";
            return false;
        }

        AddSource(source);
        Address.Clear();
        return true;
    }

    private void AddSource(ArtworkSource source)
    {
        var existing = selected.FirstOrDefault(item => item.Website == source.Website);
        if (existing == null) selected.Add(source);
        SourceList.SelectedItem = existing ?? source;
        UpdateCredentials();
        Error.Text = "";
    }
}
