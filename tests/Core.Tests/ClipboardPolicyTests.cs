using DeskDot.Core.Security;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class ClipboardPolicyTests
{
    private static readonly string[] s_blocklist = ["keepass", "bitwarden", "1password"];

    [Fact]
    public void Evaluate_RespectsExclusionFormatAndHistoryFlag()
    {
        Assert.Equal(
            ClipboardFilterDecision.SkipExcludedMarker,
            ClipboardPolicyEvaluator.Evaluate(
                new ClipboardCaptureMetadata(HasExcludeFromMonitorProcessing: true, CanIncludeInClipboardHistory: true, SourceProcessName: "notepad"),
                s_blocklist));

        Assert.Equal(
            ClipboardFilterDecision.SkipHistoryDisabled,
            ClipboardPolicyEvaluator.Evaluate(
                new ClipboardCaptureMetadata(HasExcludeFromMonitorProcessing: false, CanIncludeInClipboardHistory: false, SourceProcessName: "notepad"),
                s_blocklist));
    }

    [Theory]
    [InlineData("Bitwarden")]
    [InlineData("KeePass.exe")]
    [InlineData(@"C:\Program Files\1Password\1Password.exe")]
    public void Evaluate_BlocklistedPasswordManagers_AreSkipped(string sourceProcess)
    {
        ClipboardFilterDecision decision = ClipboardPolicyEvaluator.Evaluate(
            new ClipboardCaptureMetadata(HasExcludeFromMonitorProcessing: false, CanIncludeInClipboardHistory: true, SourceProcessName: sourceProcess),
            s_blocklist);

        Assert.Equal(ClipboardFilterDecision.SkipBlocklistedProcess, decision);
    }

    [Fact]
    public void Evaluate_NormalApplicationWithoutExclusion_IsAllowed()
    {
        ClipboardFilterDecision decision = ClipboardPolicyEvaluator.Evaluate(
            new ClipboardCaptureMetadata(HasExcludeFromMonitorProcessing: false, CanIncludeInClipboardHistory: null, SourceProcessName: "Code"),
            s_blocklist);

        Assert.Equal(ClipboardFilterDecision.Allow, decision);
    }
}
