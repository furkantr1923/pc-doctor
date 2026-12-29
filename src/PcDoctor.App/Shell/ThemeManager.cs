using System.Windows;
using System.Windows.Media;

namespace PcDoctor.App.Shell;

/// <summary>Tema ve vurgu rengini çalışma anında değiştirir. Uygulama her zaman koyudur; "gece" OLED ekranlar için tam siyahtır.</summary>
public static class ThemeManager
{
    public static readonly (string Id, string Name)[] Themes = [("koyu", "Koyu"), ("gece", "Gece (OLED siyahı)")];
    public static readonly (string Id, string Name)[] Accents = [("nabiz", "Nabız yeşili"), ("buz", "Buz mavisi"), ("kehribar", "Kehribar")];

    public static void Apply(string theme, string accent)
    {
        var night = theme == "gece";
        Set("Bg", night ? "#000000" : "#0C1113");
        Set("Panel", night ? "#080B0C" : "#11181B");
        Set("Card", night ? "#0D1214" : "#161F23");
        Set("CardHover", night ? "#161E21" : "#1E2A2F");
        Set("Line", night ? "#1F2A2F" : "#27353B");
        var (main, hover, on) = accent switch
        {
            "buz" => ("#56C7F2", "#80D6F6", "#06202B"),
            "kehribar" => ("#F2B84B", "#F6CB78", "#2B1D03"),
            _ => ("#3DDC97", "#62E6AF", "#06231A"),
        };
        Set("Accent", main); Set("AccentHover", hover); Set("OnAccent", on);
    }

    private static void Set(string name, string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        Application.Current.Resources["Brush." + name] = brush;
    }
}
