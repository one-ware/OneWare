#pragma warning disable GHCP001 // Assisted approval is experimental in the SDK.
using GitHub.Copilot;
using OneWare.Copilot.Services;
using Xunit;

namespace OneWare.Copilot.UnitTests;

public sealed class CopilotAssistedApprovalTests
{
    private static PermissionRequestUrl Request(bool? managed = null) => new()
    {
        Url = "https://example.com",
        Intention = "Read docs",
        ManagedApprovalRequired = managed
    };

    private static AssistedApprovalAssessmentCompleted Verdict(AssistedApprovalCompletedRecommendation recommendation,
        string? rationale = null) => new() { Recommendation = recommendation, Rationale = rationale };

    [Fact]
    public void ApprovesWhenJudgeApproves()
    {
        Assert.True(CopilotChatServiceBase.IsApprovedByJudge(Request(),
            Verdict(AssistedApprovalCompletedRecommendation.Approve)));
    }

    [Fact]
    public void NeverApprovesWhatManagedPolicyReservesForAHuman()
    {
        Assert.False(CopilotChatServiceBase.IsApprovedByJudge(Request(managed: true),
            Verdict(AssistedApprovalCompletedRecommendation.Approve)));
    }

    [Fact]
    public void PromptsForEveryOtherAssessment()
    {
        Assert.False(CopilotChatServiceBase.IsApprovedByJudge(Request(),
            Verdict(AssistedApprovalCompletedRecommendation.RequireApproval)));
        Assert.False(CopilotChatServiceBase.IsApprovedByJudge(Request(),
            new AssistedApprovalAssessmentFailed { Reason = "timeout" }));
        Assert.False(CopilotChatServiceBase.IsApprovedByJudge(Request(),
            new AssistedApprovalAssessmentExcluded { Reason = "sandbox-bypass" }));
        // Not in assisted mode, or an older runtime.
        Assert.False(CopilotChatServiceBase.IsApprovedByJudge(Request(), null));
    }

    [Fact]
    public void DescribeAssessment_ExplainsWhyTheUserDecides()
    {
        Assert.Equal("Assisted approval asks you to decide: Deletes files outside the request.",
            CopilotChatServiceBase.DescribeAssessment(Verdict(AssistedApprovalCompletedRecommendation.RequireApproval,
                "Deletes files outside the request.")));
        Assert.Contains("timeout", CopilotChatServiceBase.DescribeAssessment(
            new AssistedApprovalAssessmentFailed { Reason = "timeout" }));
        Assert.Contains("sandbox-bypass", CopilotChatServiceBase.DescribeAssessment(
            new AssistedApprovalAssessmentExcluded { Reason = "sandbox-bypass" }));
        Assert.Null(CopilotChatServiceBase.DescribeAssessment(null));
    }
}
