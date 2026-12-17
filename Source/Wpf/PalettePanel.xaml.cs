using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;

namespace PinPure;

public partial class PalettePanel : UserControl
{
    internal string Caption { get; private set; } = "";
    private int selected, seed;
    private static readonly (string Name, int[] Offsets)[] schemes =
    [
        ("Random", []),
        ("Analogous", [-48,48]),
        ("Complementary", [0,180]),
        ("Split complementary", [0,150,210]),
        ("Triadic", [0,120,240])
    ];

    internal PalettePanel(SettingsStore settings)
    {
        InitializeComponent();
        var saved = settings.PaletteSchemes;
        Harmony.Click += (_, _) => Choices.IsOpen = true;
        Choices.CustomPopupPlacementCallback = (menu, button, _) =>
            [new CustomPopupPlacement(new Point(button.Width + 4, button.Height - menu.Height), PopupPrimaryAxis.Vertical)];
        Choices.Opened += (_, _) =>
        {
            Harmony.IsHitTestVisible = false;
            if (PresentationSource.FromVisual(Checks) is HwndSource popup &&
                popup != PresentationSource.FromVisual(this))
                PureRefDock.SetWindowPos(popup.Handle, -1, 0, 0, 0, 0, 0x0013);
        };
        Choices.Closed += (_, _) => Harmony.IsHitTestVisible = true;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Choices.IsOpen = false; };
        selected = saved == null ? 1 : Math.Max(0, Array.FindIndex(schemes, s => s.Name == saved.FirstOrDefault()));
        foreach (var scheme in schemes)
        {
            var check = new RadioButton
            {
                Content = scheme.Name == "Split complementary" ? "Split comp." : scheme.Name,
                ToolTip = scheme.Name, IsChecked = scheme.Name == schemes[selected].Name,
                Cursor = Cursors.Hand
            };
            Checks.Children.Add(check);
            check.Checked += (_, _) =>
            {
                selected = Checks.Children.IndexOf(check);
                Randomize();
                try { settings.SavePaletteSchemes([scheme.Name]); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                { Harmony.ToolTip = "Could not save preference"; }
            };
        }
        Shuffle.Click += (_, _) => Randomize();
        Dismiss.Click += (_, _) => Hide();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
        Grip.DragDelta += (_, e) => Height = Math.Clamp(ActualHeight - e.VerticalChange, MinHeight, MaxHeight);
        SetCount(settings.PaletteCount);
        Fewer.Click += (_, _) => Adjust(-1);
        More.Click += (_, _) => Adjust(1);
        void Adjust(int delta)
        {
            SetCount(Math.Clamp(Swatches.Columns + delta, 2, 10));
            RenderColors();
            try { settings.SavePaletteCount(Swatches.Columns); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            { Harmony.ToolTip = "Could not save preference"; }
        }
    }

    private void SetCount(int count)
    {
        CountLabel.Text = count.ToString();
        Fewer.IsEnabled = count > 2;
        More.IsEnabled = count < 10;
        Swatches.Columns = count;
        while (Swatches.Children.Count > count) Swatches.Children.RemoveAt(count);
        while (Swatches.Children.Count < count)
        {
            var tile = new Button { Margin = new Thickness(1), Padding = new Thickness(0), Cursor = Cursors.Hand };
            ToolTipService.SetInitialShowDelay(tile, 80);
            tile.MouseLeave += (_, _) => tile.ToolTip = tile.Tag;
            tile.Click += (_, _) =>
            {
                try { Clipboard.SetText((string)tile.Tag); tile.ToolTip = "Copied " + tile.Tag; }
                catch (System.Runtime.InteropServices.ExternalException) { tile.ToolTip = "Clipboard busy"; }
            };
            Swatches.Children.Add(tile);
        }
    }

    internal void OpenOrShuffle()
    {
        Randomize();
        Visibility = Visibility.Visible;
    }

    internal void Hide() => Visibility = Visibility.Collapsed;

    private void Randomize()
    {
        seed = Random.Shared.Next();
        RenderColors();
    }

    private void RenderColors()
    {
        var rng = new Random(seed);
        var scheme = schemes[selected];
        double hue = rng.NextDouble() * 360;
        double saturation = .48 + rng.NextDouble() * .42;
        Caption = scheme.Name;
        Harmony.ToolTip = "Color theory · " + Caption;
        for (int i = 0; i < Swatches.Columns; i++)
        {
            double t = (double)i / (Swatches.Columns - 1);
            var offset = scheme.Name == "Analogous" ? scheme.Offsets[0] + (scheme.Offsets[1] - scheme.Offsets[0]) * t
                : selected == 0 ? 0 : scheme.Offsets[i % scheme.Offsets.Length];
            var color = selected != 0 ? Hsl(hue + offset, saturation, .21 + .62 * t)
                : Color.FromRgb((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
            var tile = (Button)Swatches.Children[i];
            tile.Background = new SolidColorBrush(color);
            tile.ToolTip = tile.Tag = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            System.Windows.Automation.AutomationProperties.SetName(tile, "Copy " + tile.Tag);
        }
    }

    private static Color Hsl(double hue, double saturation, double lightness)
    {
        byte Channel(int n)
        {
            double k = (n + (hue + 360) / 30) % 12;
            double a = saturation * Math.Min(lightness, 1 - lightness);
            return (byte)Math.Round(255 * (lightness - a * Math.Clamp(Math.Min(k - 3, 9 - k), -1, 1)));
        }
        return Color.FromRgb(Channel(0), Channel(8), Channel(4));
    }
}
