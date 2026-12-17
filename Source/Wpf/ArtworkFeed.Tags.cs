using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;

namespace PinPure;

internal sealed record TagHint(string Name, long? Count)
{
    public string CountText => Count?.ToString("N0", CultureInfo.InvariantCulture) ?? "";

    internal static IReadOnlyList<TagHint> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new List<TagHint>();
        if (document.RootElement.ValueKind != JsonValueKind.Array) return result;
        foreach (var row in document.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("value", out var value) ||
                value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 and <= 150 } name ||
                FeedOptions.NormalizeTags(name) != name.ToLowerInvariant() || name.Contains(' ')) continue;
            var label = row.TryGetProperty("label", out var field) && field.ValueKind == JsonValueKind.String
                ? field.GetString() ?? "" : "";
            var digits = Regex.Match(label, @"\(([\d,]+)\)\s*$").Groups[1].Value;
            result.Add(new(name, long.TryParse(digits, NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out long count) ? count : null));
            if (result.Count == 6) break;
        }
        return result;
    }
}

public partial class ArtworkFeed
{
    private CancellationTokenSource? hintRequest;
    private bool editingTag;

    private void ConfigureTagHints()
    {
        foreach (var box in new[] { TagBox, ExcludeBox })
        {
            box.TextChanged += (_, _) => { if (box.IsKeyboardFocused) QueueHints(box); };
            box.GotKeyboardFocus += (_, _) => QueueHints(box);
            box.LostKeyboardFocus += (_, _) => CancelHints();
            box.PreviewKeyDown += TagKeyDown;
        }
        Hints.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject hit &&
                ItemsControl.ContainerFromElement(Hints, hit) is ListBoxItem { Content: TagHint hint })
            {
                e.Handled = true;
                AcceptHint(TagPopup.PlacementTarget == ExcludeRow ? ExcludeBox : TagBox, hint);
            }
        };
        TagPopup.Opened += (_, _) => RaiseMenu(Hints);
    }

    private void TagKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (TagPopup.IsOpen && Hints.Items.Count > 0)
        {
            if (e.Key is Key.Down or Key.Up)
            {
                int count = Hints.Items.Count;
                int index = Hints.SelectedIndex;
                Hints.SelectedIndex = e.Key == Key.Down ? (index + 1) % count : index <= 0 ? count - 1 : index - 1;
                Hints.ScrollIntoView(Hints.SelectedItem);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Tab || (e.Key == Key.Enter && Hints.SelectedIndex >= 0))
            {
                AcceptHint((TextBox)sender, (TagHint)Hints.Items[Math.Max(0, Hints.SelectedIndex)]);
                e.Handled = true;
                return;
            }
        }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ApplyOptions();
    }

    private void CancelHints()
    {
        hintRequest?.Cancel();
        hintRequest = null;
        TagPopup.IsOpen = false;
        Hints.ItemsSource = null;
    }

    internal static (int Start, int End, string Prefix) CurrentTag(string text, int caret)
    {
        int start = caret, end = caret;
        while (start > 0 && text[start - 1] is not (' ' or ',')) start--;
        while (end < text.Length && text[end] is not (' ' or ',')) end++;
        if (start < caret && text[start] == '-') start++;
        return (start, end, text[start..caret]);
    }

    private async void QueueHints(TextBox box)
    {
        CancelHints();
        if (editingTag || !box.IsKeyboardFocused || !box.IsVisible || activeRun == null) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(activeRun.Token);
        hintRequest = request;
        request.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            await Task.Delay(300, request.Token);
            var (_, _, prefix) = CurrentTag(box.Text, box.CaretIndex);
            if (prefix.Length is < 2 or > 80 || FeedOptions.NormalizeTags(prefix) != prefix.ToLowerInvariant()) return;
            string url = "https://api.rule34.xxx/autocomplete.php?q=" + Uri.EscapeDataString(prefix);
            string json = await api.GetStringAsync(url, request.Token);
            if (request.IsCancellationRequested || hintRequest != request ||
                CurrentTag(box.Text, box.CaretIndex).Prefix != prefix) return;
            var suggestions = TagHint.Parse(json);
            if (suggestions.Count == 0) return;
            TagPopup.PlacementTarget = box == ExcludeBox ? ExcludeRow : TagRow;
            Hints.ItemsSource = suggestions;
            TagPopup.IsOpen = true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            // Suggestions are optional. Enter and Go still run the typed search.
        }
        finally { if (hintRequest == request) hintRequest = null; }
    }

    private void AcceptHint(TextBox box, TagHint hint)
    {
        string text = box.Text;
        var (start, end, _) = CurrentTag(text, box.CaretIndex);
        CancelHints();
        editingTag = true;
        try
        {
            string before = text[..start] + hint.Name + " ";
            box.Text = before + text[end..].TrimStart(' ', ',');
            box.CaretIndex = before.Length;
        }
        finally { editingTag = false; }
    }

    // Raise only the transient popup window, never change the host's Always on Top setting.
    private void RaiseMenu(FrameworkElement content)
    {
        if (PresentationSource.FromVisual(content) is HwndSource source &&
            source != PresentationSource.FromVisual(this))
            PureRefDock.SetWindowPos(source.Handle, -1, 0, 0, 0, 0, 0x0013);
    }

    internal ContextMenu CreateCardMenu(Artwork artwork)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("ArtworkMenu"), Placement = PlacementMode.MousePoint };
        var open = new MenuItem { Header = "Open source", Tag = "\u2197" };
        open.Click += (_, _) => Program.Launch(artwork.Page.AbsoluteUri)?.Dispose();
        menu.Items.Add(open);
        menu.Opened += (_, _) =>
        {
            FeedPalette.Apply(menu.Resources, feedColor);
            RaiseMenu(menu);
            if (menu.Items.Count > 1 || string.IsNullOrWhiteSpace(artwork.Tags)) return;
            menu.Items.Add(new MenuItem { Header = "Add tag to filter", IsEnabled = false });
            foreach (string tag in FeedOptions.NormalizeTags(artwork.Tags).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var choice = new MenuItem { Header = tag, ToolTip = tag, Tag = "+" };
                choice.Click += (_, _) => Dispatcher.InvokeAsync(() =>
                {
                    if (activeRun == null) return;
                    TagBox.Text = FeedOptions.NormalizeTags(TagBox.Text + " " + tag);
                    FilterToggle.IsChecked = true;
                    TagBox.CaretIndex = TagBox.Text.Length;
                    TagBox.Focus();
                });
                menu.Items.Add(choice);
            }
        };
        return menu;
    }
}
