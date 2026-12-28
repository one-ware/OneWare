using Avalonia.Styling;

namespace OneWare.Essentials.Services;

/// <summary>
///     Reports the theme that is actually shown. Use it instead of reading the theme setting, which can be "System".
/// </summary>
public interface IThemeService
{
    /// <summary>
    ///     The resolved theme, always <see cref="ThemeVariant.Dark" /> or <see cref="ThemeVariant.Light" />.
    /// </summary>
    ThemeVariant ActualTheme { get; }

    /// <summary>
    ///     Emits <see cref="ActualTheme" /> on subscription and whenever it changes, on the UI thread.
    /// </summary>
    IObservable<ThemeVariant> ActualThemeChanges { get; }
}
