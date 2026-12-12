using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;

internal static class FaceAccessAttemptCoordinatorTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Face access attempts isolate owner device and prevent duplicate sessions", IsolatesAttempts),
        ("Face access attempts retain no kiosk image after terminal state", ClearsTerminalAttempt),
        ("Face access attempt commits only once and then retains its result", CommitsOnce),
        ("Face access attempt accepts 30 seconds but rejects longer budgets", AcceptsThirtySecondBudget),
        ("Spec013 signed admission binds owner device photo and budget", SignedAdmission),
        ("Spec013 signed crossed callbacks cannot alter or confirm another attempt", SignedCrossedCallbacks),
        ("Spec013 signed attempts expire without extending deadline or retention", SignedDeadlineAndRetention),
        ("Spec013 signed concurrent requests permit one commit and retain response", SignedConcurrentCommit),
        ("Spec013 signed timeout distinguishes precommit from uncertain commit", SignedCommitUncertainty),
        ("Spec013 signed precommit failure remains cached without commit", SignedPrecommitTerminal),
        ("Spec013 signed unknown stays terminal through retention", SignedUnknownRetention)
    ];

    private static void IsolatesAttempts()
    {
        var now = new DateTimeOffset(2026, 10, 13, 16, 30, 0, TimeSpan.Zero);
        var coordinator = new FaceAccessAttemptCoordinator(() => now);
        var id = Guid.NewGuid().ToString();
        Check(coordinator.Start(new FaceAccessAttemptStart(id, "owner-a", "a1b2c3d4e5f60708", 10_000)) is not null, "Attempt was not created.");
        Check(!coordinator.TryAttachSession(id, "owner-b", "a1b2c3d4e5f60708", "session-b"), "Foreign owner attached a session.");
        Check(coordinator.TryAttachSession(id, "owner-a", "a1b2c3d4e5f60708", "session-a"), "Owner could not attach a session.");
        Check(!coordinator.TryAttachSession(id, "owner-a", "a1b2c3d4e5f60708", "session-a2"), "Duplicate session replaced the first session.");
        Check(coordinator.GetForOwner(id, "owner-b", "a1b2c3d4e5f60708") is null, "Foreign owner read an attempt.");
    }

    private static void ClearsTerminalAttempt()
    {
        var coordinator = new FaceAccessAttemptCoordinator();
        var id = Guid.NewGuid().ToString();
        Check(coordinator.Start(new FaceAccessAttemptStart(id, "owner", "a1b2c3d4e5f60708", 1)) is not null, "Attempt was not created.");
        Check(coordinator.TrySetTerminal(id, "owner", "a1b2c3d4e5f60708", "CANCELLED"), "Terminal state was not set.");
        Check(!coordinator.TrySetTerminal(id, "owner", "a1b2c3d4e5f60708", "REGISTERED"), "Terminal attempt revived.");
    }

    private static void CommitsOnce()
    {
        var coordinator = new FaceAccessAttemptCoordinator();
        var id = Guid.NewGuid().ToString();
        Check(coordinator.Start(new FaceAccessAttemptStart(id, "owner", "a1b2c3d4e5f60708", 1_000)) is not null, "Attempt was not created.");
        Check(coordinator.TryBeginCommit(id, "owner", "a1b2c3d4e5f60708"), "Commit was not acquired.");
        Check(!coordinator.TryBeginCommit(id, "owner", "a1b2c3d4e5f60708"), "A concurrent commit was accepted.");
        var result = new FaceAccessResponse(id, "REGISTERED", AttendanceId: 9);
        Check(coordinator.TrySetTerminal(id, "owner", "a1b2c3d4e5f60708", "REGISTERED", result), "Commit did not become terminal.");
        Check(coordinator.GetForOwner(id, "owner", "a1b2c3d4e5f60708")?.Result?.AttendanceId == 9, "Terminal result was not retained.");
    }

    private static void AcceptsThirtySecondBudget()
    {
        var coordinator = new FaceAccessAttemptCoordinator();
        Check(coordinator.Start(new FaceAccessAttemptStart(Guid.NewGuid().ToString(), "owner", "a1b2c3d4e5f60708", 30_000)) is not null,
            "30-second budget was rejected.");
        Check(coordinator.Start(new FaceAccessAttemptStart(Guid.NewGuid().ToString(), "owner", "a1b2c3d4e5f60708", 30_001)) is null,
            "Budget exceeding 30 seconds was accepted.");
    }

    private static SignedFaceAccessAttempt Signed(string id, int budget = 1000) =>
        new(id, "synthetic-owner", "a1b2c3d4e5f60708", new string('a', 64), budget);

    private static void SignedAdmission()
    {
        var clock = TimeSpan.Zero;
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => clock);
        var request = Signed(Guid.NewGuid().ToString());
        Check(coordinator.AdmitSigned(request with { RemainingBudgetMs = 0 }).Outcome == "INVALID", "Zero budget accepted.");
        Check(coordinator.AdmitSigned(request with { RemainingBudgetMs = 30001 }).Outcome == "INVALID", "Excess budget accepted.");
        Check(coordinator.AdmitSigned(request with { AndroidId = null! }).Outcome == "INVALID", "Missing device accepted.");
        Check(coordinator.AdmitSigned(request with { ImageSha256 = "invalid" }).Outcome == "INVALID", "Invalid hash accepted.");
        Check(coordinator.AdmitSigned(request with { AttemptId = request.AttemptId.ToUpperInvariant() }).Outcome == "INVALID", "Noncanonical UUID accepted.");
        Check(coordinator.AdmitSigned(request).Outcome == "NEW", "Valid attempt rejected.");
        Check(coordinator.AdmitSigned(request with { Owner = "other" }).Outcome == "CONFLICT", "Crossed owner accepted.");
        Check(coordinator.AdmitSigned(request with { AndroidId = "1234567890abcdef" }).Outcome == "CONFLICT", "Crossed device accepted.");
        Check(coordinator.AdmitSigned(request with { ImageSha256 = new string('b', 64) }).Outcome == "CONFLICT", "Crossed hash accepted.");
        Check(coordinator.AdmitSigned(request with { AndroidId = request.AndroidId.ToUpperInvariant(), RemainingBudgetMs = 30000 }).Outcome == "EXISTING", "Matching retry rejected.");
        Check(coordinator.AdmitSigned(Signed(Guid.NewGuid().ToString(), 30000)).Outcome == "NEW", "Maximum budget rejected.");
    }

    private static void SignedCrossedCallbacks()
    {
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => TimeSpan.Zero);
        var request = Signed(Guid.NewGuid().ToString());
        Check(coordinator.AdmitSigned(request).Outcome == "NEW", "Valid admission failed.");
        var crossed = new[]
        {
            request with { Owner = "other-owner" },
            request with { AndroidId = "1234567890abcdef" },
            request with { ImageSha256 = new string('b', 64) }
        };
        foreach (var wrong in crossed)
        {
            Check(!coordinator.TryBeginSignedCommit(wrong), "Crossed callback began commit.");
            Check(!coordinator.TrySetSignedTerminal(wrong, new FaceAccessResponse(request.AttemptId, "FAILED")), "Crossed callback changed terminal state.");
        }
        Check(coordinator.AdmitSigned(request).Attempt?.State == "PROCESSING", "Crossed callback changed original state.");
        Check(coordinator.TryBeginSignedCommit(request), "Original could not begin commit.");
        Check(!coordinator.TrySetSignedTerminal(request, new FaceAccessResponse(Guid.NewGuid().ToString(), "REGISTERED", AttendanceId: 7, DeviceId: request.AndroidId)), "Different attempt confirmed.");
        Check(!coordinator.TrySetSignedTerminal(request, new FaceAccessResponse(request.AttemptId, "REGISTERED", AttendanceId: 7, DeviceId: "1234567890abcdef")), "Different device confirmed.");
        foreach (var wrong in crossed)
            Check(!coordinator.TrySetSignedTerminal(wrong, new FaceAccessResponse(request.AttemptId, "REGISTERED", AttendanceId: 7, DeviceId: wrong.AndroidId)), "Crossed callback confirmed a commit.");
        var confirmed = new FaceAccessResponse(request.AttemptId, "REGISTERED", AttendanceId: 7, DeviceId: request.AndroidId);
        Check(coordinator.TrySetSignedTerminal(request, confirmed), "Correct confirmation failed.");
        foreach (var wrong in crossed)
        {
            Check(coordinator.AdmitSigned(wrong).Outcome == "CONFLICT", "Crossed terminal read accepted.");
            Check(!coordinator.TrySetSignedTerminal(wrong, new FaceAccessResponse(request.AttemptId, "FAILED")), "Crossed terminal write accepted.");
        }
        Check(coordinator.AdmitSigned(request).Attempt?.Result == confirmed, "Confirmed result was modified.");
    }

    private static void SignedDeadlineAndRetention()
    {
        var clock = TimeSpan.Zero;
        var wall = DateTimeOffset.UnixEpoch;
        using var coordinator = new FaceAccessAttemptCoordinator(() => wall, () => clock);
        var request = Signed(Guid.NewGuid().ToString(), 1000);
        var initial = coordinator.AdmitSigned(request).Attempt!;
        clock = TimeSpan.FromMilliseconds(800);
        wall = wall.AddDays(-1); // Wall-clock corrections must not renew the budget.
        var retry = coordinator.AdmitSigned(request with { RemainingBudgetMs = 30000 }).Attempt!;
        Check(retry.RemainingBudgetMs == 200 && retry.DeadlineUtc == initial.DeadlineUtc && retry.RetainUntilUtc == initial.RetainUntilUtc, "Retry renewed a deadline or retention.");
        clock = TimeSpan.FromMilliseconds(1000);
        Check(coordinator.AdmitSigned(request).Attempt?.State == "EXPIRED", "Expired processing did not become terminal.");
        Check(!coordinator.TryBeginSignedCommit(request), "Commit began after deadline.");
        clock = TimeSpan.FromMinutes(5) - TimeSpan.FromMilliseconds(1);
        Check(coordinator.AdmitSigned(request).Attempt?.State == "EXPIRED", "Terminal was not retained for five minutes.");
        clock = TimeSpan.FromMinutes(5);
        Check(coordinator.AdmitSigned(request).Outcome == "NEW", "Expired retention was renewed by retry.");
        var longer = Signed(Guid.NewGuid().ToString(), 10000);
        coordinator.AdmitSigned(longer);
        clock += TimeSpan.FromSeconds(4);
        Check(coordinator.TryBeginSignedCommit(longer), "A valid attempt over three seconds was rejected.");
    }

    private static void SignedConcurrentCommit()
    {
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => TimeSpan.Zero);
        var request = Signed(Guid.NewGuid().ToString());
        var outcomes = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 64, _ => outcomes.Add(coordinator.AdmitSigned(request).Outcome));
        Check(outcomes.Count(x => x == "NEW") == 1 && outcomes.Count(x => x == "EXISTING") == 63, "Concurrent admission was not unique.");
        var commits = 0;
        Parallel.For(0, 64, _ => { if (coordinator.TryBeginSignedCommit(request)) Interlocked.Increment(ref commits); });
        Check(commits == 1, "Multiple commit transitions were accepted.");
        Check(!coordinator.TrySetSignedTerminal(request, new FaceAccessResponse(request.AttemptId, "REGISTERED")), "Unconfirmed registration accepted.");
        var result = new FaceAccessResponse(request.AttemptId, "REGISTERED", AttendanceId: 42, DeviceId: request.AndroidId);
        Check(coordinator.TrySetSignedTerminal(request, result), "Confirmed registration rejected.");
        var retry = coordinator.AdmitSigned(request).Attempt!;
        Check(retry.State == "REGISTERED" && retry.Result == result, "Terminal response not cached.");
        Check(!coordinator.TryBeginSignedCommit(request), "Terminal attempt committed again.");
    }

    private static void SignedCommitUncertainty()
    {
        var clock = TimeSpan.Zero;
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => clock);
        var request = Signed(Guid.NewGuid().ToString());
        coordinator.AdmitSigned(request);
        Check(coordinator.TryBeginSignedCommit(request), "Commit did not start.");
        clock = TimeSpan.FromSeconds(1);
        Check(coordinator.AdmitSigned(request).Attempt?.State == "COMMIT_UNKNOWN", "Timed-out commit was not uncertain.");
        Check(!coordinator.TrySetSignedTerminal(request, new FaceAccessResponse(request.AttemptId, "REGISTERED", AttendanceId: 1, DeviceId: request.AndroidId)), "Late result changed uncertain terminal.");
        var second = Signed(Guid.NewGuid().ToString());
        coordinator.AdmitSigned(second);
        Check(coordinator.TryBeginSignedCommit(second), "Second commit did not start.");
        Check(coordinator.TrySetSignedTerminal(second, new FaceAccessResponse(second.AttemptId, "FAILED")), "Failure was not recorded.");
        Check(coordinator.AdmitSigned(second).Attempt?.State == "COMMIT_UNKNOWN", "Failure after commit was not uncertain.");
    }

    private static void SignedPrecommitTerminal()
    {
        var clock = TimeSpan.Zero;
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => clock);
        var request = Signed(Guid.NewGuid().ToString(), 1000);
        var first = coordinator.AdmitSigned(request).Attempt!;
        var failed = new FaceAccessResponse(request.AttemptId, "FAILED", "SYNTHETIC_PRECOMMIT");
        Check(coordinator.TrySetSignedTerminal(request, failed), "Precommit failure was not accepted.");
        clock = TimeSpan.FromMilliseconds(800);
        var replay = coordinator.AdmitSigned(request with { RemainingBudgetMs = 30000 }).Attempt!;
        Check(replay.State == "FAILED" && replay.Result == failed &&
            replay.DeadlineUtc == first.DeadlineUtc && replay.RetainUntilUtc == first.RetainUntilUtc,
            "Retry changed the cached precommit result or timing.");
        Check(!coordinator.TryBeginSignedCommit(request), "Terminal precommit failure reached commit.");
        Check(!coordinator.TrySetSignedTerminal(request, new FaceAccessResponse(request.AttemptId, "REGISTERED", AttendanceId: 7, DeviceId: request.AndroidId)),
            "Terminal precommit failure became a false success.");
    }

    private static void SignedUnknownRetention()
    {
        var clock = TimeSpan.Zero;
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => clock);
        var request = Signed(Guid.NewGuid().ToString(), 1000);
        coordinator.AdmitSigned(request);
        Check(coordinator.TryBeginSignedCommit(request), "Commit was not admitted.");
        Check(coordinator.TrySetSignedTerminal(request, new FaceAccessResponse(request.AttemptId, "FAILED")), "Synthetic postcommit failure was not handled.");
        clock = TimeSpan.FromMinutes(5) - TimeSpan.FromMilliseconds(1);
        var cached = coordinator.AdmitSigned(request with { RemainingBudgetMs = 30000 }).Attempt!;
        Check(cached.State == "COMMIT_UNKNOWN" && !coordinator.TryBeginSignedCommit(request),
            "Uncertain terminal was not retained without another commit.");
        clock = TimeSpan.FromMinutes(5);
        Check(coordinator.AdmitSigned(request).Outcome == "NEW", "Retention never expired.");
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
