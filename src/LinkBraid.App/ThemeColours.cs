using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using LinkBraid.Core;

namespace LinkBraid.App;

/// <summary>Keeps the app's own colours and the title bar in step with the chosen look and the Windows contrast themes.</summary>
internal static class ThemeColours
{
    private const string Folder = "/LinkBraid;component/Look/";
    private const int CaptionColour = 35, CaptionTextColour = 36; // DWMWA_CAPTION_COLOR and DWMWA_TEXT_COLOR
    private static readonly string[] Names = ["Dark", "Light", "Contrast"];

    /// <summary>Points at a brush that Windows' own theme replaces, so a change here means the theme changed.</summary>
    private static readonly DependencyProperty ThemeBrushProperty = DependencyProperty.RegisterAttached(
        "ThemeBrush", typeof(Brush), typeof(ThemeColours), new PropertyMetadata(null, (window, _) => window.Dispatcher.BeginInvoke(() => Apply((Window)window))));

    /// <summary>Switches every open window at once. A Windows contrast theme always wins.</summary>
    public static void Use(Look look)
    {
        // The windows notice the change by themselves, see ThemeBrushProperty.
        Application.Current.ThemeMode = look switch { Look.Dark => ThemeMode.Dark, Look.Light => ThemeMode.Light, _ => ThemeMode.System };
    }

    /// <summary>Call once from the constructor of every window.</summary>
    public static void Follow(Window window)
    {
        window.SetResourceReference(ThemeBrushProperty, "TextFillColorPrimaryBrush");
        window.SourceInitialized += (_, _) => PaintTitleBar(window);
        Apply(window);
    }

    private static void Apply(Window window)
    {
        var wanted = SystemParameters.HighContrast ? "Contrast" : Palette.IsDark ? "Dark" : "Light";
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var current = dictionaries.First(d => Names.Any(name => IsNamed(d, name)));
        if (!IsNamed(current, wanted)) dictionaries[dictionaries.IndexOf(current)] = new ResourceDictionary { Source = new Uri($"{Folder}{wanted}.xaml", UriKind.Relative) };
        PaintTitleBar(window);
    }

    private static bool IsNamed(ResourceDictionary dictionary, string name) =>
        dictionary.Source?.OriginalString.EndsWith($"/{name}.xaml", StringComparison.OrdinalIgnoreCase) == true;

    private static void PaintTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        Paint(CaptionColour, "Ground");
        Paint(CaptionTextColour, "InkSoft");

        void Paint(int part, string brush)
        {
            var colour = ((SolidColorBrush)window.FindResource(brush)).Color;
            var value = colour.R | colour.G << 8 | colour.B << 16;
            _ = DwmSetWindowAttribute(handle, part, ref value, sizeof(int)); // Windows 10 ignores it and keeps its own title bar
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
