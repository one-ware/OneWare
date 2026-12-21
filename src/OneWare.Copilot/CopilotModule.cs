using System.Reactive.Linq;
using Microsoft.Extensions.DependencyInjection;
using OneWare.CloudIntegration;
using OneWare.Copilot.Connectors;
using OneWare.Copilot.Services;
using OneWare.Copilot.Settings;
using OneWare.Copilot.Views;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.PackageManager;
using OneWare.Essentials.Services;

namespace OneWare.Copilot;

public class CopilotModule : OneWareModuleBase
{
    public const string CopilotSelectedModelSettingKey = "AI_Chat_Copilot_SelectedModel";
    public const string CopilotSelectedReasoningEffortSettingKey = "AI_Chat_Copilot_SelectedReasoningEffort";
    public const string CopilotApprovalModeSettingKey = "AI_Chat_Copilot_ApprovalMode";
    public const string CopilotInteractionModeSettingKey = "AI_Chat_Copilot_InteractionMode";
    public const string CopilotContextTierSettingKey = "AI_Chat_Copilot_ContextTier";
    public const string CopilotAutoTierSettingKey = "AI_Chat_Copilot_AutoTier";
    public const string CopilotSkillDirectoriesSettingKey = "AI_Chat_Copilot_SkillDirectories";
    public const string CopilotConnectorsSettingKey = "AI_Chat_Copilot_Connectors";
    public const string CopilotProviderSettingKey = "AI_Chat_Copilot_Provider";
    public const string CopilotByokEndpointSettingKey = "AI_Chat_Copilot_BYOK_Endpoint";
    public const string CopilotByokApiKeyEnvironmentVariableSettingKey =
        "AI_Chat_Copilot_BYOK_ApiKeyEnvironmentVariable";
    public const string CopilotByokModelSettingKey = "AI_Chat_Copilot_BYOK_Model";
    public const string CopilotByokWireApiSettingKey = "AI_Chat_Copilot_BYOK_WireApi";
    public const string CopilotByokSelectedModelSettingKey = "AI_Chat_Copilot_BYOK_SelectedModel";
    public const string CopilotOneWareCloudSelectedModelSettingKey =
        "AI_Chat_Copilot_OneWareCloud_SelectedModel";
    public const string CopilotSessionCommunicationSettingKey = "AI_Chat_Copilot_SessionCommunication";

    /// <summary>Chats cannot see or message other sessions.</summary>
    public const string SessionCommunicationOff = "Off";

    /// <summary>Chats can message the other chats of the same service in OneWare.</summary>
    public const string SessionCommunicationOneWare = "Chats in OneWare";

    /// <summary>Chats can also message opted-in Copilot sessions outside OneWare, e.g. a Copilot CLI terminal.</summary>
    public const string SessionCommunicationAllLocal = "All local Copilot sessions";

    public const string ProviderGitHubCopilot = "GitHub Copilot";
    public const string ProviderOneWareCloud = "OneWare Cloud";
    public const string ProviderOpenAiCompatible = "OpenAI Compatible (BYOK)";
    public const string ProviderAnthropic = "Anthropic (BYOK)";
    public const string WireApiCompletions = "completions";
    public const string WireApiResponses = "responses";

    /// <summary>
    /// Default model of the GitHub Copilot chat.
    /// </summary>
    public const string DefaultModelId = "claude-sonnet-5-5";

    /// <summary>Default model of the OneWare Agents chat.</summary>
    public const string OneWareAgentsDefaultModelId = "claude-sonnet-5-5";

    /// <summary>
    /// Id of the model that lets Copilot route each turn to a backend model itself. Sessions using
    /// it can express a routing preference through <see cref="CopilotAutoTierSettingKey"/>.
    /// </summary>
    public const string AutoModelId = "auto";

    /// <summary>
    /// Default reasoning effort, matching the Copilot CLI <c>effortLevel</c> default.
    /// </summary>
    public const string DefaultReasoningEffort = "medium";

    public static readonly Package CopilotPackage = new()
    {
        Category = "Binaries",
        Id = "copilotcli",
        Type = "NativeTool",
        Name = "Copilot CLI",
        Description = "Agent runtime used by the GitHub Copilot and OneWare Agents chats. OneWare Agents doesn't need a GitHub account.",
        License = "GitHub Copilot CLI License",
        IconUrl = "https://github.githubassets.com/images/modules/site/copilot/copilot.png",
        AcceptLicenseBeforeDownload = true,
        Links =
        [
            new PackageLink
            {
                Name = "GitHub",
                Url = "https://github.com/github/copilot-cli"
            },
            new PackageLink()
            {
                Name = "Documentation",
                Url = "https://docs.github.com/en/copilot/concepts/agents/about-copilot-cli"
            }
        ],
        Tabs =
        [
            new PackageTab
            {
                Title = "License",
                ContentUrl = "https://raw.githubusercontent.com/github/copilot-cli/refs/heads/main/LICENSE.md"
            },
            new PackageTab
            {
                Title = "Changelog",
                ContentUrl = "https://raw.githubusercontent.com/github/copilot-cli/refs/heads/main/changelog.md"
            }
        ],
        Versions =
        [
            new PackageVersion()
            {
                Version = "1.0.112",
                Targets =
                [
                    new PackageTarget()
                    {
                        Target = "win-x64",
                        Url = "https://github.com/github/copilot-cli/releases/download/v1.0.112/copilot-win32-x64.zip"
                    },
                    new PackageTarget()
                    {
                        Target = "win-arm64",
                        Url = "https://github.com/github/copilot-cli/releases/download/v1.0.112/copilot-win32-arm64.zip"
                    },
                    new PackageTarget()
                    {
                        Target = "linux-x64",
                        Url = "https://github.com/github/copilot-cli/releases/download/v1.0.112/copilot-linux-x64.tar.gz"
                    },
                    new PackageTarget()
                    {
                        Target = "linux-arm64",
                        Url = "https://github.com/github/copilot-cli/releases/download/v1.0.112/copilot-linux-arm64.tar.gz"
                    },
                    new PackageTarget()
                    {
                        Target = "osx-x64",
                        Url = "https://github.com/github/copilot-cli/releases/download/v1.0.112/copilot-darwin-x64.tar.gz"
                    },
                    new PackageTarget()
                    {
                        Target = "osx-arm64",
                        Url = "https://github.com/github/copilot-cli/releases/download/v1.0.112/copilot-darwin-arm64.tar.gz"
                    },
                ]
            }
        ]
    };

    /// <summary>
    /// Path of the Copilot CLI executable installed through <see cref="CopilotPackage"/>.
    /// The path is not configurable on purpose: the SDK talks to the CLI over a versioned protocol,
    /// so only the CLI version pinned by this package is guaranteed to be compatible.
    /// </summary>
    public static string GetCliPath(IPaths paths)
    {
        return Path.Combine(paths.NativeToolsDirectory, CopilotPackage.Id!,
            OperatingSystem.IsWindows() ? "copilot.exe" : "copilot");
    }

    /// <summary>
    /// The former "Autopilot" approval mode bypassed approvals and answered questions. It is now Bypass Approval
    /// plus the Autopilot interaction mode.
    /// </summary>
    internal static void MigrateLegacyApprovalMode(ISettingsService settingsService)
    {
        if (settingsService.GetSettingValue<string>(CopilotApprovalModeSettingKey) !=
            CopilotChatService.ApprovalModeAutopilot) return;

        settingsService.SetSettingValue(CopilotInteractionModeSettingKey, CopilotChatService.InteractionModeAutopilot);
        settingsService.SetSettingValue(CopilotApprovalModeSettingKey, CopilotChatService.ApprovalModeBypass);
    }

    public override void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<McpConnectorHub>();
        services.AddTransient<CopilotChatService>();
        services.AddTransient<OneWareCloudChatService>();
    }

    public override IReadOnlyCollection<string> Dependencies =>
    [
        nameof(OneWareCloudIntegrationModule),
    ];

    public override void Initialize(IServiceProvider serviceProvider)
    {
        serviceProvider.Resolve<IPackageService>().RegisterPackage(CopilotPackage);

        var settingsService = serviceProvider.Resolve<ISettingsService>();

        settingsService.RegisterSetting("AI Chat", "Copilot CLI", CopilotSkillDirectoriesSettingKey,
            new ListBoxSetting("Additional Skill Directories")
            {
                HoverDescription =
                    "Additional folders containing SKILL.md bundles, alongside Copilot CLI user/project skills " +
                    "and plugin skills. Supports absolute paths, ~/ paths, and paths relative to the active " +
                    "project. Applied when starting or reopening a chat."
            });

        settingsService.RegisterCustom("AI Chat", "Connectors", CopilotConnectorsSettingKey,
            new CopilotConnectorsSetting(serviceProvider.Resolve<McpConnectorHub>()));

        // Reading the login shell's environment takes a moment; the first chat needs it.
        _ = LoginShellEnvironment.GetAsync();

        settingsService.RegisterSetting("AI Chat", "Copilot CLI", CopilotProviderSettingKey,
            new ComboBoxSetting("Model Provider", ProviderGitHubCopilot,
                [ProviderGitHubCopilot, ProviderOpenAiCompatible, ProviderAnthropic])
            {
                HoverDescription =
                    "GitHub Copilot uses your Copilot account. BYOK connects directly to the configured provider. " +
                    "OneWare Agents is available as a separate chat service."
            });
        if (settingsService.GetSettingValue<string>(CopilotProviderSettingKey) == ProviderOneWareCloud)
            settingsService.SetSettingValue(CopilotProviderSettingKey, ProviderGitHubCopilot);

        var byokVisible = settingsService.GetSettingObservable<string>(CopilotProviderSettingKey)
            .Select(provider => provider is ProviderOpenAiCompatible or ProviderAnthropic);

        settingsService.RegisterSetting("AI Chat", "Copilot CLI", CopilotByokEndpointSettingKey,
            new TextBoxSetting("BYOK Endpoint", "", "http://localhost:11434/v1")
            {
                HoverDescription =
                    "Provider API base URL. Leave blank for http://localhost:11434/v1 (OpenAI-compatible) " +
                    "or https://api.anthropic.com (Anthropic).",
                IsVisibleObservable = byokVisible
            });

        settingsService.RegisterSetting("AI Chat", "Copilot CLI",
            CopilotByokApiKeyEnvironmentVariableSettingKey,
            new TextBoxSetting("API Key Environment Variable", "", "OPENAI_API_KEY")
            {
                HoverDescription =
                    "Optional environment variable containing the API key. The key itself is never saved in " +
                    "OneWare settings or Copilot session files.",
                IsVisibleObservable = byokVisible
            });

        settingsService.RegisterSetting("AI Chat", "Copilot CLI", CopilotByokModelSettingKey,
            new TextBoxSetting("Model Override", "", "qwen2.5-coder:7b")
            {
                HoverDescription =
                    "Optional model ID. Leave blank to discover models from the provider's /models endpoint.",
                IsVisibleObservable = byokVisible
            });

        settingsService.RegisterSetting("AI Chat", "Copilot CLI", CopilotByokWireApiSettingKey,
            new ComboBoxSetting("OpenAI Wire API", WireApiCompletions,
                [WireApiCompletions, WireApiResponses])
            {
                HoverDescription =
                    "Use completions for Ollama and broad OpenAI compatibility. Use responses for providers " +
                    "that implement the OpenAI Responses API. Ignored for Anthropic.",
                IsVisibleObservable = byokVisible
            });

        settingsService.RegisterSetting("AI Chat", "Copilot CLI",
            CopilotApprovalModeSettingKey,
            new ComboBoxSetting("Approval Mode",
                CopilotChatService.ApprovalModeDefault,
                new object[]
                {
                    CopilotChatService.ApprovalModeDefault,
                    CopilotChatService.ApprovalModeAssisted,
                    CopilotChatService.ApprovalModeBypass
                })
            {
                HoverDescription =
                    "Default: ask before running tools that need confirmation. " +
                    "Assisted: an AI check approves requests that match what you asked for and asks you about " +
                    "the rest. It follows your instructions, so it is no protection against a request you made " +
                    "yourself. " +
                    "Bypass Approval: automatically approve all permission requests without prompting."
            });

        settingsService.RegisterSetting("AI Chat", "Copilot CLI",
            CopilotInteractionModeSettingKey,
            new ComboBoxSetting("Interaction Mode",
                CopilotChatService.InteractionModeInteractive,
                new object[]
                {
                    CopilotChatService.InteractionModeInteractive,
                    CopilotChatService.InteractionModeAutopilot
                })
            {
                HoverDescription =
                    "Interactive: the agent asks you when it needs a decision. " +
                    "Autopilot: the agent answers its own questions (it is told you are unavailable and decides " +
                    "what is best) and keeps working. Set independently of the approval mode, so Autopilot " +
                    "with Default approval still asks before running tools that need confirmation."
            });

        MigrateLegacyApprovalMode(settingsService);

        settingsService.RegisterSetting("AI Chat", "Copilot CLI",
            CopilotContextTierSettingKey,
            new ComboBoxSetting("Context Length",
                CopilotChatService.ContextTierDefault,
                new object[]
                {
                    CopilotChatService.ContextTierDefault,
                    CopilotChatService.ContextTierLong
                })
            {
                HoverDescription =
                    "Default: use the model's standard context window. " +
                    "Long Context: request an extended context window for models that support it " +
                    "(may increase cost and latency)."
            });

        settingsService.RegisterSetting("AI Chat", "Copilot CLI",
            CopilotSessionCommunicationSettingKey,
            new ComboBoxSetting("Session Communication",
                SessionCommunicationOneWare,
                new object[]
                {
                    SessionCommunicationOff,
                    SessionCommunicationOneWare,
                    SessionCommunicationAllLocal
                })
            {
                HoverDescription =
                    "Lets chats find each other and exchange messages, e.g. to hand over results or ask another " +
                    "chat for its findings. A received message starts a turn in that chat and never counts as " +
                    "your approval. Off: chats are isolated. Chats in OneWare: only chats open in this OneWare window. " +
                    "All local Copilot sessions: also Copilot CLI sessions on this computer that turned " +
                    "session management on."
            });

        // serviceProvider.Resolve<ISettingsService>().RegisterSetting("AI Chat", "Copilot CLI",
        //     CopilotRemoteSessionSettingKey,
        //     new CheckBoxSetting("Create Remote Session", false)
        //     {
        //         HoverDescription = "When enabled, new sessions are created as remote sessions (Mission Control). The remote URL is shown in the chat toolbar."
        //     });

        settingsService.RegisterSetting("AI Chat", "Copilot CLI",
            CopilotAutoTierSettingKey,
            new ComboBoxSetting("Auto Routing",
                CopilotChatService.AutoTierDefault,
                new object[]
                {
                    CopilotChatService.AutoTierDefault,
                    CopilotChatService.AutoTierFast,
                    CopilotChatService.AutoTierEfficiency,
                    CopilotChatService.AutoTierBalance,
                    CopilotChatService.AutoTierIntelligence
                })
            {
                HoverDescription =
                    "Routing preference for the \"auto\" model, which lets Copilot pick a backend " +
                    "model per turn. Default: leave the choice to Copilot. Fast: prefer the " +
                    "lowest-latency models. Efficiency: prefer cheaper models. Balance: trade off speed and capability. " +
                    "Intelligence: prefer the most capable models. Copilot can offer further tiers for your " +
                    "account, e.g. HydraFusion, which combines several models per turn."
            });

        settingsService.Register(CopilotSelectedModelSettingKey, DefaultModelId);
        settingsService.Register(CopilotByokSelectedModelSettingKey, "");
        settingsService.Register(CopilotOneWareCloudSelectedModelSettingKey, "");

        settingsService.Register(CopilotSelectedReasoningEffortSettingKey, "");

        // The first registered service is the default selection.
        serviceProvider.Resolve<IChatManagerService>()
            .RegisterChatService(serviceProvider.Resolve<OneWareCloudChatService>());
        serviceProvider.Resolve<IChatManagerService>()
            .RegisterChatService(serviceProvider.Resolve<CopilotChatService>());
    }
}
