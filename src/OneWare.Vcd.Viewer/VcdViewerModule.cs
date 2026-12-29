using Microsoft.Extensions.DependencyInjection;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Vcd.Viewer.ViewModels;

namespace OneWare.Vcd.Viewer;

public class VcdViewerModule : OneWareModuleBase
{
    public override void RegisterServices(IServiceCollection services)
    {
        services.AddTransient<VcdViewModel>();
    }

    public override void Initialize(IServiceProvider serviceProvider)
    {
        serviceProvider.Resolve<IMainDockService>().RegisterDocumentView<VcdViewModel>(".vcd", ".fst", ".ghw");

        serviceProvider.Resolve<ILanguageManager>().RegisterLanguageExtensionLink(".vcdconf", ".json");

        serviceProvider.Resolve<ISettingsService>().RegisterSetting("Simulator", "VCD Viewer",
            "VcdViewer_SaveView_Enable",
            new CheckBoxSetting("Enable Save File", true)
            {
                HoverDescription = "Enables storing view settings like open signals in a separate file"
            });

        serviceProvider.Resolve<ISettingsService>().RegisterSettingCategory("Simulator", 0, "Material.Pulse");
        // More threads only help until the disk and memory are the limit
        var defaultThreads = OperatingSystem.IsBrowser() ? 1 : Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        serviceProvider.Resolve<ISettingsService>().RegisterSetting("Simulator", "VCD Viewer",
            "VcdViewer_LoadingThreads",
            new ComboBoxSetting("Loading Threads", defaultThreads,
                Enumerable.Range(1, Environment.ProcessorCount).Cast<object>().ToArray())
            {
                HoverDescription = "Sets amount of threads used to loading VCD Files"
            });
    }
}