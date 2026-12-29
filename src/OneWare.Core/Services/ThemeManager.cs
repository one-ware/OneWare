using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace OneWare.Core.Services;

/// <summary>
///     Registers the appearance settings and applies the theme and accent color to the application.
/// </summary>
public class ThemeManager
{
    public const string ThemeKey = "General_SelectedTheme";
    public const string AccentKey = "General_AccentColor";
    public const string LayoutKey = "General_WindowLayout";
    public const string TransparencyKey = "General_TransparencyEffects";

    public const string CompactLayout = "Compact";
    public const string ClassicLayout = "Classic";

    private const string AccentResourceKey = "ThemeAccentColor";
    private const string SystemTheme = "System";
    private const string DefaultAccent = "Default";

    // All accents keep white text readable, because primary buttons and badges draw it on top of them
    private static readonly Dictionary<string, Color> Accents = new()
    {
        ["Blue"] = Color.Parse("#3574F0"),
        ["Indigo"] = Color.Parse("#5B5BD6"),
        ["Violet"] = Color.Parse("#8250DF"),
        ["Rose"] = Color.Parse("#D6336C"),
        ["Orange"] = Color.Parse("#C2570C"),
        ["Green"] = Color.Parse("#2B8544"),
        ["Graphite"] = Color.Parse("#64748B")
    };

    public ThemeManager(ISettingsService settingsService)
    {
        settingsService.RegisterSetting("General", "Appearance", ThemeKey,
            new ComboBoxSetting("Theme", "Dark", ["Dark", "Light", SystemTheme])
            {
                HoverDescription = "Sets the color scheme for the application. System follows the operating system."
            });

        settingsService.RegisterSetting("General", "Appearance", AccentKey,
            new ComboBoxSetting("Accent Color", DefaultAccent, [DefaultAccent, .. Accents.Keys])
            {
                HoverDescription = "Color of primary buttons, links, selections and the focused panel"
            });

        settingsService.RegisterSetting("General", "Appearance", LayoutKey,
            new ComboBoxSetting("Window Layout", CompactLayout, [CompactLayout, ClassicLayout])
            {
                HoverDescription =
                    "Compact combines title bar, menu and toolbar and opens tool windows from icons at the window edge. " +
                    "Classic shows the menu and toolbar in separate rows and tool windows as tabs."
            });

        settingsService.RegisterSetting("General", "Appearance", TransparencyKey,
            new CheckBoxSetting("Transparency Effects", true)
            {
                HoverDescription =
                    "Blurs what is behind menus, notifications and other popups, and lights up the bottom of the window in the accent color. Turn it off if the application feels slow."
            });

        settingsService.GetSettingObservable<string>(ThemeKey).Subscribe(ApplyTheme);
        settingsService.GetSettingObservable<string>(AccentKey).Subscribe(ApplyAccent);
    }

    private static void ApplyTheme(string name)
    {
        GetApplication().RequestedThemeVariant = name switch
        {
            "Light" => ThemeVariant.Light,
            SystemTheme => ThemeVariant.Default,
            _ => ThemeVariant.Dark
        };
    }

    private static void ApplyAccent(string name)
    {
        // Application resources win over the accent of the theme and of the product styles (e.g. StudioStyles),
        // so removing the override restores the default accent
        var resources = GetApplication().Resources;
        if (Accents.TryGetValue(name, out var color)) resources[AccentResourceKey] = color;
        else resources.Remove(AccentResourceKey);
    }

    private static Application GetApplication()
    {
        return Application.Current ?? throw new InvalidOperationException("The application is not initialized.");
    }
}
