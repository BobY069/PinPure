using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace PinPure;

internal sealed class FloatingControls
{
    private readonly PanelWindow panel;
    private readonly Window owner;
    private readonly SettingsStore settings;
    private readonly DockController dock;
    private readonly BrowserController browser;
    private readonly List<string> shortcuts;
    private readonly List<Uri> sites;
    private readonly Dictionary<string, BitmapSource?> icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Style buttonStyle;
    private int selected;

    public ContextMenu Menu { get; }

    public FloatingControls(PanelWindow panel, Window owner, SettingsStore settings, DockController dock, BrowserController browser)
    {
        this.panel = panel;
        this.owner = owner;
        this.settings = settings;
        this.dock = dock;
        this.browser = browser;
        shortcuts = settings.Shortcuts;
        sites = settings.Websites.Select(ParseWebsite).OfType<Uri>().Distinct().ToList();
        buttonStyle = (Style)panel.FindResource(typeof(Button));
        Menu = new ContextMenu { Style = (Style)panel.FindResource("DockOptionsMenu") };

        Item("Add shortcut...", AddShortcut);
        Item("Add website...", AddWebsite);
        var cycle = Item("Move Pinterest to next side", dock.Cycle);
        var nav = Item("Show Pinterest navigation", null, check: true);
        nav.Click += async (_, _) => await browser.SetNavigation(nav.IsChecked);
        var auto = Item("Open with PureRef", null, check: true);
        auto.Click += (_, _) => Guard(() => SetAutoOpen(auto));
        var browse = Item("Browse for PureRef...", Browse);
        Item("Appearance...", Appearance);
        Item("About", About);
        Item("Close sidebar", panel.Close);
        Menu.Opened += (_, _) =>
        {
            cycle.IsEnabled = dock.Available.Length > 1;
            auto.IsChecked = settings.AutoOpen && AutoLaunch.IsInstalled(settings);
            browse.ToolTip = settings.PureRefPath;
        };

        panel.AppLauncher.Click += (_, _) => Guard(() => { if (shortcuts.Count > 0) Program.Launch(shortcuts[selected])?.Dispose(); });
        panel.AppLauncher.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (shortcuts.Count == 0) return;
            Guard(() =>
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    var updated = shortcuts.ToList();
                    updated.RemoveAt(selected);
                    settings.SaveShortcuts(updated);
                    shortcuts.RemoveAt(selected);
                    selected = Math.Max(0, Math.Min(selected, shortcuts.Count - 1));
                }
                else selected = (selected + 1) % shortcuts.Count;
                UpdateLauncher();
                dock.Refresh();
            });
        };
        UpdateWebsites();
    }

    private MenuItem Item(string label, Action? action, bool check = false)
    {
        var item = new MenuItem { Header = label, IsCheckable = check, Style = (Style)panel.FindResource("DockOption") };
        if (action != null) item.Click += (_, _) => Guard(action);
        Menu.Items.Add(item);
        return item;
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(owner, ex.Message, "PinPure"); }
    }

    private void Browse()
    {
        if (Program.BrowseForPureRef(owner, settings.PureRefPath) is not { } path) return;
        settings.SavePureRef(path);
        if (settings.AutoOpen && AutoLaunch.Install(settings)) AutoLaunch.StartWatcher();
    }

    private void SetAutoOpen(MenuItem option)
    {
        try
        {
            if (option.IsChecked)
            {
                if (settings.PureRefPath == null) settings.SetAutoOpen(true);
                AutoLaunch.Install(settings, replaceExisting: true);
                settings.SetAutoOpen(true);
                AutoLaunch.StartWatcher();
            }
            else
            {
                settings.SetAutoOpen(false);
                AutoLaunch.Uninstall(settings);
            }
        }
        finally { option.IsChecked = settings.AutoOpen && AutoLaunch.IsInstalled(settings); }
    }

    private void AddShortcut()
    {
        var dialog = new OpenFileDialog { Title = "Choose a file or app", Filter = "All files (*.*)|*.*" };
        if (dialog.ShowDialog(owner) != true) return;
        int index = shortcuts.FindIndex(path => StringComparer.OrdinalIgnoreCase.Equals(path, dialog.FileName));
        if (index < 0)
        {
            settings.SaveShortcuts([.. shortcuts, dialog.FileName]);
            index = shortcuts.Count;
            shortcuts.Add(dialog.FileName);
        }
        selected = index;
        UpdateLauncher();
        dock.Refresh();
    }

    private void UpdateLauncher()
    {
        var button = panel.AppLauncher;
        button.Visibility = shortcuts.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        owner.Height = (shortcuts.Count == 0 ? 50 : 74) + Math.Min(5, sites.Count) * 23;
        if (shortcuts.Count == 0) return;
        string path = shortcuts[selected];
        string name = Path.GetFileNameWithoutExtension(path);
        if (!icons.TryGetValue(path, out var bitmap))
        {
            nint icon = File.Exists(path) ? PureRefDock.GetSmallFileIcon(path) : 0;
            if (icon != 0)
            {
                try
                {
                    bitmap = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
                    bitmap.Freeze();
                }
                finally { PureRefDock.DestroyIcon(icon); }
            }
            icons[path] = bitmap;
        }
        button.Content = bitmap != null ? new Image { Source = bitmap, Width = 16, Height = 16 } : name.Length == 0 ? "?" : name[..1];
        button.ToolTip = $"Open {name}\nRight-click to switch shortcuts\nShift + right-click to remove this shortcut";
        AutomationProperties.SetName(button, "Open " + name);
    }

    internal static Uri? ParseWebsite(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" &&
            uri.Host.Length > 0 && uri.UserInfo.Length == 0 ? uri : null;
    }

    private void AddWebsite()
    {
        var dialog = UiAssets.Dialog("Website.xaml");
        dialog.Owner = owner;
        var text = (TextBox)dialog.FindName("WebsiteAddress");
        var error = (TextBlock)dialog.FindName("WebsiteError");
        var confirm = (Button)dialog.FindName("ConfirmWebsite");
        ((Button)dialog.FindName("CancelWebsite")).Style = buttonStyle;
        confirm.Style = buttonStyle;
        dialog.ContentRendered += (_, _) => text.Focus();
        Uri? added = null;
        confirm.Click += (_, _) =>
        {
            try
            {
                var uri = ParseWebsite(text.Text) ?? throw new ArgumentException("Enter a valid address, such as example.com.");
                if (!sites.Contains(uri))
                {
                    settings.SaveWebsites([.. sites.Select(site => site.AbsoluteUri), uri.AbsoluteUri]);
                    sites.Add(uri);
                }
                added = uri;
                dialog.DialogResult = true;
            }
            catch (Exception ex)
            {
                error.Text = ex.Message;
                error.Visibility = Visibility.Visible;
                text.Focus();
            }
        };
        if (dialog.ShowDialog() != true || added == null) return;
        owner.Dispatcher.InvokeAsync(() =>
        {
            if (!owner.IsLoaded) return;
            UpdateWebsites(added);
            dock.Refresh();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void UpdateWebsites(Uri? reveal = null)
    {
        panel.WebsiteButtons.Children.Clear();
        foreach (var uri in sites)
        {
            string host = uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host;
            var button = new Button
            {
                Style = buttonStyle, Width = 20, Height = 20, Padding = new(0), Margin = new(3, 0, 3, 3),
                Content = new TextBlock
                {
                    Text = host[..1].ToUpperInvariant(),
                    Foreground = panel.Foreground
                },
                Tag = uri,
                ToolTip = $"Open {uri.Host}\nRight-click to return to Pinterest\nShift + right-click to remove this website"
            };
            AutomationProperties.SetName(button, "Open " + uri.Host);
            button.Click += async (_, _) => await SelectWebsite(uri);
            button.PreviewMouseRightButtonUp += async (_, e) =>
            {
                e.Handled = true;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    Guard(() => RemoveWebsite(uri));
                    return;
                }
                await SelectWebsite(BrowserController.Pinterest);
            };
            panel.WebsiteButtons.Children.Add(button);
        }
        panel.WebsiteList.Visibility = sites.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateLauncher();
        if (owner.IsVisible) owner.UpdateLayout();
        if (reveal != null)
        {
            var button = panel.WebsiteButtons.Children.OfType<Button>().First(item => Equals(item.Tag, reveal));
            owner.Dispatcher.InvokeAsync(button.BringIntoView, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void RemoveWebsite(Uri uri)
    {
        settings.SaveWebsites(sites.Where(site => site != uri).Select(site => site.AbsoluteUri).ToList());
        sites.Remove(uri);
        UpdateWebsites();
        dock.Refresh();
        if (browser.RequestedPage == uri) _ = browser.Navigate(BrowserController.Pinterest);
    }

    private async Task SelectWebsite(Uri uri)
    {
        if (dock.Available.Length == 0) return;
        var navigation = browser.Navigate(uri);
        dock.Open();
        await navigation;
    }

    private void Appearance()
    {
        var dialog = UiAssets.Dialog("Appearance.xaml");
        dialog.Owner = owner;
        var fade = (CheckBox)dialog.FindName("Fade");
        var delay = (Slider)dialog.FindName("FadeDelay");
        var opacity = (Slider)dialog.FindName("FadeOpacity");
        var slide = (Slider)dialog.FindName("SlideDuration");
        var save = (Button)dialog.FindName("SaveAppearance");
        ((Button)dialog.FindName("CancelAppearance")).Style = buttonStyle;
        save.Style = buttonStyle;
        var current = settings.LoadAppearance();
        fade.IsChecked = current.Fade;
        delay.Value = current.FadeDelay;
        opacity.Value = current.FadeOpacity;
        slide.Value = current.SlideDuration;
        save.Click += (_, _) => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true) return;
        var updated = new AppearanceSettings(fade.IsChecked == true, (int)delay.Value, (int)opacity.Value, (int)slide.Value);
        settings.SaveAppearance(updated);
        panel.ApplyAppearance(updated);
    }

    private void About()
    {
        var dialog = UiAssets.Dialog("About.xaml");
        dialog.Owner = owner;
        ((Image)dialog.FindName("AboutPicture")).Source = new BitmapImage(UiAssets.Resource("About.png"));
        ((Button)dialog.FindName("CloseAbout")).Style = buttonStyle;
        foreach (var name in new[] { "FacebookLink", "XLink" })
        {
            var button = (Button)dialog.FindName(name);
            button.Style = buttonStyle;
            button.Click += (_, _) => Guard(() => Program.Launch((string)button.Tag)?.Dispose());
        }
        dialog.ShowDialog();
    }
}
