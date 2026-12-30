using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicData;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OneWare.Copilot.Connectors;
using OneWare.Copilot.ViewModels;
using OneWare.Copilot.Views;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;

namespace OneWare.Copilot.Services;

/// <summary>
/// A selectable context-window size for a model. <see cref="Tier"/> maps to the SDK
/// <see cref="ContextTier"/> ("Default" or "Long Context"); <see cref="Label"/> is the compact size.
/// </summary>
public sealed record ContextSizeOption(string Label, string Tier, long Tokens)
{
    public override string ToString() => Label;
}

public abstract partial class CopilotChatServiceBase(
    ISettingsService settingsService,
    IAiFunctionProvider toolProvider,
    IPackageService packageService,
    IPackageWindowService packageWindowService,
    IWindowService windowService,
    IMainDockService mainDockService,
    IPaths paths,
    IChatAgentService agentService)
    : ObservableObject, IChatServiceWithParallelSessions, IChatServiceWithMentions, IChatServiceWithCommands,
        IChatServiceWithPeerSessions
{
    private CopilotClient? _client;
    private readonly SemaphoreSlim _sync = new(1, 1);
    private CopilotSession? _session;
    private IDisposable? _subscription;
    private string? _requestedSessionId;
    private ByokConfiguration? _byokConfiguration;
    private readonly List<TaskCompletionSource<UserInputResponse>> _pendingInputRequests = new();
    private readonly List<PendingPlanRequest> _pendingPlanRequests = new();
    private CopilotChatServiceBase? _connectionOwner;
    private readonly List<CopilotChatServiceBase> _siblings = new();

    // Serializes session creation/resume on the shared client, so two chats can't track the same session.
    private readonly SemaphoreSlim _sessionGate = new(1, 1);

    // Serializes session creation/resume of this instance.
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private CopilotSessionModelStore? _sessionModelStore;
    private bool _suppressModelSettingsWrite;

    // "Allow in this chat" approvals per Copilot session id, so a chat keeps its approvals while another chat
    // is shown, and a chat opened on this instance later doesn't inherit them. Shared by all chats of one
    // connection (see ConnectionOwner), so a chat reopened on another instance keeps them too.
    private readonly Dictionary<string, HashSet<string>> _sessionApprovals = new(StringComparer.Ordinal);
    protected static readonly HttpClient ByokHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    // Usage tracking
    public long LastInputTokens
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public long LastOutputTokens
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public long? LastReasoningTokens
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public long SessionTotalRequests
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public long SessionTotalInputTokens
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public long SessionTotalOutputTokens
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public long ContextCurrentTokens
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public long ContextTokenLimit
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public double? QuotaRemainingPercent
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool QuotaIsUnlimited
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public DateTimeOffset? QuotaResetDate
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool HasUsageData
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool IsRemoteSession
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string? RemoteSessionUrl
    {
        get;
        private set => SetProperty(ref field, value);
    }

    // Built-in Copilot CLI tools that must be disabled so the model is forced to use the OneWare IDE
    // tools (`readFile`/`editFile`/`runTerminalCommand`) — these surface reads, edits, and command
    // output in the IDE (diff view / terminal panel), whereas the built-in `view`/`create`/`edit`/`bash`
    // tools bypass it.
    private static readonly string[] ExcludedBuiltInTools = ["view", "create", "edit", "bash"];

    private static readonly Regex DeviceLoginUrlRegex = new(@"https?://\S+", RegexOptions.Compiled);

    private static readonly Regex DeviceLoginCodeRegex = new(@"\bcode\s+([A-Z0-9\-]+)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SkillContextRegex = new(
        @"<skill-context(?:\s+name=""(?<name>[^""]*)"")?[^>]*>(?<content>.*?)</skill-context>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>The available models for the UI. Changed on the UI thread only; code reads <see cref="ModelSnapshot"/>.</summary>
    public ObservableCollection<ModelInfo> Models { get; } = [];

    private ModelInfo[] _modelSnapshot = [];

    /// <summary>
    /// The available models, safe to read from any thread. The runtime can (re)start off the UI thread, e.g. on a
    /// restart, while chats look up models, and reading <see cref="Models"/> while it is refilled fails.
    /// </summary>
    protected IReadOnlyList<ModelInfo> ModelSnapshot => Volatile.Read(ref _modelSnapshot);

    /// <summary>Replaces the available models and updates <see cref="Models"/> on the UI thread.</summary>
    private void ReplaceModels(IEnumerable<ModelInfo?> models)
    {
        Volatile.Write(ref _modelSnapshot, models.OfType<ModelInfo>().ToArray());

        if (Dispatcher.UIThread.CheckAccess()) ApplyModelSnapshot();
        else Dispatcher.UIThread.Post(ApplyModelSnapshot);
    }

    private void ApplyModelSnapshot()
    {
        var snapshot = Volatile.Read(ref _modelSnapshot);
        if (Models.SequenceEqual(snapshot)) return;

        Models.Clear();
        foreach (var model in snapshot) Models.Add(model);
        RefreshFilteredModels();
    }

    public ObservableCollection<ModelInfo> FilteredModels { get; } = [];

    public virtual bool IsOneWareCloud => false;

    protected bool IsConnectionOwner => _connectionOwner == null;

    protected CopilotChatServiceBase ConnectionOwner => _connectionOwner ?? this;

    private CopilotClient? Client => ConnectionOwner._client;

    public IChatService CreateSession()
    {
        var owner = ConnectionOwner;
        var sibling = owner.CreateSibling();
        sibling._connectionOwner = owner;
        owner.RegisterSibling(sibling);
        sibling.AttachToConnectionOwner();
        return sibling;
    }

    protected abstract CopilotChatServiceBase CreateSibling();

    private void RegisterSibling(CopilotChatServiceBase sibling)
    {
        lock (_siblings)
            _siblings.Add(sibling);
    }

    private void UnregisterSibling(CopilotChatServiceBase sibling)
    {
        lock (_siblings)
            _siblings.Remove(sibling);
    }

    private CopilotChatServiceBase[] GetSiblingsSnapshot()
    {
        lock (_siblings)
            return _siblings.ToArray();
    }

    private void AttachToConnectionOwner()
    {
        var owner = _connectionOwner;
        if (owner == null) return;

        owner.PropertyChanged += OnConnectionOwnerPropertyChanged;
        owner.Models.CollectionChanged += OnConnectionOwnerModelsChanged;
        owner.StatusChanged += OnConnectionOwnerStatusChanged;
        MirrorConnectionStateFrom(owner);
    }

    private void DetachFromConnectionOwner()
    {
        var owner = _connectionOwner;
        if (owner == null) return;

        owner.PropertyChanged -= OnConnectionOwnerPropertyChanged;
        owner.Models.CollectionChanged -= OnConnectionOwnerModelsChanged;
        owner.StatusChanged -= OnConnectionOwnerStatusChanged;
        owner.UnregisterSibling(this);
    }

    private void OnConnectionOwnerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not CopilotChatServiceBase owner) return;

        switch (e.PropertyName)
        {
            case nameof(Blocker):
            case nameof(UsesGitHubAuthentication):
            case nameof(IsAuthenticated):
            case nameof(AccountLogin):
            case nameof(AccountAuthType):
            case nameof(AccountStatusText):
            case nameof(CanSignOut):
                MirrorConnectionStateFrom(owner);
                break;
        }
    }

    private void OnConnectionOwnerModelsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_connectionOwner is { } owner) MirrorConnectionStateFrom(owner);
    }

    private void OnConnectionOwnerStatusChanged(object? sender, StatusEvent e)
    {
        if (!e.IsConnected || _session == null)
            StatusChanged?.Invoke(this, e);
    }

    private void MirrorConnectionStateFrom(CopilotChatServiceBase owner)
    {
        _byokConfiguration = owner._byokConfiguration;
        Blocker = owner.Blocker;
        UsesGitHubAuthentication = owner.UsesGitHubAuthentication;
        IsAuthenticated = owner.IsAuthenticated;
        AccountLogin = owner.AccountLogin;
        AccountAuthType = owner.AccountAuthType;
        AccountStatusText = owner.AccountStatusText;
        CanSignOut = owner.CanSignOut;

        ReplaceModels(owner.ModelSnapshot);
        SetAutoTiers(owner.AutoTiers.ToArray());

        if (SelectedModel == null)
            ApplyModelSelection(ResolveDefaultSelectedModel(), null, null, null, writeSettings: false,
                applyToSession: false);
    }

    /// <summary>
    /// Disposes the session <paramref name="sessionId"/> on the owner or a sibling that still holds it, e.g. a chat
    /// that was left but whose instance was kept for reuse.
    /// </summary>
    private async Task ReleaseSessionHeldByOthersAsync(string sessionId)
    {
        var owner = ConnectionOwner;
        foreach (var other in owner.GetSiblingsSnapshot().Prepend(owner))
        {
            if (ReferenceEquals(other, this) ||
                !string.Equals(other._session?.SessionId, sessionId, StringComparison.Ordinal)) continue;

            try
            {
                other._requestedSessionId = null;
                await other.DisposeSessionAsync();
            }
            catch (Exception ex)
            {
                ContainerLocator.Container.Resolve<ILogger>()
                    .LogWarning(ex, "Failed to release Copilot session {SessionId}.", sessionId);
            }
        }
    }

    private async Task DisposeSiblingSessionsForConnectionStopAsync()
    {
        foreach (var sibling in GetSiblingsSnapshot())
        {
            sibling._requestedSessionId ??= sibling.CurrentSessionId;
            try
            {
                await sibling.DisposeSessionAsync();
            }
            catch (Exception ex)
            {
                ContainerLocator.Container.Resolve<ILogger>()
                    .LogWarning(ex, "Failed to dispose a Copilot sibling session.");
            }
        }
    }

    private void RaiseSiblingSessionReset()
    {
        foreach (var sibling in GetSiblingsSnapshot())
        {
            sibling.MirrorConnectionStateFrom(this);
            sibling.SessionReset?.Invoke(sibling, EventArgs.Empty);
        }
    }

    public string? ModelSearchText
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                RefreshFilteredModels();
        }
    }

    private void RefreshFilteredModels()
    {
        var query = ModelSearchText?.Trim();

        FilteredModels.Clear();

        var models = ModelSnapshot;
        var source = string.IsNullOrEmpty(query)
            ? models
            : models.Where(m =>
                m.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                m.Id.Contains(query, StringComparison.OrdinalIgnoreCase));

        foreach (var model in source) FilteredModels.Add(model);
    }

    /// <summary>
    /// Finds a model by id. Falls back to a separator-insensitive comparison because model ids are
    /// not spelled consistently across Copilot releases ("claude-sonnet-4-5" vs "claude-sonnet-4.5").
    /// </summary>
    private ModelInfo? ResolveModel(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return null;

        var models = ModelSnapshot;
        var exact = models.FirstOrDefault(x => string.Equals(x.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        var normalized = NormalizeModelId(modelId);
        return models.FirstOrDefault(x => NormalizeModelId(x.Id) == normalized);
    }

    private ModelInfo? ResolveDefaultSelectedModel()
    {
        var selectedModelSetting = settingsService.GetSettingValue<string>(GetSelectedModelSettingKey());
        return ResolveModel(selectedModelSetting) ??
               ResolveModel(DefaultModelId) ??
               ModelSnapshot.FirstOrDefault();
    }

    /// <summary>Model selected while the user hasn't picked one; falls back to the first model when unavailable.</summary>
    protected virtual string DefaultModelId => CopilotModule.DefaultModelId;

    private CopilotSessionModelStore? SessionModelStore
    {
        get
        {
            var owner = ConnectionOwner;
            if (!ReferenceEquals(owner, this)) return owner.SessionModelStore;
            if (_sessionModelStore != null) return _sessionModelStore;

            var directory = _byokConfiguration == null
                ? Path.Combine(paths.AppDataDirectory, "Copilot")
                : GetByokDataDirectory(_byokConfiguration);
            Directory.CreateDirectory(directory);
            _sessionModelStore = CopilotSessionModelStore.ForFile(Path.Combine(directory, "session-models.json"));
            return _sessionModelStore;
        }
    }

    private void StoreCurrentSessionModelState()
    {
        if (string.IsNullOrWhiteSpace(CurrentSessionId) || SelectedModel == null) return;

        SessionModelStore?.Set(CurrentSessionId, new CopilotSessionModelState(
            SelectedModel.Id,
            ShowReasoningEffort ? SelectedReasoningEffort : null,
            SelectedContextSize?.Tier,
            ShowAutoTier ? SelectedAutoTier : null,
            DateTimeOffset.UtcNow));
    }

    private void ApplyModelSelection(
        ModelInfo? model,
        string? reasoningEffort,
        string? contextTier,
        string? autoTier,
        bool writeSettings,
        bool applyToSession)
    {
        if (model == null) return;

        var suppressSettings = _suppressModelSettingsWrite;
        var suppressReasoning = _suppressReasoningEffortApply;
        var suppressContext = _suppressContextSizeApply;
        var suppressAuto = _suppressAutoTierApply;
        _suppressModelSettingsWrite = !writeSettings;
        _suppressReasoningEffortApply = !applyToSession;
        _suppressContextSizeApply = !applyToSession;
        _suppressAutoTierApply = !applyToSession;
        try
        {
            SelectedModel = model;
            _suppressReasoningEffortApply = !applyToSession;
            _suppressContextSizeApply = !applyToSession;
            _suppressAutoTierApply = !applyToSession;

            if (!string.IsNullOrWhiteSpace(reasoningEffort) && ReasoningEfforts.Contains(reasoningEffort))
                SelectedReasoningEffort = reasoningEffort;

            if (!string.IsNullOrWhiteSpace(contextTier))
                SelectedContextSize = ContextSizes.FirstOrDefault(x => x.Tier == contextTier)
                                      ?? SelectedContextSize;

            if (IsAutoTierOffered(autoTier))
                SelectedAutoTier = autoTier;
        }
        finally
        {
            _suppressModelSettingsWrite = suppressSettings;
            _suppressReasoningEffortApply = suppressReasoning;
            _suppressContextSizeApply = suppressContext;
            _suppressAutoTierApply = suppressAuto;
        }

        if (applyToSession) ApplyModelToSession();
    }

    private async Task<CopilotSessionModelState?> TryGetSdkModelStateAsync()
    {
        var session = _session;
        if (session == null) return null;

        try
        {
            var current = await session.Rpc.Model.GetCurrentAsync().ConfigureAwait(false);
            return new CopilotSessionModelState(
                current.ModelId,
                current.ReasoningEffort,
                current.ContextTier?.Value == ContextTier.LongContext.Value ? ContextTierLong : ContextTierDefault,
                DescribeAutoTier(current.PendingAutoTier ?? current.AutoTier),
                DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>()
                .LogDebug(ex, "Could not read the current Copilot session model.");
            return null;
        }
    }

    /// <summary>
    /// Turns a model id from the runtime into the name the user knows from the model picker, and
    /// keeps the raw id when the model is not in the list (e.g. models only sub-agents may use).
    /// </summary>
    private string? DescribeModel(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return null;

        return ResolveModel(modelId)?.Name ?? modelId;
    }

    private static string NormalizeModelId(string modelId)
    {
        return new string(modelId.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    protected virtual string GetSelectedModelSettingKey() => _byokConfiguration == null
        ? CopilotModule.CopilotSelectedModelSettingKey
        : CopilotModule.CopilotByokSelectedModelSettingKey;

    public ModelInfo? SelectedModel
    {
        get;
        set
        {
            var oldValue = field;
            if (SetProperty(ref field, value) && value != null)
            {
                if (!_suppressModelSettingsWrite)
                    settingsService.SetSettingValue(GetSelectedModelSettingKey(), value.Id);
                RefreshReasoningEfforts(value);
                RefreshContextSizes(value);
                RefreshAutoTier(value);
                StoreCurrentSessionModelState();
                if (oldValue != null && oldValue.Id != value.Id && !_suppressModelSettingsWrite)
                {
                    // Switch the model in place for the next message, preserving conversation history.
                    ApplyModelToSession();
                }
            }
        }
    }

    public ObservableCollection<string> ReasoningEfforts { get; } = [];

    public const string ApprovalModeDefault = "Default";
    public const string ApprovalModeAssisted = "Assisted";
    public const string ApprovalModeBypass = "Bypass Approval";

    /// <summary>
    /// Former approval mode that combined Bypass Approval with the Autopilot interaction mode. Stored settings are
    /// migrated on startup; the value is still read as that combination.
    /// </summary>
    public const string ApprovalModeAutopilot = "Autopilot";

    public ObservableCollection<string> ApprovalModes { get; } =
        [ApprovalModeDefault, ApprovalModeAssisted, ApprovalModeBypass];

    public const string InteractionModeInteractive = "Interactive";
    public const string InteractionModeAutopilot = "Autopilot";

    public ObservableCollection<string> InteractionModes { get; } =
        [InteractionModeInteractive, InteractionModeAutopilot];

    /// <summary>
    /// Quick-access mirror of the <see cref="CopilotModule.CopilotApprovalModeSettingKey"/> setting.
    /// Controls how tool/command permission requests are handled.
    /// </summary>
    public string SelectedApprovalMode
    {
        get
        {
            var value = settingsService.GetSettingValue<string>(CopilotModule.CopilotApprovalModeSettingKey);
            return string.IsNullOrWhiteSpace(value) ? ApprovalModeDefault : value;
        }
        set
        {
            if (value == SelectedApprovalMode) return;
            settingsService.SetSettingValue(CopilotModule.CopilotApprovalModeSettingKey, value);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Quick-access mirror of the <see cref="CopilotModule.CopilotInteractionModeSettingKey"/> setting. Controls
    /// whether the agent asks the user questions (Interactive) or decides on its own and keeps going (Autopilot),
    /// independently of how permission requests are approved.
    /// </summary>
    public string SelectedInteractionMode
    {
        get
        {
            if (settingsService.GetSettingValue<string>(CopilotModule.CopilotApprovalModeSettingKey) ==
                ApprovalModeAutopilot) return InteractionModeAutopilot;

            var value = settingsService.GetSettingValue<string>(CopilotModule.CopilotInteractionModeSettingKey);
            return string.IsNullOrWhiteSpace(value) ? InteractionModeInteractive : value;
        }
        set
        {
            if (value == SelectedInteractionMode) return;
            settingsService.SetSettingValue(CopilotModule.CopilotInteractionModeSettingKey, value);
            OnPropertyChanged();
        }
    }

    private bool IsApprovalBypassed =>
        SelectedApprovalMode is ApprovalModeBypass or ApprovalModeAutopilot;

    private bool IsAutopilot => SelectedInteractionMode == InteractionModeAutopilot;

    public const string ContextTierDefault = "Default";
    public const string ContextTierLong = "Long Context";

    public ObservableCollection<ContextSizeOption> ContextSizes { get; } = [];

    public bool ShowContextSize
    {
        get;
        private set => SetProperty(ref field, value);
    }

    private bool _suppressContextSizeApply;

    /// <summary>
    /// The context window size selected for the current model. Persisted as a <see cref="ContextTier"/>
    /// so the choice survives model switches. The tier is fixed at session creation, so changing it
    /// re-initializes the current session (conversation history is preserved).
    /// </summary>
    public ContextSizeOption? SelectedContextSize
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value != null && !_suppressContextSizeApply)
            {
                if (!_suppressModelSettingsWrite)
                    settingsService.SetSettingValue(CopilotModule.CopilotContextTierSettingKey, value.Tier);
                StoreCurrentSessionModelState();
                ApplyContextTierToSession();
            }
        }
    }

    private void RefreshContextSizes(ModelInfo model)
    {
        _suppressContextSizeApply = true;
        try
        {
            ContextSizes.Clear();

            var prices = model.Billing?.TokenPrices;
            var longContext = prices?.LongContext;
            var maxWindow = model.Capabilities.Limits.MaxContextWindowTokens;

            // Standard tier: bounded by MaxPromptTokens when a long tier exists, otherwise the full window.
            var defaultTokens = longContext != null
                ? prices?.MaxPromptTokens ?? maxWindow
                : prices?.MaxPromptTokens is > 0
                    ? prices.MaxPromptTokens!.Value
                    : maxWindow;
            if (defaultTokens <= 0) defaultTokens = maxWindow;

            if (defaultTokens > 0)
                ContextSizes.Add(new ContextSizeOption(
                    Converters.ModelContextTierConverter.FormatTokens(defaultTokens),
                    ContextTierDefault, defaultTokens));

            if (longContext != null)
            {
                var longTokens = longContext.MaxPromptTokens ?? maxWindow;
                if (longTokens > 0)
                    ContextSizes.Add(new ContextSizeOption(
                        Converters.ModelContextTierConverter.FormatTokens(longTokens),
                        ContextTierLong, longTokens));
            }

            ShowContextSize = ContextSizes.Count > 1;

            var persistedTier =
                settingsService.GetSettingValue<string>(CopilotModule.CopilotContextTierSettingKey);
            if (string.IsNullOrWhiteSpace(persistedTier)) persistedTier = ContextTierDefault;

            SelectedContextSize =
                ContextSizes.FirstOrDefault(x => x.Tier == persistedTier)
                ?? ContextSizes.FirstOrDefault();
        }
        finally
        {
            _suppressContextSizeApply = false;
        }
    }

    private ContextTier? ResolveContextTier() =>
        SelectedContextSize?.Tier == ContextTierLong ? ContextTier.LongContext : null;

    private void ApplyContextTierToSession()
    {
        if (_session == null) return;

        // The context tier can only be set when a session is created, so resume the current session
        // (preserving history) with the new tier applied.
        _requestedSessionId = CurrentSessionId;
        _ = Task.Run(async () =>
        {
            try
            {
                await InitializeSessionAsync();
            }
            catch (Exception ex)
            {
                ContainerLocator.Container.Resolve<ILogger>()
                    .LogError(ex, "Failed to apply Copilot context tier.");
            }
        });
    }

    public const string AutoTierDefault = "Default";
    public const string AutoTierFast = "Fast";
    public const string AutoTierEfficiency = "Efficiency";
    public const string AutoTierBalance = "Balance";
    public const string AutoTierIntelligence = "Intelligence";

    /// <summary>
    /// Routing preferences offered for the <c>auto</c> model. <see cref="AutoTierDefault"/> hands the
    /// choice back to the provider. Replaced by the tiers the runtime reports for the account, which
    /// can include HydraFusion.
    /// </summary>
    public ObservableCollection<CopilotAutoTierOption> AutoTiers { get; } = new(CopilotAutoTiers.Fallback);

    private bool IsAutoTierOffered(string? label) =>
        !string.IsNullOrWhiteSpace(label) && AutoTiers.Any(x => string.Equals(x.Label, label, StringComparison.Ordinal));

    /// <summary>
    /// Replaces the offered tiers and keeps the selection if it is still offered, otherwise falls
    /// back to the persisted preference or <see cref="AutoTierDefault"/>.
    /// </summary>
    private void SetAutoTiers(IReadOnlyList<CopilotAutoTierOption> tiers)
    {
        if (AutoTiers.Select(x => (x.Label, x.Id)).SequenceEqual(tiers.Select(x => (x.Label, x.Id)))) return;

        var selected = SelectedAutoTier;
        _suppressAutoTierApply = true;
        try
        {
            AutoTiers.Clear();
            foreach (var tier in tiers) AutoTiers.Add(tier);

            var persisted = settingsService.GetSettingValue<string>(CopilotModule.CopilotAutoTierSettingKey);
            SelectedAutoTier = IsAutoTierOffered(selected) ? selected
                : IsAutoTierOffered(persisted) ? persisted!
                : AutoTierDefault;
        }
        finally
        {
            _suppressAutoTierApply = false;
        }
    }

    /// <summary>
    /// Asks the runtime which Auto tiers the account can use. They are only reported when the runtime
    /// runs with <c>DYNAMIC_AUTO_TIERS</c>; without them the built-in tiers stay.
    /// </summary>
    private async Task<IReadOnlyList<CopilotAutoTierOption>> LoadAutoTiersAsync(CopilotClient client)
    {
        if (_byokConfiguration != null) return CopilotAutoTiers.Fallback;

        try
        {
            var list = await client.Rpc.Models.ListAsync(null, null);
            return CopilotAutoTiers.Build(list.Auto);
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>()
                .LogWarning(ex, "Failed to load the Copilot auto routing tiers.");
            return CopilotAutoTiers.Fallback;
        }
    }

    /// <summary>Offers the discovered tiers in the global Auto Routing setting as well.</summary>
    private void PublishAutoTierSetting()
    {
        if (settingsService.GetSetting(CopilotModule.CopilotAutoTierSettingKey) is not ComboBoxSetting setting) return;

        var labels = AutoTiers.Select(x => (object)x.Label).ToArray();
        if (setting.Options.SequenceEqual(labels)) return;
        setting.Options = labels;
    }

    /// <summary>
    /// True while the <c>auto</c> model is selected — only then does a routing preference apply.
    /// </summary>
    public bool ShowAutoTier
    {
        get;
        private set => SetProperty(ref field, value);
    }

    private bool _suppressAutoTierApply;

    /// <summary>
    /// Routing preference used when the session model is <c>auto</c>. The runtime records the
    /// request and commits it on the next turn that resolves a model, so a change here is not
    /// applied immediately.
    /// </summary>
    public string SelectedAutoTier
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || _suppressAutoTierApply) return;

            if (!_suppressModelSettingsWrite)
                settingsService.SetSettingValue(CopilotModule.CopilotAutoTierSettingKey, value);
            StoreCurrentSessionModelState();
            ApplyAutoTierToSession();
        }
    } = AutoTierDefault;

    private static bool IsAutoModel(ModelInfo? model) =>
        model != null && string.Equals(model.Id, CopilotModule.AutoModelId, StringComparison.OrdinalIgnoreCase);

    private void RefreshAutoTier(ModelInfo model)
    {
        ShowAutoTier = IsAutoModel(model);
        if (!ShowAutoTier) return;

        var persisted = settingsService.GetSettingValue<string>(CopilotModule.CopilotAutoTierSettingKey);

        _suppressAutoTierApply = true;
        try
        {
            SelectedAutoTier = IsAutoTierOffered(persisted) ? persisted : AutoTierDefault;
        }
        finally
        {
            _suppressAutoTierApply = false;
        }
    }

    private AutoTier? ResolveAutoTier() =>
        CopilotAutoTiers.ResolveId(AutoTiers, SelectedAutoTier) is { } id ? new AutoTier(id) : null;

    private string DescribeAutoTier(AutoTier? tier) => CopilotAutoTiers.Describe(AutoTiers, tier?.Value);

    private void ApplyAutoTierToSession()
    {
        var session = _session;
        if (session == null || !ShowAutoTier) return;

        var tier = ResolveAutoTier();

        _ = Task.Run(async () =>
        {
            try
            {
                await session.SetAutoTierAsync(tier);
            }
            catch (Exception ex) when (IsAutoModelRequiredError(ex))
            {
                // The session is not on `auto` (yet) - a pending model switch carries the
                // preference along, so there is nothing to recover from here.
                ContainerLocator.Container.Resolve<ILogger>()
                    .LogWarning("Copilot auto routing tier skipped: the session is not using the auto model.");
            }
            catch (Exception ex)
            {
                ContainerLocator.Container.Resolve<ILogger>()
                    .LogError(ex, "Failed to set Copilot auto routing tier.");
            }
        });
    }

    private static bool IsAutoModelRequiredError(Exception exception) =>
        exception.Message.Contains("requires the selected model", StringComparison.OrdinalIgnoreCase) ||
        exception.InnerException?.Message.Contains("requires the selected model",
            StringComparison.OrdinalIgnoreCase) == true;

    public bool ShowReasoningEffort
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string? SelectedReasoningEffort
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value != null && !_suppressReasoningEffortApply)
            {
                if (!_suppressModelSettingsWrite)
                    settingsService.SetSettingValue(CopilotModule.CopilotSelectedReasoningEffortSettingKey, value);
                StoreCurrentSessionModelState();
                ApplyModelToSession();
            }
        }
    }

    private bool _suppressReasoningEffortApply;

    private void RefreshReasoningEfforts(ModelInfo model)
    {
        var supported = model.Capabilities.Supports.ReasoningEffort
            ? model.SupportedReasoningEfforts ?? []
            : [];

        _suppressReasoningEffortApply = true;
        try
        {
            ReasoningEfforts.Clear();
            foreach (var effort in supported) ReasoningEfforts.Add(effort);

            ShowReasoningEffort = ReasoningEfforts.Count > 0;

            if (!ShowReasoningEffort)
            {
                SelectedReasoningEffort = null;
                return;
            }

            var persisted =
                settingsService.GetSettingValue<string>(CopilotModule.CopilotSelectedReasoningEffortSettingKey);

            SelectedReasoningEffort =
                !string.IsNullOrEmpty(persisted) && ReasoningEfforts.Contains(persisted)
                    ? persisted
                    : ResolveDefaultReasoningEffort(model);
        }
        finally
        {
            _suppressReasoningEffortApply = false;
        }
    }

    /// <summary>
    /// Picks the effort a fresh session should use: the model's own default, otherwise the Copilot
    /// CLI default ("medium"). Never falls back to the first supported entry, which would silently
    /// select "low".
    /// </summary>
    private string? ResolveDefaultReasoningEffort(ModelInfo model)
    {
        if (model.DefaultReasoningEffort is { } modelDefault && ReasoningEfforts.Contains(modelDefault))
            return modelDefault;

        var copilotDefault = ReasoningEfforts.FirstOrDefault(x =>
            string.Equals(x, CopilotModule.DefaultReasoningEffort, StringComparison.OrdinalIgnoreCase));
        if (copilotDefault != null) return copilotDefault;

        // The model uses a non-standard scale — prefer the middle of it over the lowest entry.
        return ReasoningEfforts.Count > 0 ? ReasoningEfforts[ReasoningEfforts.Count / 2] : null;
    }

    private void ApplyModelToSession()
    {
        var session = _session;
        var model = SelectedModel;
        if (session == null || model == null) return;

        // The user's choice wins over a model an agent pinned earlier.
        _appliedAgentModelId = null;

        var options = new SetModelOptions
        {
            ReasoningEffort = ShowReasoningEffort ? SelectedReasoningEffort : null
        };

        // The routing preference only exists for `auto`, and the runtime rejects it for any other
        // model, so it has to travel with the model switch instead of being set separately.
        if (IsAutoModel(model))
        {
            var tier = ResolveAutoTier();
            if (tier != null) options.AutoTier = tier;
            else options.ResetAutoTier = true;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await session.SetModelAsync(model.Id, options);
            }
            catch (Exception ex)
            {
                ContainerLocator.Container.Resolve<ILogger>()
                    .LogError(ex, "Failed to switch Copilot model to {Model}.", model.Id);
            }
        });
    }

    public abstract string Name { get; }

    public ChatServiceBlocker? Blocker
    {
        get;
        protected set => SetProperty(ref field, value);
    }

    public bool UsesGitHubAuthentication
    {
        get;
        protected set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(IsByok));
        }
    } = true;

    public bool IsByok => !UsesGitHubAuthentication && !IsOneWareCloud;

    public string? CurrentSessionId
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public Control BottomUiExtension => new CopilotChatExtensionView()
    {
        DataContext = this
    };

    public Control FooterUiExtension
    {
        get
        {
            EnsureApprovalModeSync();
            return new CopilotChatFooterView { DataContext = this };
        }
    }

    private bool _approvalModeSyncInitialized;

    private void EnsureApprovalModeSync()
    {
        if (_approvalModeSyncInitialized) return;
        _approvalModeSyncInitialized = true;
        settingsService.GetSettingObservable<string>(CopilotModule.CopilotApprovalModeSettingKey)
            .Subscribe(_ => OnPropertyChanged(nameof(SelectedApprovalMode)));
        settingsService.GetSettingObservable<string>(CopilotModule.CopilotInteractionModeSettingKey)
            .Subscribe(_ => OnPropertyChanged(nameof(SelectedInteractionMode)));
    }

    public Control TopUiExtension
    {
        get
        {
            EnsureAttachmentTracking();
            return new CopilotChatAttachmentsView { DataContext = this };
        }
    }

    public Control HeaderUiExtension => new CopilotChatHeaderView
    {
        DataContext = this
    };

    #region Account

    /// <summary>
    ///     Auth type of a login that OneWare stored itself and can therefore remove again. Every other
    ///     source (gh CLI, environment variable, API key) is owned outside of OneWare.
    /// </summary>
    private const string RemovableAuthType = "user";

    /// <summary>GitHub account the Copilot CLI is signed in with, if known.</summary>
    public string? AccountLogin
    {
        get;
        protected set => SetProperty(ref field, value);
    }

    /// <summary>How the CLI is authenticated ("user", "gh-cli", "env", ...).</summary>
    public string? AccountAuthType
    {
        get;
        protected set => SetProperty(ref field, value);
    }

    /// <summary>Account line for the header menu, including where the login comes from.</summary>
    public string? AccountStatusText
    {
        get;
        protected set => SetProperty(ref field, value);
    }

    public bool IsAuthenticated
    {
        get;
        protected set => SetProperty(ref field, value);
    }

    /// <summary>
    ///     Signing out is only possible for a login performed through OneWare. The CLI also accepts
    ///     credentials from the gh CLI or from COPILOT_GITHUB_TOKEN/GH_TOKEN/GITHUB_TOKEN, and those
    ///     have to be removed where they are configured.
    /// </summary>
    public bool CanSignOut
    {
        get;
        protected set => SetProperty(ref field, value);
    }

    public IAsyncRelayCommand<Control?> SignInCommand => field ??= new AsyncRelayCommand<Control?>(SignInAsync);

    public IAsyncRelayCommand<Control?> SignOutCommand => field ??= new AsyncRelayCommand<Control?>(SignOutAsync);

    protected void ApplyAuthStatus(GetAuthStatusResponse? status)
    {
        IsAuthenticated = status?.IsAuthenticated ?? false;
        AccountLogin = IsAuthenticated ? status?.Login : null;
        AccountAuthType = IsAuthenticated ? status?.AuthType : null;
        CanSignOut = IsAuthenticated && IsRemovableAuth(AccountAuthType);
        AccountStatusText = IsAuthenticated
            ? string.IsNullOrWhiteSpace(AccountLogin)
                ? DescribeAuthSource(AccountAuthType)
                : $"{AccountLogin} ({DescribeAuthSource(AccountAuthType)})"
            : null;
    }

    protected virtual void ApplyByokStatus(ByokConfiguration configuration)
    {
        UsesGitHubAuthentication = false;
        AccountLogin = null;
        CanSignOut = false;
        IsAuthenticated = false;
        AccountAuthType = "byok";
        AccountStatusText = $"{configuration.DisplayName} · {configuration.BaseUrl}";
    }

    private void ApplyGitHubProviderStatus()
    {
        UsesGitHubAuthentication = true;
        ApplyAuthStatus(null);
    }

    private static bool IsRemovableAuth(string? authType) =>
        string.Equals(authType, RemovableAuthType, StringComparison.OrdinalIgnoreCase);

    private static string DescribeAuthSource(string? authType) => authType?.ToLowerInvariant() switch
    {
        RemovableAuthType => "GitHub login",
        "gh-cli" or "ghcli" => "GitHub CLI",
        "env" => "environment variable",
        "api-key" or "apikey" => "API key",
        null or "" => "unknown source",
        _ => authType
    };

    private async Task SignInAsync(Control? owner)
    {
        if (!IsConnectionOwner)
        {
            await ConnectionOwner.SignInAsync(owner);
            MirrorConnectionStateFrom(ConnectionOwner);
            return;
        }

        if (IsAuthenticated) return;

        await SignInCoreAsync(owner);
    }

    protected virtual async Task SignInCoreAsync(Control? owner)
    {
        if (await AuthenticateAsync(owner)) await InitializeAsync();
    }

    /// <summary>
    /// Stops the runtime, runs <paramref name="whileStopped"/> (e.g. to clean up files the runtime holds)
    /// and starts it again, resuming the current conversation when it still exists.
    /// </summary>
    protected async Task RestartAsync(Action? whileStopped = null)
    {
        if (!IsConnectionOwner)
        {
            await ConnectionOwner.RestartAsync(whileStopped).ConfigureAwait(false);
            MirrorConnectionStateFrom(ConnectionOwner);
            return;
        }

        await _sync.WaitAsync().ConfigureAwait(false);
        try
        {
            _requestedSessionId ??= CurrentSessionId;
            foreach (var sibling in GetSiblingsSnapshot())
                sibling._requestedSessionId ??= sibling.CurrentSessionId;
            await DisposeAsync();

            // Runs before SessionReset so the chat view forgets cleared sessions
            // before it tries to resume the remembered one.
            whileStopped?.Invoke();
        }
        finally
        {
            _sync.Release();
        }

        SessionReset?.Invoke(this, EventArgs.Empty);
        RaiseSiblingSessionReset();
        await InitializeAsync();
    }

    /// <summary>Tells the chat view that all stored sessions of this service were deleted.</summary>
    protected void NotifyHistoryCleared()
    {
        _requestedSessionId = null;
        HistoryCleared?.Invoke(this, EventArgs.Empty);
        foreach (var sibling in GetSiblingsSnapshot())
        {
            sibling._requestedSessionId = null;
            sibling.HistoryCleared?.Invoke(sibling, EventArgs.Empty);
        }
    }

    public bool PrepareMessage(string text, bool replaceExisting = false)
    {
        RaiseEvent(new ChatPrepareMessageEvent(text, replaceExisting));
        return true;
    }

    protected void RaiseEvent(ChatEvent chatEvent) => EventReceived?.Invoke(this, chatEvent);

    protected void RaiseStatus(StatusEvent statusEvent) => StatusChanged?.Invoke(this, statusEvent);

    private async Task SignOutAsync(Control? owner)
    {
        if (!IsConnectionOwner)
        {
            await ConnectionOwner.SignOutAsync(owner);
            MirrorConnectionStateFrom(ConnectionOwner);
            return;
        }

        var ownerWindow = owner != null ? TopLevel.GetTopLevel(owner) as Window : null;

        var confirmation = await windowService.ShowYesNoAsync("Sign out",
            string.IsNullOrWhiteSpace(AccountLogin)
                ? "Sign out of GitHub Copilot?"
                : $"Sign out of GitHub Copilot ({AccountLogin})?",
            MessageBoxIcon.Warning, ownerWindow);

        if (confirmation != MessageBoxStatus.Yes) return;

        if (!await RunSignOutAsync())
        {
            await windowService.ShowMessageAsync("Sign out",
                "Could not sign out of GitHub Copilot. See the output for details.",
                MessageBoxIcon.Error, ownerWindow);
            return;
        }

        // Drop the conversation of the signed out account instead of resuming it after the next login.
        _requestedSessionId = null;
        SessionReset?.Invoke(this, EventArgs.Empty);

        // Re-initializing refreshes the account state and offers the login button again.
        await InitializeAsync();

        // The CLI falls back to any other credential it can find, so signing out of the OneWare login
        // does not necessarily leave the CLI unauthenticated.
        if (IsAuthenticated)
            await windowService.ShowMessageAsync("Sign out",
                $"The GitHub login was removed, but Copilot is still authenticated through the " +
                $"{DescribeAuthSource(AccountAuthType)}. Remove it there to sign out completely.",
                MessageBoxIcon.Info, ownerWindow);
    }

    private async Task<bool> RunSignOutAsync()
    {
        if (_client == null) return false;

        try
        {
            var removedAny = false;

            // The CLI can hold several stored users; HasMoreUsers tells us another one took over.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var currentAuth = await _client.Rpc.Account.GetCurrentAuthAsync();

                if (currentAuth.AuthInfo is not { } authInfo || !IsRemovableAuth(authInfo.Type)) break;

                var result = await _client.Rpc.Account.LogoutAsync(null, authInfo);
                removedAny = true;

                if (!result.HasMoreUsers) break;
            }

            if (removedAny) ApplyAuthStatus(null);

            return removedAny;
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogError(e, "Copilot sign out failed.");
            return false;
        }
    }

    #endregion

    #region Attachments

    private bool _attachmentTrackingInitialized;
    private bool _activeFileDismissed;
    private IExtendedDocument? _activeDocument;
    private IEditor? _trackedEditor;

    // The active file is only sent when text is selected in it, unless the user switched the chip.
    // The choice holds until another file is focused, the selection appears or disappears, or a message is sent.
    private bool? _activeFileIncludedOverride;
    private bool _activeFileHadSelection;

    /// <summary>Files the user explicitly attached for the next message.</summary>
    public ObservableCollection<CopilotAttachmentViewModel> Attachments { get; } = new();

    /// <summary>The implicit, auto-tracked chip for the currently focused editor file.</summary>
    public CopilotAttachmentViewModel? ActiveFileAttachment
    {
        get;
        private set => SetProperty(ref field, value);
    }

    private void EnsureAttachmentTracking()
    {
        if (_attachmentTrackingInitialized) return;
        _attachmentTrackingInitialized = true;

        mainDockService.PropertyChanged += OnDockServicePropertyChanged;
        RefreshActiveFileAttachment(focusChanged: true);
    }

    private void OnDockServicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IMainDockService.CurrentDocument))
        {
            RefreshActiveFileAttachment(focusChanged: true);
        }
    }

    private void OnEditorSelectionChanged(object? sender, EventArgs e) =>
        RefreshActiveFileAttachment(focusChanged: false);

    private void RefreshActiveFileAttachment(bool focusChanged)
    {
        try
        {
            var currentDocument = mainDockService.CurrentDocument;

            if (!ReferenceEquals(currentDocument, _activeDocument))
            {
                _activeDocument = currentDocument;
                TrackSelection(currentDocument as IEditor);

                // Moving focus to a different file revives a previously dismissed active-file chip.
                if (focusChanged)
                {
                    _activeFileDismissed = false;
                    _activeFileIncludedOverride = null;
                }
            }

            var attachment = _activeFileDismissed ? null : BuildActiveFileAttachment(currentDocument);
            var hasSelection = attachment?.Detail != null;
            if (hasSelection != _activeFileHadSelection)
            {
                _activeFileHadSelection = hasSelection;
                _activeFileIncludedOverride = null;
            }

            if (attachment != null)
            {
                attachment.IsIncluded = _activeFileIncludedOverride ?? hasSelection;
                attachment.OnToggled(a => _activeFileIncludedOverride = a.IsIncluded);
            }

            var previous = ActiveFileAttachment;
            ActiveFileAttachment = attachment;
            previous?.Dispose();
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(e, "Failed to update the active file attachment.");
        }
    }

    private void TrackSelection(IEditor? editor)
    {
        if (ReferenceEquals(editor, _trackedEditor)) return;
        if (_trackedEditor != null) _trackedEditor.Editor.TextArea.SelectionChanged -= OnEditorSelectionChanged;
        _trackedEditor = editor;
        if (_trackedEditor != null) _trackedEditor.Editor.TextArea.SelectionChanged += OnEditorSelectionChanged;
    }

    private CopilotAttachmentViewModel? BuildActiveFileAttachment(IExtendedDocument? document)
    {
        if (document == null || string.IsNullOrEmpty(document.FullPath)) return null;

        var name = Path.GetFileName(document.FullPath);
        var selection = TryGetSelection(document, out var selectionText);

        return new CopilotAttachmentViewModel(
            document.FullPath,
            name,
            isActiveFile: true,
            RemoveAttachment,
            selection,
            selectionText);
    }

    private static CopilotAttachmentViewModel.SelectionRange? TryGetSelection(IExtendedDocument document, out string? selectionText)
    {
        selectionText = null;

        if(document is not IEditor editor) return null;
        
        var textArea = editor.Editor.TextArea;
        if (textArea.Selection.IsEmpty) return null;

        var start = textArea.Selection.StartPosition;
        var end = textArea.Selection.EndPosition;

        // Normalize so Start precedes End regardless of drag direction.
        if (end.Line < start.Line || (end.Line == start.Line && end.Column < start.Column))
            (start, end) = (end, start);

        selectionText = editor.Editor.SelectedText;

        return new CopilotAttachmentViewModel.SelectionRange(
            start.Line, start.Column, end.Line, end.Column);
    }

    private void RemoveAttachment(CopilotAttachmentViewModel attachment)
    {
        if (attachment.IsActiveFile)
        {
            _activeFileDismissed = true;
            ActiveFileAttachment = null;
        }
        else
        {
            Attachments.Remove(attachment);
        }
        attachment.Dispose();
    }

    public IAsyncRelayCommand<Visual?> AddAttachmentCommand => field ??= new AsyncRelayCommand<Visual?>(AddAttachmentAsync);

    private async Task AddAttachmentAsync(Visual? source)
    {
        var owner = source != null ? TopLevel.GetTopLevel(source) : null;
        if (owner == null) return;

        var files = await StorageProviderHelper.SelectFilesAsync(owner, "Add Attachment", null);

        foreach (var file in files)
        {
            if (string.IsNullOrEmpty(file)) continue;
            if (Attachments.Any(a => string.Equals(a.FilePath, file, StringComparison.OrdinalIgnoreCase))) continue;

            Attachments.Add(new CopilotAttachmentViewModel(
                file, Path.GetFileName(file), isActiveFile: false, RemoveAttachment));
        }
    }

    private IList<Attachment>? CollectAttachments()
    {
        // Rebuild the active-file chip from the live editor so the sent payload reflects the
        // current selection even if the chip display lagged.
        RefreshActiveFileAttachment(focusChanged: false);

        var result = new List<Attachment>();
        if (ActiveFileAttachment is { IsIncluded: true }) result.Add(ActiveFileAttachment.ToSdkAttachment());
        result.AddRange(Attachments.Select(a => a.ToSdkAttachment()));

        return result.Count > 0 ? result : null;
    }

    private void ClearAttachmentsAfterSend()
    {
        foreach (var attachment in Attachments)
            attachment.Dispose();
        Attachments.Clear();
        _activeFileDismissed = false;
        _activeFileIncludedOverride = null;
        RefreshActiveFileAttachment(focusChanged: false);
    }

    public bool TryAddImageAttachment(byte[] data, string mimeType, string displayName)
    {
        EnsureAttachmentTracking();
        Attachments.Add(new CopilotAttachmentViewModel(data, mimeType, displayName, isActiveFile: false, RemoveAttachment));
        return true;
    }

    #endregion


    public event EventHandler? SessionReset;
    public event EventHandler? HistoryCleared;
    public event EventHandler<ChatEvent>? EventReceived;
    public event EventHandler<StatusEvent>? StatusChanged;

    /// <summary>
    /// Chats with their own model provider (e.g. OneWare Agents) still run on the Copilot CLI, which looks
    /// like it needs GitHub. Explains that it is only the local agent runtime there.
    /// </summary>
    private string GetCliRuntimeNote() => _byokConfiguration == null
        ? string.Empty
        : $" {Name} only uses it as the local agent runtime, so no GitHub account or Copilot subscription is needed.";

    private async Task<bool> InstallCopilotCLiAsync(Control? owner, bool update = false)
    {
        var cliPath = CopilotModule.GetCliPath(paths);

        if (!update && File.Exists(cliPath)) return true;

        // Resume the conversation that was active before the reinstall/update
        // instead of starting an empty session. Has to happen before the runtime is shut down,
        // because that clears the current session id.
        _requestedSessionId ??= CurrentSessionId;

        // A running Copilot CLI keeps its own executable open, and overwriting it fails with
        // "Text file busy" (Unix) or a sharing violation (Windows). Shut the runtime down and make
        // sure the OS released the files before the installer extracts the new version.
        await ShutdownCliAsync(cliPath);

        // The package can still be registered as installed while the executable is gone (deleted
        // manually or a broken extraction). Installing would then report "already installed"
        // without restoring the CLI, so remove the stale installation first.
        if (!File.Exists(cliPath) &&
            packageService.Packages.TryGetValue(CopilotModule.CopilotPackage.Id!, out var packageState) &&
            packageState.InstalledVersion != null)
            await packageService.RemoveAsync(CopilotModule.CopilotPackage.Id!);

        var installResult = await packageWindowService.QuickInstallPackageAsync(CopilotModule.CopilotPackage.Id!);

        if (!installResult)
        {
            // The runtime was stopped for the install, so bring it back up on the old version.
            await InitializeAsync();
            return false;
        }

        SessionReset?.Invoke(this, EventArgs.Empty);

        await InitializeAsync();
        await AuthenticateAsync(owner);

        return installResult;
    }

    /// <summary>
    /// Grace period the Copilot runtime gets to exit on its own before its processes are killed.
    /// </summary>
    private static readonly TimeSpan CliShutdownGracePeriod = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Additional time the operating system gets to release the executable after the remaining
    /// processes were killed.
    /// </summary>
    private static readonly TimeSpan CliKillTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Stops the Copilot runtime and waits until its executable can be overwritten, killing any
    /// process still running from the CLI installation directory if the graceful shutdown was not
    /// enough.
    /// </summary>
    private async Task ShutdownCliAsync(string? cliPath)
    {
        await DisposeAsync();

        if (string.IsNullOrWhiteSpace(cliPath) || !File.Exists(cliPath)) return;

        if (await ProcessHelper.WaitForFileReleaseAsync(cliPath, CliShutdownGracePeriod)) return;

        var installDirectory = Path.GetDirectoryName(cliPath);
        if (installDirectory == null) return;

        if (!await ProcessHelper.ReleaseDirectoryAsync(installDirectory, CliKillTimeout))
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(
                "Copilot CLI at {Path} is still in use; the update may fail.", cliPath);
    }

    private async Task<bool> AuthenticateAsync(Control? owner)
    {
        try
        {
            if (GetByokConfiguration() != null) return true;
            if (_client == null) return false;

            bool isAuthenticated;
            try
            {
                var currentAuthStatus = await _client.GetAuthStatusAsync();
                isAuthenticated = currentAuthStatus.IsAuthenticated;
                ApplyAuthStatus(currentAuthStatus);
            }
            catch (IOException ex) when (ex.InnerException?.GetType().Name == "RemoteInvocationException" &&
                                         ex.Message.Contains("401"))
            {
                // Treat 401 authentication errors as unauthenticated
                ContainerLocator.Container.Resolve<ILogger>().LogWarning(ex,
                    "Authentication check failed with 401, treating as unauthenticated.");
                isAuthenticated = false;
                ApplyAuthStatus(null);
            }

            if (isAuthenticated) return true;

            var cliPath = CopilotModule.GetCliPath(paths);

            if (!File.Exists(cliPath)) return false;

            var viewModel = new DeviceCodeLoginViewModel("Login to GitHub Copilot",
                "Authorize OneWare in your browser to finish the sign in.",
                (prompt, token) => RunCopilotLoginAsync(cliPath, prompt, token));

            var view = new CopilotDeviceLoginView
            {
                DataContext = viewModel
            };

            var ownerWindow = owner != null ? TopLevel.GetTopLevel(owner) as Window : null;

            // The view model owns the login task and closes the dialog on success.
            await windowService.ShowDialogAsync(view, ownerWindow);

            if (viewModel.Success)
            {
                // Keep the previous conversation (if any) across the re-login.
                _requestedSessionId ??= CurrentSessionId;
                SessionReset?.Invoke(this, EventArgs.Empty);
                return await InitializeAsync();
            }

            return false;
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogError(e.Message, e);
            return false;
        }
    }

    public async Task<bool> InitializeAsync()
    {
        if (!IsConnectionOwner)
            return await InitializeSiblingAsync().ConfigureAwait(false);

        var cliPath = CopilotModule.GetCliPath(paths);


        await _sync.WaitAsync().ConfigureAwait(false);
        var notifySiblings = false;

        try
        {
            // Another tab already runs a session on this connection: a tab that starts using the owner
            // instance must not restart the shared runtime under it.
            if (_client != null && Blocker == null && GetSiblingsSnapshot().Length > 0)
            {
                StatusChanged?.Invoke(this, new StatusEvent(true, "Copilot started"));
                return true;
            }

            notifySiblings = _client != null || GetSiblingsSnapshot().Any(x => x.CurrentSessionId != null);
            await DisposeAsync();

            if (!await PrepareInitializationAsync())
                return false;

            _byokConfiguration = GetByokConfiguration();
            if (_byokConfiguration == null)
                ApplyGitHubProviderStatus();
            else
                ApplyByokStatus(_byokConfiguration);

            if (!File.Exists(cliPath))
            {
                StatusChanged?.Invoke(this, new StatusEvent(false, "CLI Not found"));
                Blocker = new ChatServiceBlocker("Copilot CLI required",
                    $"{Name} needs the Copilot CLI. Install it to start chatting.{GetCliRuntimeNote()}")
                {
                    ActionText = "Install Copilot CLI",
                    ActionCommand = new AsyncRelayCommand<Control?>(x => InstallCopilotCLiAsync(x))
                };
                return false;
            }

            // The SDK only works reliably with the CLI version it was built for, so this applies to BYOK chats too.
            if (packageService.IsLoaded || await packageService.RefreshAsync(false))
            {
                if (packageService.Packages.TryGetValue(CopilotModule.CopilotPackage.Id!, out var state) &&
                    state.Status is PackageStatus.UpdateAvailable)
                {
                    StatusChanged?.Invoke(this, new StatusEvent(false, "CLI Update Available"));
                    Blocker = new ChatServiceBlocker("Copilot CLI update available",
                        $"Update the Copilot CLI to continue chatting.{GetCliRuntimeNote()}")
                    {
                        ActionText = "Update Copilot CLI",
                        ActionCommand = new AsyncRelayCommand<Control?>(x => InstallCopilotCLiAsync(x, true))
                    };
                    return false;
                }
            }

            // MCP servers inherit the runtime's environment; the login shell's PATH lets them find npx and co.
            var connection = RuntimeConnection.ForStdio(cliPath, []);
            var environment = await McpConnectorHub.GetRuntimeEnvironmentAsync();
            // Copilot's service reports the Auto tiers the account can use, including HydraFusion.
            connection.Environment = _byokConfiguration == null
                ? CopilotSessionConfiguration.WithRuntimeFeatureFlag(environment,
                    CopilotSessionConfiguration.DynamicAutoTiersFeatureFlag, OperatingSystem.IsWindows())
                : environment;

            var clientOptions = new CopilotClientOptions
            {
                WorkingDirectory = paths.ProjectsDirectory,
                ClientInfo = BuildClientInfo(),
                Connection = connection,
                UseLoggedInUser = _byokConfiguration == null
            };

            if (_byokConfiguration != null)
            {
                clientOptions.Mode = CopilotClientMode.Empty;
                clientOptions.BaseDirectory = GetByokDataDirectory(_byokConfiguration);
                clientOptions.OnListModels = cancellationToken =>
                    ListByokModelsAsync(_byokConfiguration, cancellationToken);
            }

            clientOptions.RequestHandler = CreateRequestHandler();

            _client = new CopilotClient(clientOptions);

            if (_byokConfiguration == null)
            {
                bool isAuthenticated;
                try
                {
                    var authStatus = await _client.GetAuthStatusAsync();
                    isAuthenticated = authStatus.IsAuthenticated;
                    ApplyAuthStatus(authStatus);
                }
                catch (IOException ex) when (ex.InnerException?.GetType().Name == "RemoteInvocationException" &&
                                             ex.Message.Contains("401"))
                {
                    // Treat 401 authentication errors as unauthenticated
                    ContainerLocator.Container.Resolve<ILogger>().LogWarning(ex,
                        "Authentication check failed with 401, treating as unauthenticated.");
                    isAuthenticated = false;
                    ApplyAuthStatus(null);
                }

                if (!isAuthenticated)
                {
                    StatusChanged?.Invoke(this, new StatusEvent(false, "Not Authenticated"));
                    Blocker = new ChatServiceBlocker("Sign in to GitHub Copilot",
                        "Copilot uses your GitHub account. Sign in to start chatting.")
                    {
                        ActionText = "Login with GitHub",
                        ActionCommand = new AsyncRelayCommand<Control?>(AuthenticateAsync)
                    };
                    return false;
                }
            }

            StatusChanged?.Invoke(this, new StatusEvent(false, $"Starting Copilot..."));

            await _client.StartAsync();

            var models = await _client.ListModelsAsync();
            var autoTiers = await LoadAutoTiersAsync(_client);

            StatusChanged?.Invoke(this, new StatusEvent(true, $"Copilot started"));
            Blocker = null;

            ReplaceModels(models);
            SetAutoTiers(autoTiers);
            Dispatcher.UIThread.Post(PublishAutoTierSetting);

            ApplyModelSelection(ResolveDefaultSelectedModel(), null, null, null, writeSettings: false,
                applyToSession: false);

            return true;
        }
        catch (Exception ex)
        {
            if (HandleInitializationError(ex)) return false;

            StatusChanged?.Invoke(this, new StatusEvent(false, "Copilot unavailable"));
            Blocker = null;
            EventReceived?.Invoke(this, new ChatErrorEvent(ex.Message));

            return false;
        }
        finally
        {
            _sync.Release();
            if (notifySiblings) RaiseSiblingSessionReset();
        }
    }

    private async Task<bool> InitializeSiblingAsync()
    {
        var owner = ConnectionOwner;

        await owner._sync.WaitAsync().ConfigureAwait(false);
        try
        {
            if (owner._client != null)
            {
                MirrorConnectionStateFrom(owner);
                ApplyModelSelection(ResolveDefaultSelectedModel(), null, null, null, writeSettings: false,
                    applyToSession: false);
                if (owner.Blocker != null) return false;

                // The owner reported its connection before this session existed.
                StatusChanged?.Invoke(this, new StatusEvent(true, "Copilot started"));
                return true;
            }
        }
        finally
        {
            owner._sync.Release();
        }

        var initialized = await owner.InitializeAsync().ConfigureAwait(false);

        await owner._sync.WaitAsync().ConfigureAwait(false);
        try
        {
            MirrorConnectionStateFrom(owner);
            ApplyModelSelection(ResolveDefaultSelectedModel(), null, null, null, writeSettings: false,
                applyToSession: false);
            return initialized;
        }
        finally
        {
            owner._sync.Release();
        }
    }

    /// <summary>
    /// Identifies OneWare on the runtime handshake so Copilot attributes requests to the IDE
    /// instead of falling back to the SDK's generic identity.
    /// </summary>
    private CopilotClientInfo BuildClientInfo() => new()
    {
        ApplicationName = paths.AppName,
        ApplicationVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(),
        IntegrationName = "OneWare.Copilot",
        IntegrationVersion = typeof(CopilotChatServiceBase).Assembly.GetName().Version?.ToString()
    };

    protected sealed record ByokConfiguration(
        string DisplayName,
        string Type,
        string BaseUrl,
        string ApiKeyEnvironmentVariable,
        string ModelOverride,
        string WireApi);

    #region Provider hooks

    /// <summary>Runs before the runtime starts. Returning <c>false</c> aborts the initialization.</summary>
    protected virtual Task<bool> PrepareInitializationAsync() => Task.FromResult(true);

    /// <summary>Handles an initialization failure. Returning <c>true</c> suppresses the generic error.</summary>
    protected virtual bool HandleInitializationError(Exception exception) => false;

    /// <summary>Intercepts the LLM requests of the runtime, or <c>null</c> to let the runtime send them.</summary>
    protected virtual CopilotRequestHandler? CreateRequestHandler() => null;

    protected virtual void ConfigureProvider(GitHub.Copilot.ProviderConfig provider, ByokConfiguration configuration)
    {
    }

    protected virtual Task AuthorizeModelListRequestAsync(HttpRequestMessage request,
        ByokConfiguration configuration, CancellationToken cancellationToken)
    {
        var apiKey = ResolveByokApiKey(configuration);
        if (string.IsNullOrWhiteSpace(apiKey)) return Task.CompletedTask;

        if (configuration.Type == "anthropic")
        {
            request.Headers.TryAddWithoutValidation("x-api-key", apiKey);
            request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        else
        {
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Returns a provider-supplied reason for a failed model list request, or throws a more specific exception.
    /// </summary>
    protected virtual Task<string?> ReadModelListErrorAsync(HttpResponseMessage response,
        CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    /// <summary>Applies provider-specific metadata of a <c>/models</c> entry to the model.</summary>
    protected virtual void ApplyModelMetadata(ModelInfo model, JsonElement item)
    {
    }

    /// <summary>Provider-specific additions to the runtime instructions of the system message.</summary>
    protected virtual IEnumerable<string> GetRuntimeInstructions() => [];

    protected virtual void ConfigureMessageOptions(MessageOptions options)
    {
    }

    /// <summary>Handles a session error. Returning <c>true</c> suppresses the generic error message.</summary>
    protected virtual bool HandleSessionError(SessionErrorEvent error, string? agentId) => false;

    #endregion

    protected virtual ByokConfiguration? GetByokConfiguration()
    {
        var provider = settingsService.GetSettingValue<string>(CopilotModule.CopilotProviderSettingKey);
        if (provider == CopilotModule.ProviderGitHubCopilot) return null;

        var configuredEndpoint =
            settingsService.GetSettingValue<string>(CopilotModule.CopilotByokEndpointSettingKey).Trim();
        var (type, defaultEndpoint) = provider switch
        {
            CopilotModule.ProviderOpenAiCompatible => ("openai", "http://localhost:11434/v1"),
            CopilotModule.ProviderAnthropic => ("anthropic", "https://api.anthropic.com"),
            _ => throw new InvalidOperationException($"Unsupported model provider '{provider}'.")
        };

        var baseUrl = string.IsNullOrWhiteSpace(configuredEndpoint) ? defaultEndpoint : configuredEndpoint;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("http" or "https"))
            throw new InvalidOperationException(
                $"The BYOK endpoint '{baseUrl}' must be an absolute HTTP or HTTPS URL.");

        return new ByokConfiguration(
            provider,
            type,
            baseUrl.TrimEnd('/'),
            settingsService
                .GetSettingValue<string>(CopilotModule.CopilotByokApiKeyEnvironmentVariableSettingKey).Trim(),
            settingsService.GetSettingValue<string>(CopilotModule.CopilotByokModelSettingKey).Trim(),
            settingsService.GetSettingValue<string>(CopilotModule.CopilotByokWireApiSettingKey));
    }

    private GitHub.Copilot.ProviderConfig? BuildProviderConfig()
    {
        if (_byokConfiguration == null) return null;

        var provider = new GitHub.Copilot.ProviderConfig
        {
            Type = _byokConfiguration.Type,
            BaseUrl = _byokConfiguration.BaseUrl,
            ApiKey = ResolveByokApiKey(_byokConfiguration)
        };

        if (_byokConfiguration.Type == "openai")
            provider.WireApi = _byokConfiguration.WireApi;

        ConfigureProvider(provider, _byokConfiguration);

        return provider;
    }

    private static string? ResolveByokApiKey(ByokConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.ApiKeyEnvironmentVariable)) return null;

        var apiKey = Environment.GetEnvironmentVariable(configuration.ApiKeyEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException(
                $"Environment variable '{configuration.ApiKeyEnvironmentVariable}' does not contain a BYOK API key.");

        return apiKey;
    }

    protected string GetByokDataDirectory(ByokConfiguration configuration)
    {
        var identity = Encoding.UTF8.GetBytes(
            $"{configuration.Type}\n{configuration.BaseUrl}");
        var providerHash = Convert.ToHexString(SHA256.HashData(identity))[..16].ToLowerInvariant();
        var directory = Path.Combine(paths.AppDataDirectory, "Copilot", "BYOK", providerHash);
        Directory.CreateDirectory(directory);
        return directory;
    }

    private async Task<IList<ModelInfo>> ListByokModelsAsync(ByokConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(configuration.ModelOverride))
            return [CreateByokModel(configuration.ModelOverride, configuration.ModelOverride)];

        var modelsUrl = configuration.Type == "anthropic" &&
                        !configuration.BaseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{configuration.BaseUrl}/v1/models"
            : $"{configuration.BaseUrl}/models";

        using var request = new HttpRequestMessage(HttpMethod.Get, modelsUrl);
        await AuthorizeModelListRequestAsync(request, configuration, cancellationToken);

        using var response = await ByokHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var providerMessage = await ReadModelListErrorAsync(response, cancellationToken);

            throw new InvalidOperationException(
                $"Could not list models from {configuration.DisplayName}: " +
                $"{(int)response.StatusCode} {response.ReasonPhrase}." +
                (string.IsNullOrWhiteSpace(providerMessage)
                    ? " Configure a Model Override if this endpoint does not support model discovery."
                    : $" {providerMessage}"));
        }

        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException(
                $"The model response from {configuration.DisplayName} did not contain a data array.");

        var models = new List<ModelInfo>();
        foreach (var item in data.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idProperty)) continue;
            var id = idProperty.GetString();
            if (string.IsNullOrWhiteSpace(id)) continue;

            var name = item.TryGetProperty("display_name", out var displayNameProperty)
                ? displayNameProperty.GetString()
                : item.TryGetProperty("name", out var nameProperty)
                    ? nameProperty.GetString()
                    : null;
            var model = CreateByokModel(id, string.IsNullOrWhiteSpace(name) ? id : name);
            ApplyModelMetadata(model, item);
            models.Add(model);
        }

        if (models.Count == 0)
            throw new InvalidOperationException(
                $"{configuration.DisplayName} returned no models. Configure a Model Override to use a known model ID.");

        return models
            .DistinctBy(model => model.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(model => model.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    protected static ModelInfo CreateByokModel(string id, string name) => new()
    {
        Id = id,
        Name = name,
        Capabilities = new GitHub.Copilot.ModelCapabilities
        {
            Limits = new ModelLimits
            {
                MaxContextWindowTokens = 0,
                MaxPromptTokens = 0
            },
            Supports = new ModelSupports
            {
                ReasoningEffort = false,
                Vision = false
            }
        }
    };

    /// <summary>Creates a new session, or resumes <see cref="_requestedSessionId"/> when one is requested.</summary>
    /// <summary>Creates (or resumes) the session unless there is one already.</summary>
    private async Task EnsureSessionAsync()
    {
        if (_session != null) return;

        await _initGate.WaitAsync();
        try
        {
            if (_session != null) return;

            var sessionId = _requestedSessionId;
            _requestedSessionId = null;
            await InitializeSessionCoreAsync(sessionId);
        }
        finally
        {
            _initGate.Release();
        }
    }

    private async Task InitializeSessionAsync()
    {
        await _initGate.WaitAsync();
        try
        {
            var sessionId = _requestedSessionId;
            _requestedSessionId = null;
            await InitializeSessionCoreAsync(sessionId);
        }
        finally
        {
            _initGate.Release();
        }
    }

    /// <summary>Resumes <paramref name="sessionId"/> unless this instance already holds it.</summary>
    private async Task ResumeSessionIfNeededAsync(string sessionId)
    {
        await _initGate.WaitAsync();
        try
        {
            if (string.Equals(_requestedSessionId, sessionId, StringComparison.Ordinal)) _requestedSessionId = null;

            // Activation and session resets can both ask for the same chat; resuming it twice fails.
            if (_session != null && string.Equals(_session.SessionId, sessionId, StringComparison.Ordinal)) return;

            await InitializeSessionCoreAsync(sessionId);
        }
        finally
        {
            _initGate.Release();
        }
    }

    private async Task InitializeSessionCoreAsync(string? sessionId)
    {
        var client = Client;
        if (client == null) return;

        await DisposeSessionAsync();

        if (SelectedModel == null)
        {
            EventReceived?.Invoke(this,
                new ChatErrorEvent("No Model Selected"));
            return;
        }

        StatusChanged?.Invoke(this, new StatusEvent(true, $"Connecting to {SelectedModel.Name}..."));

        var storedModelState = string.IsNullOrWhiteSpace(sessionId)
            ? null
            : SessionModelStore?.Get(sessionId);
        if (storedModelState != null)
            ApplyModelSelection(ResolveModel(storedModelState.ModelId), storedModelState.ReasoningEffort,
                storedModelState.ContextTier, storedModelState.AutoTier, writeSettings: false,
                applyToSession: false);

        // Plugins can register tools at any time, so the cache is rebuilt per session.
        _clientToolNames = null;
        var workingDirectory = ContainerLocator.Container.Resolve<IProjectExplorerService>()
            .ActiveProject?.RootFolderPath ?? paths.ProjectsDirectory;
        _sessionWorkingDirectory = workingDirectory;
        var skillDirectories = BuildSessionSkillDirectories(workingDirectory, await GetOpenProjectRootsAsync());

        if (string.IsNullOrWhiteSpace(sessionId))
        {
            var tools = CopilotSessionConfiguration.ApplyToolDeferral(toolProvider.GetTools(), toolProvider.IsFunctionAlwaysLoaded);
            var sessionConfig = new SessionConfig
            {
                Model = SelectedModel.Id,
                Provider = BuildProviderConfig(),
                ReasoningEffort = ShowReasoningEffort ? SelectedReasoningEffort : null,
                ContextTier = ResolveContextTier(),
                Streaming = true,
                // The chat UI renders sub-agents in their own block, so their deltas are needed
                // to show progress while they work.
                IncludeSubAgentStreamingEvents = true,
                SystemMessage = BuildSystemMessageConfig(),
                Tools = tools,
                AvailableTools = CopilotSessionConfiguration.BuildAvailableTools(),
                ExcludedTools = ExcludedBuiltInTools.ToList(),
                CustomAgents = BuildCustomAgents(),
                ClientName = "OneWare Studio",
                PermissionMode = RuntimePermissionMode,
                OnPermissionRequest = OnPermissionRequestAsync,
                OnUserInputRequest = OnUserInputRequestAsync,
                OnExitPlanModeRequest = OnExitPlanModeRequestAsync,
                Hooks = new SessionHooks
                {
                    OnPreToolUse = OnPreToolUseAsync,
                    OnPostToolUse = OnPostToolUseAsync
                }
            };

            CopilotSessionConfiguration.ApplyDiscovery(sessionConfig, workingDirectory, skillDirectories);
            if (_byokConfiguration == null) CopilotSessionConfiguration.ApplyFusion(sessionConfig);
            await ConfigureMcpAsync(sessionConfig, null);
            _session = await client.CreateSessionAsync(sessionConfig);
        }
        else
        {
            var gate = ConnectionOwner._sessionGate;
            await gate.WaitAsync();
            try
            {
                // A session can only be tracked once per client: an unloaded chat may still hold it.
                await ReleaseSessionHeldByOthersAsync(sessionId);

                var resumeConfig = new ResumeSessionConfig()
                {
                    Streaming = true,
                    Provider = BuildProviderConfig(),
                    ContextTier = ResolveContextTier(),
                    IncludeSubAgentStreamingEvents = true,
                    SystemMessage = BuildSystemMessageConfig(),
                    Tools = CopilotSessionConfiguration.ApplyToolDeferral(toolProvider.GetTools(), toolProvider.IsFunctionAlwaysLoaded),
                    AvailableTools = CopilotSessionConfiguration.BuildAvailableTools(),
                    ExcludedTools = ExcludedBuiltInTools.ToList(),
                    CustomAgents = BuildCustomAgents(),
                    PermissionMode = RuntimePermissionMode,
                    OnPermissionRequest = OnPermissionRequestAsync,
                    OnUserInputRequest = OnUserInputRequestAsync,
                    OnExitPlanModeRequest = OnExitPlanModeRequestAsync,
                    Hooks = new SessionHooks
                    {
                        OnPreToolUse = OnPreToolUseAsync,
                        OnPostToolUse = OnPostToolUseAsync
                    }
                };
                CopilotSessionConfiguration.ApplyDiscovery(resumeConfig, workingDirectory, skillDirectories);
                if (_byokConfiguration == null) CopilotSessionConfiguration.ApplyFusion(resumeConfig);
                await ConfigureMcpAsync(resumeConfig, sessionId);
                _session = await client.ResumeSessionAsync(sessionId, resumeConfig);
            }
            finally
            {
                gate.Release();
            }
        }

        CurrentSessionId = _session?.SessionId ?? sessionId;
        var sdkModelState = string.IsNullOrWhiteSpace(sessionId) || storedModelState != null
            ? null
            : await TryGetSdkModelStateAsync();
        if (storedModelState == null && sdkModelState != null)
            ApplyModelSelection(ResolveModel(sdkModelState.ModelId), sdkModelState.ReasoningEffort,
                sdkModelState.ContextTier, sdkModelState.AutoTier, writeSettings: false,
                applyToSession: false);
        StoreCurrentSessionModelState();

        StatusChanged?.Invoke(this, new StatusEvent(true, $"Connected"));

        if (_session == null)
        {
            EventReceived?.Invoke(this, new ChatErrorEvent("Failed to initialize Copilot session."));
            return;
        }

        _subscription = _session.On<SessionEvent>(HandleSessionEvent);
        await ApplySessionCommunicationAsync(_session);
        SyncPermissionModeWithSetting();

        if (!_toolsChangedSubscribed)
        {
            toolProvider.ToolsChanged += OnToolsChanged;
            _toolsChangedSubscribed = true;
        }

        SubscribeToProjectChanges();
        OnMcpSessionStarted(_session, workingDirectory);
        _ = StartWorkspaceSync(_session, updateSkills: false);

        if (string.IsNullOrWhiteSpace(sessionId))
        {
            // The routing preference is not part of the session config, so it has to be applied to
            // every freshly created session.
            ApplyAutoTierToSession();
        }
        else
        {
            // A resumed session keeps the model it was persisted with - the resume config cannot
            // carry one - so the picker's selection and its routing preference are re-applied.
            ApplyModelToSession();
        }
    }

    /// <summary>
    /// Converts the agents contributed by modules/plugins (e.g. a dataset agent from an FPGA AI
    /// extension) into Copilot custom agents the main agent can delegate to.
    /// </summary>
    private IList<string> BuildSessionSkillDirectories(string workingDirectory, IReadOnlyList<string> projectRoots)
    {
        return CopilotSessionConfiguration.BuildSkillDirectories(
            toolProvider.GetSkillDirectories()
                .Concat(CopilotSessionConfiguration.GetProjectSkillDirectories(projectRoots, workingDirectory)),
            settingsService.GetSettingValue<ObservableCollection<string>>(CopilotModule.CopilotSkillDirectoriesSettingKey),
            workingDirectory,
            message => ContainerLocator.Container.Resolve<ILogger>().LogWarning("{Message}", message));
    }

    private IList<CustomAgentConfig> BuildCustomAgents()
    {
        return toolProvider.GetAgents()
            .Select(agent => new CustomAgentConfig
            {
                Name = agent.Name,
                DisplayName = string.IsNullOrWhiteSpace(agent.DisplayName) ? agent.Name : agent.DisplayName,
                Description = agent.Description,
                Prompt = agent.Instructions,
                Model = string.IsNullOrWhiteSpace(agent.Model) ? null : agent.Model,
                ReasoningEffort = string.IsNullOrWhiteSpace(agent.ReasoningEffort) ? null : agent.ReasoningEffort,
                Tools = agent.Tools?.ToList(),
                Skills = agent.Skills?.ToList(),
                Infer = agent.Infer
            })
            .ToList();
    }

    private SystemMessageConfig BuildSystemMessageConfig()    {
        var overrides = new Dictionary<SystemMessageSection, SectionOverride>
        {
            // Tell the model it is embedded in OneWare Studio IDE
            [SystemMessageSection.Identity] = new SectionOverride
            {
                Action = SectionOverrideAction.Append,
                Content = "You are embedded in an IDE called OneWare Studio. " +
                          "Operate strictly within the context of the IDE, its projects, and its files. " +
                          "Do not speculate, hallucinate, or assume project structure, file contents, or state."
            },

            // Add IDE-specific context tools
            [SystemMessageSection.EnvironmentContext] = new SectionOverride
            {
                Action = SectionOverrideAction.Append,
                Content = """

                          OneWare Studio IDE context tools — use these instead of assumptions:
                          - Open file paths   → `getOpenFiles`
                          - Active project    → `getActiveProject`
                          - LSP diagnostics   → `getErrorsForFile` or `getAllErrors`
                          The file the user is working on (and any selection) arrives as a message attachment
                          when the user includes it.

                          PATH RULES: always pass ABSOLUTE paths to file tools; take paths verbatim from tool outputs.
                          Follow the repository's AGENTS.md instructions. Before working in a subdirectory,
                          use `readFile` to check for more specific AGENTS.md files along that directory's
                          path and follow their scope. OneWare file tools do not use the CLI's built-in viewer.
                          """
            },

            // File and terminal tool instructions
            [SystemMessageSection.ToolInstructions] = new SectionOverride
            {
                Action = SectionOverrideAction.Append,
                Content = """

                          OneWare Studio file & terminal tools:
                          - `readFile`           — reads from the live editor buffer when the file is open; use for ALL file reads. Image files (png, jpg, gif, webp) are returned as images you can see directly
                          - `editFile`           — opens a diff view in the IDE for review; use for ALL file writes/edits (creates missing files automatically)
                          - `runTerminalCommand` — executes in the IDE terminal panel; output is returned; use for all shell commands

                          The built-in `view`, `create`, `edit`, and `bash` tools are DISABLED. Never attempt them; always use `readFile`, `editFile`, and `runTerminalCommand`.
                          """
            },

            // IDE-specific code change rules
            [SystemMessageSection.CodeChangeRules] = new SectionOverride
            {
                Action = SectionOverrideAction.Append,
                Content = """

                          OneWare Studio rules:
                          - Always use `editFile` to write or modify files; the built-in `create`/`edit` tools are disabled.
                          - Always use `runTerminalCommand` to run shell commands; the built-in `bash` tool is disabled.
                          - Always call `readFile` before editing a file.
                          - Partial edits must use correct 1-based line ranges.
                          - All paths passed to file tools must be absolute.
                          """
            },

            // Output style
            [SystemMessageSection.Tone] = new SectionOverride
            {
                Action = SectionOverrideAction.Append,
                Content = "Be concise and action-oriented. Prefer code over prose. No emojis."
            },

            // Safety / prohibitions
            [SystemMessageSection.Safety] = new SectionOverride
            {
                Action = SectionOverrideAction.Append,
                Content = """

                          Additional prohibitions for OneWare Studio:
                          - Do not invent file contents, paths, errors, or command output.
                          - Do not describe what a terminal command would produce — always execute it.
                          """
            },
        };

        // Inject dynamic plugin prompt additions into RuntimeInstructions
        var additions = toolProvider.GetPromptAdditions().Concat(GetRuntimeInstructions()).ToList();
        if (additions.Count > 0)
        {
            overrides[SystemMessageSection.RuntimeInstructions] = new SectionOverride
            {
                Action = SectionOverrideAction.Append,
                Content = string.Join("\n\n", additions)
            };
        }

        return new SystemMessageConfig
        {
            Mode = SystemMessageMode.Customize,
            Sections = overrides
        };
    }

    public Task SendAsync(string prompt) => SendAsync(prompt, ChatSendMode.Send);

    public async Task SendAsync(string prompt, ChatSendMode mode)
    {
        if (SelectedModel == null)
        {
            EventReceived?.Invoke(this,
                new ChatErrorEvent("No Model Selected"));
            return;
        }

        await EnsureSessionAsync();

        if (_session is not { } session) return;

        if (await TryRunCommandAsync(session, prompt, mode)) return;

        await SendPromptAsync(session, prompt, prompt, mode);
    }

    /// <param name="prompt">What the model gets.</param>
    /// <param name="displayPrompt">What the user wrote, which differs from the prompt for a command.</param>
    private async Task SendPromptAsync(CopilotSession session, string prompt, string displayPrompt, ChatSendMode mode)
    {
        var agent = agentService.SelectedAgent;

        var options = new MessageOptions
        {
            Prompt = await ApplyWorkspaceContextAsync(ApplyAgentInstructions(prompt, agent)),
            AgentMode = agent?.TurnMode switch
            {
                ChatAgentTurnMode.Plan => AgentMode.Plan,
                ChatAgentTurnMode.Interactive => AgentMode.Interactive,
                _ => null
            }
        };
        ConfigureMessageOptions(options);

        // The instructions are only for the model; the timeline keeps showing what the user wrote.
        if (!string.Equals(options.Prompt, displayPrompt, StringComparison.Ordinal))
            options.DisplayPrompt = displayPrompt;

        await ApplyAgentModelAsync(agent).ConfigureAwait(false);

        var attachments = CollectAttachments() ?? new List<Attachment>();
        attachments.AddRange(TakeSessionMentions(displayPrompt));
        if (attachments.Count > 0) options.Attachments = attachments;

        var sdkMode = mode switch
        {
            ChatSendMode.Steer => "immediate",
            ChatSendMode.Queue => "enqueue",
            _ => null
        };
        if (sdkMode != null) options.Mode = sdkMode;

        // A new turn has nothing to do with the model of the previous one; without this a turn that
        // ends before any request was billed (e.g. an abort) would report a stale model.
        if (mode == ChatSendMode.Send) _lastTurnModel = null;

        await session.SendAsync(options).ConfigureAwait(false);

        Dispatcher.UIThread.Post(ClearAttachmentsAfterSend);
    }

    public async Task AbortAsync()
    {
        ReleasePendingInputRequests();
        ReleasePendingPlanRequests();
        if (CurrentSessionId is { Length: > 0 } sessionId)
            toolProvider.CancelActiveFunctions(sessionId);
        else
            toolProvider.CancelActiveFunctions();
        DropForegroundSubAgents();
        if (_session == null) return;
        await _session.AbortAsync();
    }

    public async Task<bool> RemoveMostRecentQueuedMessageAsync()
    {
        if (_session == null) return false;
        var result = await _session.Rpc.Queue.RemoveMostRecentAsync();
        return result.Removed;
    }

    public async Task<bool> ClearQueuedMessagesAsync()
    {
        if (_session == null) return false;
        await _session.Rpc.Queue.ClearAsync();
        return true;
    }

    public async Task NewChatAsync()
    {
        ReleasePendingInputRequests();
        ReleasePendingPlanRequests();
        _requestedSessionId = null;
        await InitializeSessionAsync();
    }

    public async Task<bool> LoadSessionAsync(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return false;

        _requestedSessionId = sessionId;

        // Not connected / no model yet (e.g. right after a CLI install): keep the
        // requested id and resume lazily once the session is actually created.
        if (Client == null || SelectedModel == null) return false;

        try
        {
            await ResumeSessionIfNeededAsync(sessionId);
            return string.Equals(CurrentSessionId, sessionId, StringComparison.Ordinal);
        }
        catch (Exception ex) when (IsSessionNotFound(ex))
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(
                "Copilot session {SessionId} no longer exists, starting a new session.", sessionId);

            try
            {
                _requestedSessionId = null;
                await InitializeSessionAsync();
            }
            catch (Exception initEx)
            {
                ContainerLocator.Container.Resolve<ILogger>().LogError(initEx, "Failed to start Copilot session.");
            }

            return false;
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogError(ex, "Failed to load Copilot session {SessionId}.",
                sessionId);
            return false;
        }
    }

    private static bool IsSessionNotFound(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (current.Message.Contains("Session not found", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public async ValueTask DisposeAsync()
    {
        var isSibling = !IsConnectionOwner;

        if (_toolsChangedSubscribed)
        {
            toolProvider.ToolsChanged -= OnToolsChanged;
            _toolsChangedSubscribed = false;
        }
        Interlocked.Exchange(ref _toolsRefreshCts, null)?.Cancel();
        Interlocked.Exchange(ref _sessionCommunicationSubscription, null)?.Dispose();
        Interlocked.Exchange(ref _permissionModeSubscription, null)?.Dispose();
        UnsubscribeFromProjectChanges();

        ReleasePendingInputRequests();
        ReleasePendingPlanRequests();

        if (_attachmentTrackingInitialized)
        {
            mainDockService.PropertyChanged -= OnDockServicePropertyChanged;
            if (_trackedEditor != null)
                _trackedEditor.Editor.TextArea.SelectionChanged -= OnEditorSelectionChanged;
            _trackedEditor = null;
        }

        try
        {
            await DisposeSessionAsync();
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(ex, "Failed to dispose Copilot session.");
        }

        if (isSibling)
        {
            DetachFromConnectionOwner();
            _connectionOwner = null;
            return;
        }

        await DisposeSiblingSessionsForConnectionStopAsync();

        var client = _client;
        _client = null;

        if (client == null) return;

        try
        {
            await client.StopAsync();
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(ex, "Failed to stop Copilot client.");
        }

        try
        {
            await client.DisposeAsync();
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(ex, "Failed to dispose Copilot client.");
        }
    }

    private async Task DisposeSessionAsync()
    {
        _subscription?.Dispose();
        _subscription = null;
        ResetWorkspaceState();

        if (_session != null)
        {
            UnregisterOneWareSession(_session.SessionId);
            await _session.DisposeAsync();
            _session = null;
        }

        _appliedAgentModelId = null;

        lock (_subAgents)
            _subAgents.Clear();

        CurrentSessionId = null;
        IsRemoteSession = false;
        RemoteSessionUrl = null;
        ResetUsageStats();
        ResetImageState();
    }

    private void ResetUsageStats()
    {
        _lastTurnModel = null;
        LastInputTokens = 0;
        LastOutputTokens = 0;
        LastReasoningTokens = null;
        SessionTotalRequests = 0;
        SessionTotalInputTokens = 0;
        SessionTotalOutputTokens = 0;
        ContextCurrentTokens = 0;
        ContextTokenLimit = 0;
        QuotaRemainingPercent = null;
        QuotaIsUnlimited = false;
        QuotaResetDate = null;
        HasUsageData = false;
    }

    private void HandleSessionEvent(SessionEvent evt)
    {
        // Tool events name both the sub-agent instance and the task call that spawned it, which is
        // the only authoritative pairing of the two the runtime provides.
        BindAgentInstance(evt.AgentId, evt switch
        {
            ToolExecutionStartEvent start => start.Data.ParentToolCallId,
            ToolExecutionCompleteEvent complete => complete.Data.ParentToolCallId,
            AssistantMessageEvent message => message.Data.ParentToolCallId,
            AssistantMessageDeltaEvent delta => delta.Data.ParentToolCallId,
            AssistantUsageEvent usage => usage.Data.ParentToolCallId,
            _ => null
        });

        // Sub-agent lifecycle events name their run through the tool call id and must never take part
        // in instance guessing: their AgentId belongs to the starting/ending run itself, not to the
        // block the event should be shown in.
        var agentId = evt is SubagentStartedEvent or SubagentCompletedEvent or SubagentFailedEvent
            ? null
            : ResolveSubAgentId(evt);

        if (HandleFusionEvent(evt)) return;
        agentId ??= ResolveFusionAgentId(evt);

        switch (evt)
        {
            case SessionMcpServerStatusChangedEvent x:
            {
                HandleMcpServerStatusChanged(x.Data);
                break;
            }
            case SessionMcpServersLoadedEvent:
            {
                ScheduleMcpRefresh();
                break;
            }
            case SubagentStartedEvent x:
            {
                HandleSubAgentStarted(x);
                break;
            }
            case SubagentCompletedEvent x:
            {
                CompleteSubAgent(x.Data.ToolCallId, true, null, x.Data.Cancelled == true,
                    x.Data.Duration, x.Data.TotalTokens, x.Data.TotalToolCalls);
                break;
            }
            case SubagentFailedEvent x:
            {
                CompleteSubAgent(x.Data.ToolCallId, false, x.Data.Error, false,
                    x.Data.Duration, x.Data.TotalTokens, x.Data.TotalToolCalls);
                break;
            }
            case AssistantMessageDeltaEvent x:
            {
                EventReceived?.Invoke(this, new ChatMessageDeltaEvent(x.Data.DeltaContent, x.Data.MessageId)
                {
                    AgentId = ResolveToolAgentId(x.Data.ParentToolCallId, agentId)
                });
                break;
            }
            case AssistantMessageEvent x:
            {
                EventReceived?.Invoke(this, new ChatMessageEvent(x.Data.Content, x.Data.MessageId)
                {
                    AgentId = ResolveToolAgentId(x.Data.ParentToolCallId, agentId),
                    Model = DescribeModel(x.Data.Model)
                });
                break;
            }
            case AssistantReasoningDeltaEvent x:
            {
                EventReceived?.Invoke(this,
                    new ChatReasoningDeltaEvent(x.Data.DeltaContent, x.Data.ReasoningId) { AgentId = agentId });
                break;
            }
            case AssistantReasoningEvent x:
            {
                EventReceived?.Invoke(this,
                    new ChatReasoningEvent(x.Data.Content, x.Data.ReasoningId) { AgentId = agentId });
                break;
            }
            case SessionBinaryAssetEvent x:
            {
                HandleBinaryAsset(x.Data);
                break;
            }
            case ToolExecutionCompleteEvent x:
            {
                var toolAgentId = ResolveToolAgentId(x.Data.ParentToolCallId, agentId);
                HandleToolImages(x.Data, toolAgentId);
                if (toolAgentId == null) break;

                EventReceived?.Invoke(this, new ChatToolExecutionCompleteEvent(
                    x.Data.ToolCallId,
                    x.Data.Success,
                    x.Data.Error?.Message ?? Truncate(x.Data.Result?.Content)) { AgentId = toolAgentId });
                break;
            }
            case SystemNotificationEvent x when agentId == null:
            {
                HandlePeerMessage(x);
                break;
            }
            case UserMessageEvent x when agentId == null:
            {
                // The backend injects the content of loaded skills into the user message. That
                // content is meant for the model, so report it as a skill indicator and only show
                // what the user actually wrote.
                var content = ExtractSkillContext(x.Data.Content, out var skills);

                foreach (var skill in skills)
                    EventReceived?.Invoke(this, new ChatSkillLoadedEvent(skill.Name, skill.Content));

                if (!string.IsNullOrWhiteSpace(content))
                    EventReceived?.Invoke(this, new ChatUserMessageEvent(content));
                break;
            }
            case ToolExecutionStartEvent x:
            {
                RememberSubAgentInstructions(x.Data);
                RememberToolName(x.Data.ToolCallId, x.Data.ToolName);

                var toolAgentId = ResolveToolAgentId(x.Data.ParentToolCallId, agentId);

                EventReceived?.Invoke(this,
                    new ChatToolExecutionStartEvent(x.Data.ToolName, x.Data.ToolCallId, IsClientTool(x.Data.ToolName))
                    {
                        AgentId = toolAgentId,
                        Detail = DescribeToolArguments(x.Data)
                    });
                break;
            }
            case SessionWarningEvent { Data.WarningType: "compaction_static_context_blocked" } warning
                when agentId == null:
                // Followed by a generic "No response was returned" error that doesn't say why.
                EventReceived?.Invoke(this, new ChatErrorEvent(
                    $"{warning.Data.Message} Disable connectors with many tools in Settings › AI Chat › Connectors " +
                    "or choose a model with a larger context."));
                break;
            case SessionErrorEvent error:
                if (HandleSessionError(error, agentId)) break;

                EventReceived?.Invoke(this,
                    new ChatErrorEvent(error.Data.Message) { AgentId = agentId });
                break;
            case SessionIdleEvent when agentId == null:
                DropForegroundSubAgents();
                CloseFusionPhases(null);
                EventReceived?.Invoke(this, new ChatIdleEvent { Model = _lastTurnModel });
                break;
            case AssistantUsageEvent usage:
                UpdateUsageFromAssistantEvent(usage.Data);
                break;
            case SessionUsageInfoEvent info:
                ContextCurrentTokens = info.Data.CurrentTokens;
                ContextTokenLimit = info.Data.TokenLimit;
                break;
            case SessionInfoEvent sessionInfo when sessionInfo.Data.InfoType == "remote"
                                                   && !string.IsNullOrWhiteSpace(sessionInfo.Data.Url):
                RemoteSessionUrl = sessionInfo.Data.Url;
                IsRemoteSession = true;
                break;
            case SessionModelChangeEvent modelChange when ShowAutoTier:
                SyncAutoTierFromSession(modelChange.Data.AutoTier);
                break;
            case SessionAutoTierSwitchFailedEvent failed:
                EventReceived?.Invoke(this, new ChatMessageEvent(
                    $"Auto routing preference '{DescribeAutoTier(failed.Data.RequestedAutoTier)}' could not be " +
                    $"applied ({failed.Data.Reason.Value}). Copilot keeps routing with " +
                    $"'{DescribeAutoTier(failed.Data.EffectiveAutoTier)}'."));
                SyncAutoTierFromSession(failed.Data.EffectiveAutoTier);
                break;
        }
    }

    // ── Sub-agents ────────────────────────────────────────────────────────────

    /// <summary>
    /// Running sub-agents by block id. The block id is the tool call id of the <c>task</c> call that
    /// spawned the sub-agent, because that is the only id present on every <c>subagent.*</c> event
    /// and on the tool events of the sub-agent (as <c>parentToolCallId</c>).
    /// </summary>
    private readonly Dictionary<string, SubAgentRun> _subAgents = new(StringComparer.Ordinal);

    private sealed class SubAgentRun(string id, bool isBackground)
    {
        public string Id { get; } = id;

        /// <summary>Background sub-agents keep running after the turn that spawned them ended.</summary>
        public bool IsBackground { get; } = isBackground;

        /// <summary>Runtime agent instance id, used to attribute streaming events to this run.</summary>
        public string? AgentInstanceId { get; set; }
    }

    private void HandleSubAgentStarted(SubagentStartedEvent evt)
    {
        var id = evt.Data.ToolCallId;
        if (string.IsNullOrWhiteSpace(id)) return;

        var isBackground =
            string.Equals(evt.Data.ExecutionMode, "background", StringComparison.OrdinalIgnoreCase);
        var run = new SubAgentRun(id, isBackground);
        string? parentId;

        lock (_subAgents)
        {
            // Only the spawner nests this run into another block; it is absent when the main agent
            // started it. Everything else would nest concurrently started siblings into each other.
            // The spawner is named by the id it answers to, or by the task call that created it.
            parentId = FindSubAgentByInstanceId(evt.Data.ParentId)?.Id
                       ?? (evt.Data.ParentId != null && _subAgents.ContainsKey(evt.Data.ParentId)
                           ? evt.Data.ParentId
                           : null);

            // The remaining id identifies the new run, which makes its streaming events attributable
            // right away instead of only from its first tool call on.
            if (!string.IsNullOrWhiteSpace(evt.AgentId) &&
                !string.Equals(evt.AgentId, evt.Data.ParentId, StringComparison.Ordinal) &&
                // An id another run already answers to belongs to that run, not to this one.
                FindSubAgentByInstanceId(evt.AgentId) == null)
            {
                run.AgentInstanceId = evt.AgentId;
            }

            _subAgents[id] = run;
        }

        var displayName = FirstNonEmpty(evt.Data.AgentDisplayName, evt.Data.AgentName, evt.Data.AgentType, "Agent")!;

        string? instructions;
        lock (_subAgentInstructions)
            _subAgentInstructions.Remove(id, out instructions);

        EventReceived?.Invoke(this, new ChatSubAgentStartedEvent(id, displayName)
        {
            Description = evt.Data.AgentDescription,
            Instructions = instructions,
            Model = DescribeModel(evt.Data.Model),
            IsBackground = isBackground,
            ParentSubAgentId = parentId,
            AgentId = parentId
        });
    }

    private void CompleteSubAgent(string? toolCallId, bool success, string? error, bool cancelled,
        TimeSpan? duration, long? totalTokens, long? totalToolCalls)
    {
        if (string.IsNullOrWhiteSpace(toolCallId)) return;

        lock (_subAgents)
            _subAgents.Remove(toolCallId);

        EventReceived?.Invoke(this, new ChatSubAgentCompletedEvent(toolCallId, success)
        {
            Error = error,
            Cancelled = cancelled,
            Duration = duration,
            TotalTokens = totalTokens,
            TotalToolCalls = totalToolCalls
        });
    }

    /// <summary>
    /// Learns which runtime agent instance a sub-agent run is executed by. The lifecycle events only
    /// carry the tool call id, so the pairing has to come from an event that carries both.
    /// </summary>
    private void BindAgentInstance(string? agentInstanceId, string? toolCallId)
    {
        if (string.IsNullOrWhiteSpace(agentInstanceId) || string.IsNullOrWhiteSpace(toolCallId)) return;

        lock (_subAgents)
        {
            if (!_subAgents.TryGetValue(toolCallId, out var run)) return;
            if (string.Equals(run.AgentInstanceId, agentInstanceId, StringComparison.Ordinal)) return;

            // Take the id away from a run it was only guessed for.
            var previous = FindSubAgentByInstanceId(agentInstanceId);
            if (previous != null) previous.AgentInstanceId = null;

            run.AgentInstanceId = agentInstanceId;
        }
    }

    /// <summary>
    /// Maps the runtime agent instance id of an event to the sub-agent block it belongs to.
    /// Returns null for events of the main agent.
    /// </summary>
    private string? ResolveSubAgentId(SessionEvent evt)
    {
        if (string.IsNullOrWhiteSpace(evt.AgentId)) return null;

        lock (_subAgents)
        {
            var known = FindSubAgentByInstanceId(evt.AgentId);
            if (known != null) return known.Id;

            // Only one run can be meant when exactly one is still waiting for its instance id.
            // With several unidentified runs the event is dropped instead of risking a wrong block.
            var unbound = _subAgents.Values.Where(x => x.AgentInstanceId == null).ToList();
            if (unbound.Count != 1) return null;

            unbound[0].AgentInstanceId = evt.AgentId;
            return unbound[0].Id;
        }
    }

    /// <summary>
    /// Forgets sub-agents that cannot outlive the finished turn. Without this a run that never
    /// reported completion (e.g. after an abort) would keep taking events from later sub-agents.
    /// </summary>
    private void DropForegroundSubAgents()
    {
        lock (_subAgents)
        {
            foreach (var id in _subAgents.Where(x => !x.Value.IsBackground).Select(x => x.Key).ToArray())
                _subAgents.Remove(id);
        }

        lock (_subAgentInstructions)
            _subAgentInstructions.Clear();
    }

    /// <summary>
    /// Prompts of tool calls that may spawn a sub-agent, by tool call id. <c>subagent.started</c> does
    /// not carry the prompt, so it is taken from the arguments of the spawning tool call.
    /// </summary>
    private readonly Dictionary<string, string> _subAgentInstructions = new(StringComparer.Ordinal);

    private void RememberSubAgentInstructions(ToolExecutionStartData data)
    {
        if (string.IsNullOrWhiteSpace(data.ToolCallId)) return;
        if (data.Arguments is not { ValueKind: JsonValueKind.Object } arguments) return;
        if (!arguments.TryGetProperty("prompt", out var prompt) || prompt.ValueKind != JsonValueKind.String) return;

        var text = prompt.GetString();
        if (string.IsNullOrWhiteSpace(text)) return;

        lock (_subAgentInstructions)
            _subAgentInstructions[data.ToolCallId] = text;
    }

    /// <summary>
    /// Tool events name their spawning <c>task</c> call, which is exactly the sub-agent block id.
    /// </summary>
    private string? ResolveToolAgentId(string? parentToolCallId, string? agentId)
    {
        if (!string.IsNullOrWhiteSpace(parentToolCallId))
        {
            lock (_subAgents)
            {
                if (_subAgents.ContainsKey(parentToolCallId)) return parentToolCallId;
            }
        }

        return agentId;
    }

    private SubAgentRun? FindSubAgentByInstanceId(string? agentInstanceId)
    {
        if (string.IsNullOrWhiteSpace(agentInstanceId)) return null;

        return _subAgents.Values.FirstOrDefault(x =>
            string.Equals(x.AgentInstanceId, agentInstanceId, StringComparison.Ordinal));
    }

    /// <summary>
    /// Names of the tools OneWare executes itself, cached because it is checked for every tool event
    /// and building the tool list is not free. Refreshed whenever a session is created.
    /// </summary>
    private HashSet<string>? _clientToolNames;

    private bool _toolsChangedSubscribed;
    private CancellationTokenSource? _toolsRefreshCts;

    /// <summary>
    /// Tools are captured when a session is created or resumed, so tools registered later (e.g. by a plugin)
    /// are pushed to the live session. Bursts of registrations are coalesced into one update.
    /// </summary>
    private void OnToolsChanged(object? sender, EventArgs e)
    {
        _clientToolNames = null;
        if (_session == null) return;

        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _toolsRefreshCts, cts)?.Cancel();
        _ = RefreshSessionToolsAsync(cts.Token);
    }

    private async Task RefreshSessionToolsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);

            // Session creation reads the current tools itself, so it must not interleave with an update.
            await _initGate.WaitAsync(cancellationToken);
            try
            {
                var session = _session;
                if (session == null) return;

                _clientToolNames = null;
                var tools = CopilotSessionConfiguration.ApplyToolDeferral(toolProvider.GetTools(), toolProvider.IsFunctionAlwaysLoaded);
                await session.SetToolsAsync(tools, cancellationToken);
            }
            finally
            {
                _initGate.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Superseded by a newer update, or the session was closed meanwhile.
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>()
                .LogWarning(ex, "Failed to update the tools of the Copilot session.");
        }
    }

    private bool IsClientTool(string? toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName)) return false;

        var names = _clientToolNames ??= toolProvider.GetTools()
            .Select(x => x.Name)
            .ToHashSet(StringComparer.Ordinal);

        return names.Contains(toolName);
    }

    /// <summary>
    /// Compact, human readable summary of what a tool was called with, used as the first line of a
    /// sub-agent tool entry.
    /// </summary>
    private static string? DescribeToolArguments(ToolExecutionStartData data)
    {
        if (data.ShellToolInfo?.DisplayCommand is { Length: > 0 } command)
            return Truncate(command, 400);

        if (data.Arguments is not { ValueKind: JsonValueKind.Object } arguments) return null;

        var parts = new List<string>();
        foreach (var property in arguments.EnumerateObject())
        {
            var value = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => property.Value.ToString(),
                _ => null
            };

            if (string.IsNullOrWhiteSpace(value)) continue;

            parts.Add($"{property.Name}: {Truncate(value, 200)}");
            if (parts.Count == 3) break;
        }

        return parts.Count == 0 ? null : string.Join('\n', parts);
    }

    private static string? Truncate(string? text, int maxLength = 4000)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLength) return text;

        return text[..maxLength] + "…";
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        return values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
    }

    /// <summary>
    /// Mirrors the tier the runtime actually committed back into the picker, without triggering
    /// another switch request.
    /// </summary>
    private void SyncAutoTierFromSession(AutoTier? tier)
    {
        var label = DescribeAutoTier(tier);
        if (!IsAutoTierOffered(label) || label == SelectedAutoTier) return;

        Dispatcher.UIThread.Post(() =>
        {
            _suppressAutoTierApply = true;
            try
            {
                SelectedAutoTier = label;
            }
            finally
            {
                _suppressAutoTierApply = false;
            }
        });
    }

    /// <summary>
    /// Removes the <c>&lt;skill-context&gt;</c> blocks the backend injects into a user message when a
    /// skill is loaded, and returns the skills that were found.
    /// </summary>
    private static string ExtractSkillContext(string content, out IReadOnlyList<(string Name, string Content)> skills)
    {
        skills = [];
        if (string.IsNullOrEmpty(content) || !content.Contains("<skill-context", StringComparison.Ordinal))
            return content;

        var found = new List<(string Name, string Content)>();

        var stripped = SkillContextRegex.Replace(content, match =>
        {
            var name = match.Groups["name"].Value;
            found.Add((string.IsNullOrWhiteSpace(name) ? "Skill" : name,
                match.Groups["content"].Value.Trim()));
            return string.Empty;
        });

        skills = found;
        return stripped.Trim();
    }

    /// <summary>
    /// Model of the most recent request of the main agent. With auto routing the answering model is
    /// only known from the usage report, so it is remembered for the end of the turn.
    /// </summary>
    private string? _lastTurnModel;

    private void UpdateUsageFromAssistantEvent(AssistantUsageData data)
    {
        // Requests of sub-agents name the task call they belong to and must not be mistaken for the
        // model of the main conversation.
        if (string.IsNullOrWhiteSpace(data.ParentToolCallId))
            _lastTurnModel = DescribeModel(data.Model);

        LastInputTokens = data.InputTokens ?? 0;
        LastOutputTokens = data.OutputTokens ?? 0;
        LastReasoningTokens = data.ReasoningTokens is > 0 ? data.ReasoningTokens : null;
        SessionTotalRequests++;
        SessionTotalInputTokens += data.InputTokens ?? 0;
        SessionTotalOutputTokens += data.OutputTokens ?? 0;

        HasUsageData = true;
    }

    // ── Remote session ────────────────────────────────────────────────────────

    public async Task<bool> EnableRemoteSessionAsync()
    {
        if (_session == null) return false;
        try
        {
            var result = await _session.Rpc.Remote.EnableAsync();
            RemoteSessionUrl = result.Url;
            IsRemoteSession = !string.IsNullOrWhiteSpace(result.Url);
            if (IsRemoteSession)
                EventReceived?.Invoke(this, new ChatMessageEvent(DescribeRemoteSession(result.Url!)));
            else
                EventReceived?.Invoke(this, new ChatErrorEvent("Copilot did not return a remote session URL."));

            return IsRemoteSession;
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(ex, "Failed to enable remote session.");
            EventReceived?.Invoke(this, new ChatErrorEvent("Failed to enable remote session."));
            return false;
        }
    }

    public async Task<bool> DisableRemoteSessionAsync()
    {
        if (_session == null) return false;
        try
        {
            await _session.Rpc.Remote.DisableAsync();
            IsRemoteSession = false;
            RemoteSessionUrl = null;
            EventReceived?.Invoke(this, new ChatMessageEvent("Remote session disabled."));
            return true;
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(ex, "Failed to disable remote session.");
            EventReceived?.Invoke(this, new ChatErrorEvent("Failed to disable remote session."));
            return false;
        }
    }

    // ── Chat agents ("Agent", "Plan", "Ask" and custom agents) ────────────

    /// <summary>
    /// Model the session currently runs on, which is the model an agent pinned while such an agent is
    /// selected, and the user's model otherwise.
    /// </summary>
    private string? _appliedAgentModelId;

    /// <summary>
    /// Applies the model an agent pinned for the upcoming turn. The user's model selection stays
    /// untouched, so deselecting the agent restores it with the next message.
    /// </summary>
    private async Task ApplyAgentModelAsync(ChatAgentDefinition? agent)
    {
        var session = _session;
        var userModel = SelectedModel;
        if (session == null || userModel == null) return;

        var pinned = string.IsNullOrWhiteSpace(agent?.Model)
            ? null
            : ModelSnapshot.FirstOrDefault(x => string.Equals(x.Id, agent!.Model, StringComparison.OrdinalIgnoreCase))
              ?? ModelSnapshot.FirstOrDefault(x =>
                  string.Equals(x.Name, agent!.Model, StringComparison.OrdinalIgnoreCase));

        var target = pinned ?? userModel;

        // Nothing to do while the session already runs the right model: it is set up with the user's
        // model, and only this method ever changes it for an agent.
        if (_appliedAgentModelId == null && pinned == null) return;
        if (string.Equals(_appliedAgentModelId, target.Id, StringComparison.Ordinal)) return;

        var effort = pinned != null && !string.IsNullOrWhiteSpace(agent!.ReasoningEffort)
            ? agent.ReasoningEffort
            : ShowReasoningEffort
                ? SelectedReasoningEffort
                : null;

        try
        {
            await session.SetModelAsync(target.Id, new SetModelOptions { ReasoningEffort = effort });
            _appliedAgentModelId = pinned == null ? null : target.Id;
        }
        catch (Exception ex)
        {
            ContainerLocator.Container.Resolve<ILogger>()
                .LogError(ex, "Failed to apply the model {Model} of the selected chat agent.", target.Id);
        }
    }

    /// <summary>
    /// Prefixes the prompt with the instructions of the selected agent, so they apply to this turn
    /// regardless of how long ago the agent was selected.
    /// </summary>
    private static string ApplyAgentInstructions(string prompt, ChatAgentDefinition? agent)
    {
        if (agent?.Instructions is not { Length: > 0 } instructions) return prompt;

        return $"""
                <chat-mode name="{agent.DisplayName}">
                {instructions.Trim()}
                </chat-mode>

                {prompt}
                """;
    }

    /// <summary>
    /// Returns why the selected agent must not call the given tool, or <see langword="null"/> if it
    /// may. Read-only agents cannot run OneWare functions that change anything; MCP tools are decided
    /// in <see cref="OnPermissionRequestAsync"/>, where the runtime reports whether they are read-only.
    /// </summary>
    private string? GetAgentToolDenyReason(string toolName)
    {
        var agent = agentService.SelectedAgent;
        if (agent == null) return null;

        if (CopilotSessionConfiguration.IsSessionCommunicationTool(toolName))
            return GetSessionCommunicationDenyReason(toolName, agent);

        var isOneWareTool = toolProvider.IsFunctionReadOnly(toolName);
        if (isOneWareTool == null &&
            !CopilotSessionConfiguration.IsExternalTool(toolName, IsClientTool(toolName))) return null;

        if (agent.Tools != null && !agent.Tools.Contains(toolName, StringComparer.OrdinalIgnoreCase))
            return $"The {agent.DisplayName} agent is not allowed to use '{toolName}'.";

        if (agent.IsReadOnly && isOneWareTool == false)
            return $"'{toolName}' changes the workspace, which is not allowed in {agent.DisplayName} mode. " +
                   "Report what you would change instead, or ask the user to switch to Agent mode.";

        return null;
    }

    /// <summary>
    /// The model finished planning and asks to start implementing. The user decides: either the plan
    /// is carried out — which also leaves the read-only agent, because that agent, not the model,
    /// controls what the chat may do — or planning continues.
    /// </summary>
    private Task<ExitPlanModeResult> OnExitPlanModeRequestAsync(ExitPlanModeRequest request,
        ExitPlanModeInvocation invocation)
    {
        var agent = agentService.SelectedAgent;
        if (agent is not { IsReadOnly: true }) return Task.FromResult(new ExitPlanModeResult { Approved = true });

        var pending = new PendingPlanRequest();

        lock (_pendingPlanRequests)
            _pendingPlanRequests.Add(pending);

        var startCommand = new RelayCommand<Control?>(_ =>
        {
            // The choice only counts if it is still the one the runtime is waiting for; an aborted
            // turn must not pull the user out of the planning agent.
            if (!CompletePlanRequest(pending, new ExitPlanModeResult
                {
                    Approved = true,
                    // The action decides the approval posture of what follows, so it must match what
                    // OneWare is configured for — never what the model recommended.
                    SelectedAction = IsAutopilot ? "autopilot" : "interactive"
                })) return;

            // Without leaving the read-only agent every edit of the implementation would be denied.
            agentService.SelectAgent(BuiltInChatAgents.Agent);
        });

        var updateCommand = new RelayCommand<Control?>(_ => CompletePlanRequest(pending,
            new ExitPlanModeResult
            {
                Approved = false,
                Feedback = "The user wants to refine the plan first. Stay in planning, ask what should " +
                           "change, and do not implement anything yet."
            }));

        pending.Event = new ChatPlanReadyEvent(request.Summary, request.PlanContent, startCommand, updateCommand);
        EventReceived?.Invoke(this, pending.Event);

        return pending.Source.Task;
    }

    private bool CompletePlanRequest(PendingPlanRequest pending, ExitPlanModeResult result)
    {
        lock (_pendingPlanRequests)
            _pendingPlanRequests.Remove(pending);

        return pending.Source.TrySetResult(result);
    }

    /// <summary>
    /// Answers plan decisions nobody can make any more (the turn was aborted or the session is gone)
    /// by keeping the chat in planning, so the runtime is never left waiting, and withdraws the offer
    /// from the chat so a late click cannot change the chat agent for nothing.
    /// </summary>
    private void ReleasePendingPlanRequests()
    {
        List<PendingPlanRequest> pending;
        lock (_pendingPlanRequests)
        {
            pending = new List<PendingPlanRequest>(_pendingPlanRequests);
            _pendingPlanRequests.Clear();
        }

        foreach (var request in pending)
        {
            request.Source.TrySetResult(new ExitPlanModeResult { Approved = false });
            request.Event?.Expire();
        }
    }

    /// <summary>A plan decision the runtime is waiting for, together with the block that offers it.</summary>
    private sealed class PendingPlanRequest
    {
        public TaskCompletionSource<ExitPlanModeResult> Source { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ChatPlanReadyEvent? Event { get; set; }
    }

    // ── OnPreToolUse — returns "ask" to escalate to OnPermissionRequest ────────

    private Task<PreToolUseHookOutput?> OnPreToolUseAsync(PreToolUseHookInput input, HookInvocation invocation)
    {
        // The selected agent restricts which tools may run, no matter how permissions are configured.
        var denyReason = GetAgentToolDenyReason(input.ToolName);
        if (denyReason == null &&
            input.ToolName == CopilotSessionConfiguration.SendSessionMessageToolName &&
            IsSessionCommunicationOneWareOnly)
            denyReason = GetSessionMessageTargetDenyReason(input.ToolArgs, IsOneWareSession);
        if (denyReason != null)
            return Task.FromResult<PreToolUseHookOutput?>(new PreToolUseHookOutput
            {
                PermissionDecision = "deny",
                PermissionDecisionReason = denyReason
            });

        var isExternal = CopilotSessionConfiguration.IsExternalTool(input.ToolName, IsClientTool(input.ToolName));

        // Read-only agents only run MCP tools the server declares read-only, which the permission
        // request reports, so they must reach it even when approvals are bypassed.
        if (isExternal && agentService.SelectedAgent is { IsReadOnly: true })
            return Task.FromResult<PreToolUseHookOutput?>(null);

        // Bypass Approval / Autopilot: auto-approve all permission requests without prompting
        if (IsApprovalBypassed)
            return Task.FromResult<PreToolUseHookOutput?>(new PreToolUseHookOutput { PermissionDecision = "allow" });

        // MCP tools must retain the runtime's permission checks rather than inheriting the
        // automatic approval of OneWare tools without a confirmation check.
        if (isExternal)
            return Task.FromResult<PreToolUseHookOutput?>(null);

        var check = toolProvider.GetConfirmationCheck(input.ToolName);
        if (check == null)
            return Task.FromResult<PreToolUseHookOutput?>(new PreToolUseHookOutput { PermissionDecision = "allow" });

        // The user allowed this tool (or these terminal commands) in this chat.
        if (GetToolApprovalScope(input.ToolName, input.ToolArgs) is { } scope &&
            IsApprovedInChat(input.SessionId, scope.Keys))
            return Task.FromResult<PreToolUseHookOutput?>(new PreToolUseHookOutput { PermissionDecision = "allow" });

        // ToolArgs can arrive as a JSON object or as a JSON-encoded string containing an object
        var rawDict = new Dictionary<string, object?>();
        var toolArgs = input.ToolArgs;
        if (toolArgs is { ValueKind: JsonValueKind.String } strEl)
        {
            var jsonStr = strEl.GetString();
            if (!string.IsNullOrWhiteSpace(jsonStr))
                toolArgs = JsonDocument.Parse(jsonStr).RootElement;
        }
        if (toolArgs is { ValueKind: JsonValueKind.Object } objEl)
            foreach (var prop in objEl.EnumerateObject())
                rawDict[prop.Name] = prop.Value;

        var reason = check(new AIFunctionArguments(rawDict));

        return reason == null
            ? Task.FromResult<PreToolUseHookOutput?>(new PreToolUseHookOutput { PermissionDecision = "allow" })
            : Task.FromResult<PreToolUseHookOutput?>(new PreToolUseHookOutput { PermissionDecision = "ask", PermissionDecisionReason = reason });
    }

    // OnPermissionRequest — single place for all permission dialogs

    private Task<PermissionDecision> OnPermissionRequestAsync(
        PermissionRequest request,
        PermissionInvocation invocation)
    {
        if (request is PermissionRequestMcp { ReadOnly: not true } mcpRequest &&
            agentService.SelectedAgent is { IsReadOnly: true } agent)
            return Task.FromResult(PermissionDecision.Reject(
                $"'{mcpRequest.ToolName}' of MCP server '{mcpRequest.ServerName}' may change data, which is not " +
                $"allowed in {agent.DisplayName} mode. Only tools the server declares read-only can be used; " +
                "ask the user to switch to Agent mode."));

        // Bypass Approval / Autopilot: auto-approve all permission requests
        if (IsApprovalBypassed)
            return Task.FromResult(PermissionDecision.ApproveOnce());

        if (request is PermissionRequestCustomTool)
            return Task.FromResult(PermissionDecision.ApproveOnce());

        var sessionId = invocation.SessionId;
        var scope = GetApprovalScope(request);

        // Already allowed in this chat — don't prompt again.
        if (scope != null && IsApprovedInChat(sessionId, scope.Keys))
            return Task.FromResult(PermissionDecision.ApproveOnce());

        // Assisted: the runtime's judge found the request covered by what the user asked for.
        var assessment = IsAssistedApproval ? invocation.AssistedApprovalAssessment : null;
        if (IsApprovedByJudge(request, assessment))
            return Task.FromResult(PermissionDecision.ApproveOnce());

        var message = BuildPermissionMessage(request);
        if (DescribeAssessment(assessment) is { } judgeNote)
            message += $"\n\n{judgeNote}";

        var responseSource = new TaskCompletionSource<PermissionDecision>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var allowCommand =
            new RelayCommand<Control?>(_ => responseSource.TrySetResult(PermissionDecision.ApproveOnce()));
        var denyCommand =
            new RelayCommand<Control?>(_ => responseSource.TrySetResult(PermissionDecision.Reject("Denied by User")));
        // Approvals are tracked here (not by the CLI) so they can be narrower than the whole tool.
        var allowForSessionCmd = scope == null
            ? null
            : new RelayCommand<Control?>(_ =>
            {
                ApproveInChat(sessionId, scope.Keys);
                responseSource.TrySetResult(PermissionDecision.ApproveOnce());
            });

        EventReceived?.Invoke(this, new ChatPermissionRequestEvent(
            message, "Allow", "Deny", allowCommand, denyCommand, scope?.Label, allowForSessionCmd));

        return responseSource.Task;
    }

    private ToolApprovalScope? GetToolApprovalScope(string toolName, JsonElement? arguments) =>
        CopilotToolApproval.ForTool(toolName, toolProvider.GetFriendlyName(toolName), arguments);

    private ToolApprovalScope? GetApprovalScope(PermissionRequest request) => request switch
    {
        PermissionRequestHook hook => GetToolApprovalScope(hook.ToolName, hook.ToolArgs),
        PermissionRequestShell => new ToolApprovalScope(["shell"], "Allow shell commands in this chat"),
        PermissionRequestWrite => new ToolApprovalScope(["write"], "Allow file edits in this chat"),
        PermissionRequestRead => new ToolApprovalScope(["read"], "Allow file reads in this chat"),
        PermissionRequestUrl => new ToolApprovalScope(["url"], "Allow opening URLs in this chat"),
        PermissionRequestMcp mcp => new ToolApprovalScope([$"mcp:{mcp.ServerName}/{mcp.ToolName}"],
            $"Allow {mcp.ToolName} in this chat"),
        PermissionRequestMemory => new ToolApprovalScope(["memory"], "Allow memory updates in this chat"),
        _ => new ToolApprovalScope([request.Kind ?? "unknown"], "Allow in this chat")
    };

    private bool IsApprovedInChat(string? sessionId, IReadOnlyList<string> keys)
    {
        sessionId ??= CurrentSessionId;
        if (sessionId == null) return false;

        var approvals = ConnectionOwner._sessionApprovals;
        lock (approvals)
            return approvals.TryGetValue(sessionId, out var approved) && keys.All(approved.Contains);
    }

    private void ApproveInChat(string? sessionId, IReadOnlyList<string> keys)
    {
        sessionId ??= CurrentSessionId;
        if (sessionId == null) return;

        var approvals = ConnectionOwner._sessionApprovals;
        lock (approvals)
        {
            if (!approvals.TryGetValue(sessionId, out var approved))
                approvals[sessionId] = approved = new HashSet<string>(StringComparer.Ordinal);
            approved.UnionWith(keys);
        }
    }

    private static string BuildPermissionMessage(PermissionRequest request) => request switch
    {
        PermissionRequestHook { HookMessage: { Length: > 0 } msg } => msg,
        PermissionRequestHook hook => $"**Copilot wants to run `{hook.ToolName}`.**",
        PermissionRequestShell shell => BuildShellMessage(shell),
        PermissionRequestWrite write => $"**Copilot wants to edit a file.**\n\n`{write.FileName}`",
        PermissionRequestRead read => $"**Copilot wants to read a file.**\n\n`{read.Path}`",
        PermissionRequestUrl url => $"**Copilot wants to open a URL.**\n\n`{url.Url}`",
        PermissionRequestMcp mcp =>
            $"**Copilot wants to invoke an MCP tool.**\n\nServer: `{mcp.ServerName}`, Tool: `{mcp.ToolName}`",
        PermissionRequestMemory mem => $"**Copilot wants to update its memory.**\n\nSubject: `{mem.Subject}`",
        _ => $"**Copilot wants to use a tool.**\n\nKind: `{request.Kind ?? "unknown"}`"
    };

    private static string BuildShellMessage(PermissionRequestShell shell)
    {
        var msg = $"**Copilot wants to execute a command in the terminal.**\n\n```\n{shell.FullCommandText}\n```";
        if (!string.IsNullOrWhiteSpace(shell.Warning))
            msg += $"\n\n⚠️ {shell.Warning}";
        return msg;
    }

    private Task<UserInputResponse> OnUserInputRequestAsync(
        UserInputRequest request,
        UserInputInvocation invocation)
    {
        var choices = request.Choices?.ToList() ?? new List<string>();
        var allowFreeform = request.AllowFreeform ?? true;
        if (choices.Count == 0) allowFreeform = true;

        // Autopilot: the user is not available, let the agent decide what is best.
        if (IsAutopilot)
            return Task.FromResult(new UserInputResponse
            {
                Answer = "The user is not available. Decide what is best and continue.",
                WasFreeform = true
            });

        var responseSource = new TaskCompletionSource<UserInputResponse>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_pendingInputRequests)
            _pendingInputRequests.Add(responseSource);

        var submitCommand = new RelayCommand<string?>(answer =>
        {
            var text = answer ?? string.Empty;
            var response = new UserInputResponse
            {
                Answer = text,
                WasFreeform = !choices.Contains(text)
            };

            if (responseSource.TrySetResult(response))
                lock (_pendingInputRequests)
                    _pendingInputRequests.Remove(responseSource);
        });

        EventReceived?.Invoke(this, new ChatUserInputRequestEvent(
            request.Question, choices, allowFreeform, submitCommand));

        return responseSource.Task;
    }

    /// <summary>
    /// Releases any unanswered user-input requests with an empty answer so the agent callback can
    /// complete instead of hanging (e.g. on abort, new chat, or dispose).
    /// </summary>
    private void ReleasePendingInputRequests()
    {
        List<TaskCompletionSource<UserInputResponse>> pending;
        lock (_pendingInputRequests)
        {
            pending = new List<TaskCompletionSource<UserInputResponse>>(_pendingInputRequests);
            _pendingInputRequests.Clear();
        }

        foreach (var source in pending)
            source.TrySetResult(new UserInputResponse { Answer = string.Empty, WasFreeform = true });
    }

    private async Task<bool> RunCopilotLoginAsync(string cliPath, IDeviceCodeLoginPrompt prompt,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(cliPath, "login")
        {
            WorkingDirectory = paths.ProjectsDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = new Process();
        process.StartInfo = startInfo;
        process.EnableRaisingEvents = true;

        try
        {
            if (!process.Start())
            {
                prompt.Status = "Failed to start Copilot CLI.";
                return false;
            }
        }
        catch (Exception ex)
        {
            prompt.Status = $"Failed to start Copilot CLI: {ex.Message}";
            return false;
        }

        prompt.Status = "Starting sign in...";

        var stdoutTask = ReadLoginStreamAsync(process.StandardOutput, prompt, cancellationToken);
        var stderrTask = ReadLoginStreamAsync(process.StandardError, prompt, cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            TryKillProcess(process);
            prompt.Status = "Login cancelled.";
            return false;
        }

        await Task.WhenAll(stdoutTask, stderrTask);

        if (process.ExitCode != 0)
        {
            prompt.Status = $"Copilot CLI exited with code {process.ExitCode}.";
            return false;
        }

        return true;
    }

    private async Task ReadLoginStreamAsync(StreamReader reader, IDeviceCodeLoginPrompt prompt,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync();
            if (line == null) break;
            ApplyLoginOutputLine(prompt, line);
        }
    }

    /// <summary>
    ///     Translates the login output of the Copilot CLI into dialog state. The CLI picks the flow itself:
    ///     on a desktop it opens the browser and captures the result on a loopback callback (no code to type),
    ///     remote/headless environments fall back to the device code flow.
    /// </summary>
    private void ApplyLoginOutputLine(IDeviceCodeLoginPrompt prompt, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;

        var urlMatch = DeviceLoginUrlRegex.Match(line);
        if (urlMatch.Success && string.IsNullOrWhiteSpace(prompt.VerificationUrl))
        {
            prompt.VerificationUrl = urlMatch.Value;
        }

        var codeMatch = DeviceLoginCodeRegex.Match(line);
        if (codeMatch.Success && string.IsNullOrWhiteSpace(prompt.UserCode))
        {
            prompt.UserCode = codeMatch.Groups[1].Value.ToUpperInvariant();
        }

        if (line.Contains("Opening your browser", StringComparison.OrdinalIgnoreCase))
        {
            prompt.Status = "Opening your browser...";
        }
        else if (line.Contains("Waiting for authorization", StringComparison.OrdinalIgnoreCase))
        {
            prompt.Status = string.IsNullOrWhiteSpace(prompt.UserCode)
                ? "Waiting for the authorization in your browser..."
                : "Waiting for authorization...";
        }
        else if (line.Contains("To authenticate", StringComparison.OrdinalIgnoreCase))
        {
            prompt.Status = "Enter the code in your browser.";
        }
        else if (line.Contains("doesn't open automatically", StringComparison.OrdinalIgnoreCase))
        {
            prompt.Status = "If the browser did not open, use the link below.";
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(true);
        }
        catch
        {
        }
    }
}