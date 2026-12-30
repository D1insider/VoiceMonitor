using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace VoiceMonitor;

public partial class MainWindow
{
    // Each row defines the same brush for all five themes.
    private static readonly (string Key, string Dark, string Light, string Ocean, string Forest, string Plum)[] ThemeColors =
    [
        ("WindowBackground",  "#101319", "#F0F2F7", "#101B2A", "#111E1A", "#211626"),
        ("Text",              "#F3F5F9", "#22263A", "#EFF6FF", "#EEF8F1", "#FFF2FA"),
        ("Muted",             "#AEB8CB", "#535C72", "#ABBDD3", "#B1C9BA", "#D4B9D2"),
        ("Accent",            "#AA9AFF", "#6240BA", "#7EC8FF", "#89DDB1", "#FFA4D3"),
        ("AccentText",        "#17122C", "#FFFFFF", "#11263B", "#132D20", "#3B1931"),
        ("AccentSurface",     "#292341", "#EBE3FA", "#1C3450", "#1E372D", "#40263D"),
        ("CardBrush",         "#191E28", "#FFFFFF", "#182638", "#192A24", "#2F2134"),
        ("Line",              "#343D4E", "#C7CDDC", "#374C62", "#3B5448", "#5A415C"),
        ("ButtonSurface",     "#232A37", "#E9ECF5", "#22364C", "#253A31", "#3B2A42"),
        ("StopSurface",       "#2B3344", "#DCE2F1", "#2C4560", "#2C493B", "#4D3455"),
        ("InputSurface",      "#121720", "#F8F9FC", "#112033", "#14221C", "#28192C"),
        ("PopupSurface",      "#1E2532", "#FFFFFF", "#1C2D42", "#203229", "#36253C"),
        ("SelectionSurface",  "#393356", "#E8DFFB", "#254763", "#284C3B", "#553550"),
        ("HoverSurface",      "#404961", "#DCE3F4", "#335371", "#365444", "#603C5C"),
        ("Track",             "#343C4E", "#D6DCE9", "#344B65", "#365044", "#573C5A"),
        ("SwitchOutline",     "#63708A", "#7A859F", "#6B88A5", "#708C7B", "#987499"),
        ("SwitchKnob",        "#E8ECF5", "#424C67", "#E1EFFD", "#E3F3E9", "#FCE2F5"),
        ("SliderThumb",       "#DCD4FF", "#6240BA", "#C2E8FF", "#C9F6DB", "#FFD2EB"),
        ("StatusIdle",        "#8793AC", "#687491", "#849DBB", "#87A696", "#AE8AAE"),
        ("StatusActive",      "#78DFC4", "#11775D", "#70E0E2", "#89DDB1", "#A8E6CB"),
        ("StatusError",       "#FFAAAE", "#A32242", "#FFADB5", "#FFB3AC", "#FFABB7"),
    ];

    private void ApplyTheme()
    {
        foreach (var color in ThemeColors)
        {
            string value = preferences.Theme switch
            {
                "light" => color.Light,
                "ocean" => color.Ocean,
                "forest" => color.Forest,
                "plum" => color.Plum,
                _ => color.Dark
            };
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            Resources[color.Key] = brush;
        }

        ApplyTitleBarTheme();
    }

    private void ApplyTitleBarTheme()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
            return;

        const int useImmersiveDarkMode = 20;
        int enabled = preferences.Theme == "light" ? 0 : 1;
        DwmSetWindowAttribute(handle, useImmersiveDarkMode, ref enabled, sizeof(int));
    }

    private void ChangeTheme(object sender, RoutedEventArgs e)
    {
        if (initializing || ThemePicker.SelectedValue is not string theme)
            return;

        preferences.Theme = theme;
        ApplyTheme();
        ScheduleSave();
    }
}
