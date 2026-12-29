namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-30 (rule 48: "a second Final Submit of the same application is ignored"): the name of the lock (ISqlExecutor.LockAsync) that
/// every Final Submit of a unit's level takes, on the web and in the apps, before it reads where the case stands. Two presses at the same
/// moment both passed that check: a second mail, and the chosen agency allotted twice.
/// </summary>
public static class FinalSubmitGate
{
    public static string Name(string? zedId, string? level) => $"final-submit:{zedId?.Trim()}:{level?.Trim()}".ToUpperInvariant();

    /// <summary>The answer to a second Final Submit of the same NC reply.</summary>
    public static string NcAnswered(int round) => $"Your reply to non-conformance {round} is already submitted.";
}
