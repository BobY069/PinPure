using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PinPure;

internal static class FeedPalette
{
    private static readonly Dictionary<string, string> Colors = new()
    {
        ["Gray"] = "#DDDDDD", ["Mint"] = "#88E4C5", ["Sky"] = "#87D8FF", ["Blue"] = "#99B4FF",
        ["Lilac"] = "#C8AAFF", ["Rose"] = "#FFA4CA", ["Coral"] = "#FFAC91", ["Gold"] = "#FFD37B"
    };

    internal static string Normalize(string? name) => name != null && Colors.ContainsKey(name) ? name : "Mint";
    internal static string Hex(string name) => Colors[Normalize(name)];

    internal static Func<string> AddChoices(Window dialog, string current)
    {
        var choices = (Panel)dialog.FindName("AccentChoices");
        string selected = Normalize(current);
        foreach (var (name, hex) in Colors)
        {
            var button = new RadioButton
            {
                ToolTip = name, Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                IsChecked = name == selected
            };
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.Checked += (_, _) => selected = name;
            choices.Children.Add(button);
        }
        return () => selected;
    }

    internal static void Apply(ResourceDictionary resources, string name)
    {
        var color = (Color)ColorConverter.ConvertFromString(Hex(name));
        Color Tint(double amount) => Color.FromRgb(
            (byte)(24 + (color.R - 24) * amount), (byte)(27 + (color.G - 27) * amount),
            (byte)(32 + (color.B - 32) * amount));
        resources["Accent"] = new SolidColorBrush(color);
        resources["AccentSoft"] = new SolidColorBrush(Tint(.18));
        resources["AccentEdge"] = new SolidColorBrush(Tint(.55));
        resources["AccentGlow"] = Tint(.13);
    }
}
