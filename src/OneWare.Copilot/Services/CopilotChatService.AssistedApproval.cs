using System.Reactive.Linq;
using GitHub.Copilot;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Services;

namespace OneWare.Copilot.Services;

/// <summary>
/// Assisted approval: the runtime asks a model whether each permission request is covered by what the user asked
/// for. Requests it judges acceptable are approved without a prompt; every other request is shown as usual,
/// with the judge's reasoning. The judge only advises, the decision stays with this service.
/// </summary>
public abstract partial class CopilotChatServiceBase
{
    private IDisposable? _permissionModeSubscription;

    private bool IsAssistedApproval => SelectedApprovalMode == ApprovalModeAssisted;

    /// <summary>
    /// The runtime's permission mode for the selected approval mode. Bypass and Autopilot approve in this
    /// service, so the runtime stays in manual mode for them and keeps raising the requests.
    /// </summary>
    private PermissionMode RuntimePermissionMode =>
        IsAssistedApproval ? PermissionMode.Assisted : PermissionMode.Manual;

    /// <summary>Keeps the runtime's permission mode of the open session in step with the approval mode.</summary>
    private void SyncPermissionModeWithSetting()
    {
        _permissionModeSubscription ??= settingsService
            .GetSettingObservable<string>(CopilotModule.CopilotApprovalModeSettingKey)
            .Skip(1)
            .Subscribe(_ignored =>
            {
                if (_session is { } current) _ = SetRuntimePermissionModeAsync(current);
            });
    }

    private async Task SetRuntimePermissionModeAsync(CopilotSession session)
    {
        try
        {
            await session.Rpc.Permissions.SetModeAsync(RuntimePermissionMode);
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(e,
                "Could not set the permission mode of Copilot session {SessionId}.", session.SessionId);
        }
    }

    /// <summary>
    /// Whether the assisted judge approved <paramref name="request"/>. A request that managed policy reserves
    /// for a human is never approved here.
    /// </summary>
    internal static bool IsApprovedByJudge(PermissionRequest request, AssistedApprovalAssessment? assessment) =>
        request.ManagedApprovalRequired != true &&
        assessment is AssistedApprovalAssessmentCompleted { } completed &&
        completed.Recommendation == AssistedApprovalCompletedRecommendation.Approve;

    /// <summary>Explains in the permission prompt why the judge left the decision to the user.</summary>
    internal static string? DescribeAssessment(AssistedApprovalAssessment? assessment) => assessment switch
    {
        AssistedApprovalAssessmentCompleted { Rationale: { Length: > 0 } rationale } =>
            $"Assisted approval asks you to decide: {rationale}",
        AssistedApprovalAssessmentCompleted => "Assisted approval asks you to decide.",
        AssistedApprovalAssessmentExcluded excluded =>
            $"Assisted approval never decides this kind of request ({excluded.Reason}).",
        AssistedApprovalAssessmentFailed failed =>
            $"Assisted approval could not check this request ({failed.Reason}).",
        _ => null
    };
}
