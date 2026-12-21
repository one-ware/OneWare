using Avalonia;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using OneWare.Chat.Services;
using OneWare.Chat.ViewModels;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;

namespace OneWare.Chat;

public class ChatModule : OneWareModuleBase
{
    public override void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<AiFunctionProvider>();
        services.AddSingleton<IAiFunctionProvider>(provider => provider.Resolve<AiFunctionProvider>());
        services.AddSingleton<ChatViewModel>();
        services.AddSingleton<IChatManagerService>(provider => provider.Resolve<ChatViewModel>());

        services.AddSingleton<AiFileEditService>();

        services.AddSingleton<ChatAgentService>();
        services.AddSingleton<IChatAgentService>(provider => provider.Resolve<ChatAgentService>());
    }

    public override void Initialize(IServiceProvider serviceProvider)
    {
        var dockService = serviceProvider.Resolve<IMainDockService>();
        var windowService = serviceProvider.Resolve<IWindowService>();
        var settingsService = serviceProvider.Resolve<ISettingsService>();
        dockService.RegisterLayoutExtension<IChatManagerService>(DockShowLocation.RightPinned);
        
        settingsService.RegisterSettingCategory("AI Chat", 0, "Bootstrap.ChatLeft");

        settingsService.RegisterSetting("AI Chat", "History", ChatViewModel.MaxSessionHistoryKey,
            new SliderSetting("Maximum stored chats", ChatViewModel.DefaultMaxSessionHistory, 5, 500, 5)
            {
                HoverDescription =
                    "Maximum number of chats kept per AI service. Older chats are deleted automatically."
            });

        settingsService.RegisterSetting("AI Chat", "File Edits", AiFileEditService.AutoOpenFileEditsKey,
            new CheckBoxSetting("Open edited files automatically", true)
            {
                HoverDescription =
                    "Opens and focuses the diff view whenever the AI edits a file. If disabled, changed files are only listed in the chat."
            });
        
        dockService.RegisterLayoutExtension<IChatManagerService>(DockShowLocation.Right);

        // File links in answers are clickable in the chat (they open in the IDE), but agents only write them when
        // told so, e.g. for an image or plot they just generated.
        serviceProvider.Resolve<IAiFunctionProvider>().RegisterPromptAddition(
            "Links in the OneWare chat are clickable: a link to a file opens it in the IDE (images in the image " +
            "viewer), a link to a folder opens it in the file manager. When you mention a file, especially one you " +
            "created or generated such as an image, plot or report, link it as a Markdown link with its absolute " +
            "path, e.g. [plot.png](/home/user/project/out/plot.png). Append :<line> to jump to a line. Write spaces " +
            "in paths as %20.");

        windowService.RegisterMenuItem("MainWindow_MainMenu/View/Tool Windows", new MenuItemModel("AI Chat")
        {
            Header = "AI Chat",
            Command = new RelayCommand(() => dockService.Show(serviceProvider.Resolve<IChatManagerService>(), DockShowLocation.RightPinned)),
            Icon = new IconModel(ChatViewModel.IconKey),
        });
    }
}
