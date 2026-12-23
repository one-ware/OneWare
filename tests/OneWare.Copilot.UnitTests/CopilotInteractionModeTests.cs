using System;
using System.Collections.Generic;
using System.Reflection;
using OneWare.Copilot.Services;
using OneWare.Essentials.Services;
using Xunit;

namespace OneWare.Copilot.UnitTests;

public class CopilotInteractionModeTests
{
    [Fact]
    public void LegacyAutopilotApprovalBecomesBypassPlusAutopilotInteraction()
    {
        var settings = SettingsStore.Create(new Dictionary<string, object?>
        {
            [CopilotModule.CopilotApprovalModeSettingKey] = CopilotChatService.ApprovalModeAutopilot,
            [CopilotModule.CopilotInteractionModeSettingKey] = CopilotChatService.InteractionModeInteractive
        }, out var values);

        CopilotModule.MigrateLegacyApprovalMode(settings);

        Assert.Equal(CopilotChatService.ApprovalModeBypass, values[CopilotModule.CopilotApprovalModeSettingKey]);
        Assert.Equal(CopilotChatService.InteractionModeAutopilot,
            values[CopilotModule.CopilotInteractionModeSettingKey]);
    }

    [Theory]
    [InlineData(CopilotChatService.ApprovalModeDefault)]
    [InlineData(CopilotChatService.ApprovalModeAssisted)]
    [InlineData(CopilotChatService.ApprovalModeBypass)]
    public void OtherApprovalModesAreKept(string approvalMode)
    {
        var settings = SettingsStore.Create(new Dictionary<string, object?>
        {
            [CopilotModule.CopilotApprovalModeSettingKey] = approvalMode,
            [CopilotModule.CopilotInteractionModeSettingKey] = CopilotChatService.InteractionModeInteractive
        }, out var values);

        CopilotModule.MigrateLegacyApprovalMode(settings);

        Assert.Equal(approvalMode, values[CopilotModule.CopilotApprovalModeSettingKey]);
        Assert.Equal(CopilotChatService.InteractionModeInteractive,
            values[CopilotModule.CopilotInteractionModeSettingKey]);
    }

    /// <summary>A settings service that only stores values.</summary>
    public class SettingsStore : DispatchProxy
    {
        private Dictionary<string, object?> _values = new();

        public static ISettingsService Create(Dictionary<string, object?> values,
            out Dictionary<string, object?> store)
        {
            var proxy = DispatchProxy.Create<ISettingsService, SettingsStore>();
            ((SettingsStore)(object)proxy)._values = values;
            store = values;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case nameof(ISettingsService.GetSettingValue):
                    return _values.GetValueOrDefault((string)args![0]!);
                case nameof(ISettingsService.SetSettingValue):
                    _values[(string)args![0]!] = args[1];
                    return null;
            }

            var type = targetMethod.ReturnType;
            return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
        }
    }
}
