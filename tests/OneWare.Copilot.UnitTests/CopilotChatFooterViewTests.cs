using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OneWare.Copilot.Services;
using OneWare.Copilot.Views;
using Xunit;

namespace OneWare.Copilot.UnitTests;

public class CopilotChatFooterViewTests
{
    [AvaloniaFact]
    public void ANarrowChatShowsTheModesAsIcons()
    {
        var (container, window) = Show(CopilotChatService.ApprovalModeBypass,
            CopilotChatService.InteractionModeInteractive);

        Assert.Equal(["Bypass Approval", "Interactive"], VisibleTexts(container));
        Assert.Empty(VisibleIcons(container));

        container.Width = 300;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        Assert.Empty(VisibleTexts(container));
        Assert.Equal(2, VisibleIcons(container).Length);
        Assert.Contains("Bypass Approval", (string)ToolTip.GetTip(Button(container, "ModeButton"))!);

        container.Width = 600;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.Equal(2, VisibleTexts(container).Length);
        window.Close();
    }

    [AvaloniaFact]
    public void BypassingApprovalsIsShownAsAWarning()
    {
        var (container, window) = Show(CopilotChatService.ApprovalModeBypass,
            CopilotChatService.InteractionModeAutopilot, 300);
        var app = Application.Current!;
        var icons = VisibleIcons(container);

        Assert.Same(app.FindResource("Icon.Warning"), icons[0].Data);
        Assert.Equal(app.FindResource(app.ActualThemeVariant, "WarningBrush"), icons[0].Foreground);
        Assert.Same(app.FindResource("Icon.Steering"), icons[1].Data);
        window.Close();

        (container, window) = Show(CopilotChatService.ApprovalModeDefault,
            CopilotChatService.InteractionModeInteractive, 300);
        icons = VisibleIcons(container);
        Assert.Same(app.FindResource("Icon.Accept"), icons[0].Data);
        Assert.NotEqual(app.FindResource(app.ActualThemeVariant, "WarningBrush"), icons[0].Foreground);
        Assert.Same(app.FindResource("Icon.CommentMessage"), icons[1].Data);
        window.Close();
    }

    [Fact]
    public void TheRemoteSessionIsALink()
    {
        Assert.Equal("Remote session active: [https://github.com/a/b](https://github.com/a/b)",
            CopilotChatServiceBase.DescribeRemoteSession("https://github.com/a/b"));
    }

    private static Button Button(Control root, string name) =>
        root.GetVisualDescendants().OfType<Button>().Single(x => x.Name == name);

    private static string?[] VisibleTexts(Control root) => root.GetVisualDescendants().OfType<TextBlock>()
        .Where(x => x.Classes.Contains("mode-text") && x.IsEffectivelyVisible).Select(x => x.Text).ToArray();

    private static PathIcon[] VisibleIcons(Control root) => root.GetVisualDescendants().OfType<PathIcon>()
        .Where(x => x.Classes.Contains("mode-icon") && x.IsEffectivelyVisible).ToArray();

    private static (Border Container, Window Window) Show(string approval, string interaction, double width = 600)
    {
        var settings = CopilotInteractionModeTests.SettingsStore.Create(new Dictionary<string, object?>
        {
            [CopilotModule.CopilotApprovalModeSettingKey] = approval,
            [CopilotModule.CopilotInteractionModeSettingKey] = interaction
        }, out _);
        var service = new CopilotChatService(settings, null!, null!, null!, null!, null!, null!, null!);

        // The same container as the footer row of the chat
        var container = new Border { Width = width, Child = new CopilotChatFooterView { DataContext = service } };
        Container.SetName(container, "chat-footer");
        Container.SetSizing(container, ContainerSizing.Width);

        var window = new Window { Width = 700, Height = 100, Content = container };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return (container, window);
    }
}
