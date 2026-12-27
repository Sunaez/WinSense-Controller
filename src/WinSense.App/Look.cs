using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace WinSense.App;

/// <summary>
/// The colours of the window: our own dark ones, or only the few of a contrast theme while one is on in Windows. The
/// people who use those can't read anything else.
/// </summary>
static class Look
{
    const int Window = 5, WindowText = 8, Highlight = 13, HighlightText = 14, GrayText = 17; // for GetSysColor

    static readonly (string Key, int Colour)[] Contrasting =
    [
        ("Back", Window), ("Raised", Window), ("Shell", Window),
        ("Line", WindowText), ("Edge", WindowText), ("Ink", WindowText), ("Soft", WindowText),
        ("Ready", WindowText), ("Good", WindowText), ("Attention", WindowText), ("Bad", WindowText), // each also has a shape or a word
        ("Accent", Highlight), ("OnAccent", HighlightText), ("Chosen", Highlight), ("OnChosen", HighlightText),
        ("Zone", GrayText), ("DisabledInk", GrayText),
    ];
    const string Disabled = "DisabledOpacity";

    static Dictionary<string, object>? own;

    /// <summary>What stands out in the contrast theme, or null when none is on.</summary>
    public static Brush? Contrast { get; private set; }

    /// <summary>The colours were replaced. Only needed for what doesn't get them by name.</summary>
    public static event Action? Changed;

    /// <summary>Uses the right colours from now on, also when the user turns a contrast theme on or off.</summary>
    public static void Follow()
    {
        Update();
        SystemParameters.StaticPropertyChanged += (object? _, PropertyChangedEventArgs e) => { if (e.PropertyName == nameof(SystemParameters.HighContrast)) Later(); };
    }

    /// <summary>For when Windows says that its colours changed, a moment later so that all of them have.</summary>
    public static void Later() => Application.Current?.Dispatcher.BeginInvoke(Update, DispatcherPriority.ContextIdle);

    static void Update() => Use(SystemParameters.HighContrast);

    internal static void Use(bool contrast)
    {
        ResourceDictionary all = Application.Current.Resources;
        own ??= Contrasting.Select(c => c.Key).Append(Disabled).ToDictionary(k => k, k => all[k]);
        if (!contrast)
        {
            if (Contrast is null) return;
            Contrast = null;
            foreach (var (key, value) in own) all[key] = value;
            Changed?.Invoke();
            return;
        }
        var brushes = Contrasting.ToDictionary(c => c.Key, c => Brush(GetSysColor(c.Colour)));
        if (Contrast is not null && brushes.All(b => all[b.Key] is SolidColorBrush now && now.Color == b.Value.Color)) return;
        Contrast = brushes["Accent"];
        foreach (var (key, brush) in brushes) all[key] = brush;
        all[Disabled] = 1.0; // faded text would no longer have the contrast
        Changed?.Invoke();
    }

    static SolidColorBrush Brush(uint bgr)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)bgr, (byte)(bgr >> 8), (byte)(bgr >> 16)));
        brush.Freeze();
        return brush;
    }

    [DllImport("user32.dll")]
    static extern uint GetSysColor(int index);
}
