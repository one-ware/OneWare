using System.Reactive.Linq;
using Avalonia;
using Avalonia.Styling;
using OneWare.Essentials.Services;

namespace OneWare.Core.Services;

public class ThemeService : IThemeService
{
    public ThemeVariant ActualTheme =>
        Application.Current?.ActualThemeVariant == ThemeVariant.Light ? ThemeVariant.Light : ThemeVariant.Dark;

    public IObservable<ThemeVariant> ActualThemeChanges => Observable
        .FromEventPattern(
            handler => Application.Current!.ActualThemeVariantChanged += handler,
            handler => Application.Current!.ActualThemeVariantChanged -= handler)
        .Select(_ => ActualTheme)
        .StartWith(ActualTheme)
        .DistinctUntilChanged();
}
