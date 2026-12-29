using Microsoft.Extensions.DependencyInjection;
using OneWare.Essentials.Services;
using OneWare.MarkdownViewer.ViewModels;

namespace OneWare.MarkdownViewer;

public class MarkdownViewerModule : OneWareModuleBase
{
    public override void RegisterServices(IServiceCollection services)
    {
        services.AddTransient<MarkdownEditViewModel>();
    }

    public override void Initialize(IServiceProvider serviceProvider)
    {
        var settingsService = serviceProvider.Resolve<ISettingsService>();
        settingsService.Register(MarkdownEditViewModel.ViewModeSettingKey, 1);
        settingsService.Register(MarkdownEditViewModel.SyncScrollSettingKey, true);

        serviceProvider.Resolve<IMainDockService>()
            .RegisterDocumentView<MarkdownEditViewModel>(".md", ".markdown");
    }
}

