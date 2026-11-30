using System.IO;
using System.Windows;
using System.Windows.Markup;

namespace PinPure;

internal static class UiAssets
{
    public static Uri Resource(string file) => new("pack://application:,,,/PinPure;component/" + file);
    public static Stream Open(string file) => Application.GetResourceStream(Resource(file))!.Stream;

    public static Window Dialog(string file)
    {
        using var stream = Open(file);
        return (Window)XamlReader.Load(stream);
    }
}
