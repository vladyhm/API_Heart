using System.Collections.Concurrent;
using System.Diagnostics;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;

public sealed record FaceAccessAttemptStart(
    string AttemptId,
    string Owner,
    string AndroidId,
    int RemainingBudgetMs);

public sealed record FaceAccessAttemptSnapshot(
    string AttemptId,
    string AndroidId,
    string State,
    string? SessionId,
    DateTimeOffset ExpiresAtUtc,
    FaceAccessResponse? Result = null);

// These values must already have passed JWT, device signature and nonce validation.
public sealed record SignedFaceAccessAttempt(string AttemptId, string Owner, string AndroidId, string ImageSha256, int RemainingBudgetMs);
public sealed record SignedFaceAccessSnapshot(string AttemptId, string State, DateTimeOffset DeadlineUtc,
    DateTimeOffset RetainUntilUtc, int RemainingBudgetMs, FaceAccessResponse? Result);
public sealed record SignedFaceAccessAdmission(string Outcome, SignedFaceAccessSnapshot? Attempt = null);

/**
 * TEST uses one API instance. This store never shares attempts between owners,
 * retains no biometric image bytes; Azure owns the temporary session image.
 */
public sealed class FaceAccessAttemptCoordinator : IDisposable
{
    public const int MaxBudgetMs = 30_000;
    private static readonly TimeSpan Retention = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<string, Attempt> _attempts = new(StringComparer.Ordinal);
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<TimeSpan> _monotonicNow;
    private readonly object _signedGate = new();
    private readonly Dictionary<string, SignedAttempt> _signedAttempts = new(StringComparer.Ordinal);
    private readonly TimeProvider _timerProvider;
    private ITimer? _signedCleanupTimer;
    private bool _disposed;

    public FaceAccessAttemptCoordinator(Func<DateTimeOffset>? utcNow = null, Func<TimeSpan>? monotonicNow = null, TimeProvider? timerProvider = null)
    {
        _timerProvider = timerProvider ?? TimeProvider.System;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _monotonicNow = monotonicNow ?? (() => Stopwatch.GetElapsedTime(0, Stopwatch.GetTimestamp()));
    }

    // Admission is called only after a fresh signature and nonce have been verified by the caller.
    public SignedFaceAccessAdmission AdmitSigned(SignedFaceAccessAttempt start)
    {
        if (start is null || !Guid.TryParseExact(start.AttemptId, "D", out var id) ||
            !string.Equals(id.ToString("D"), start.AttemptId, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(start.Owner) || !IsAndroidId(start.AndroidId) ||
            start.ImageSha256 is not { Length: 64 } || !start.ImageSha256.All(char.IsAsciiHexDigit) ||
            start.RemainingBudgetMs is < 1 or > MaxBudgetMs)
            return new("INVALID");

        lock (_signedGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var now = _monotonicNow();
            SweepSigned(now);
            if (_signedAttempts.TryGetValue(start.AttemptId, out var existing))
            {
                if (!existing.Matches(start)) return new("CONFLICT");
                return new("EXISTING", existing.Snapshot(now));
            }
            var attempt = new SignedAttempt(start, now, _utcNow());
            _signedAttempts.Add(start.AttemptId, attempt);
            ScheduleSignedCleanup(now);
            return new("NEW", attempt.Snapshot(now));
        }
    }

    public bool TryBeginSignedCommit(SignedFaceAccessAttempt identity)
    {
        lock (_signedGate)
        {
            var now = _monotonicNow();
            if (!FindSigned(identity, now, out var attempt)) return false;
            attempt.Refresh(now);
            if (attempt.State != "PROCESSING") return false;
            attempt.State = "COMMITTING";
            return true;
        }
    }

    public bool TrySetSignedTerminal(SignedFaceAccessAttempt identity, FaceAccessResponse result)
    {
        if (identity is null || result is null) return false;
        lock (_signedGate)
        {
            var now = _monotonicNow();
            if (!FindSigned(identity, now, out var attempt)) return false;
            attempt.Refresh(now);
            if (attempt.State is not ("PROCESSING" or "COMMITTING") || result.AttemptId != identity.AttemptId)
                return false;
            if (result.Status is not ("REGISTERED" or "NOT_IDENTIFIED" or "COOLDOWN" or "FAILED" or "EXPIRED" or "COMMIT_UNKNOWN"))
                return false;
            if (result.Status == "REGISTERED" && (attempt.State != "COMMITTING" || result.AttendanceId is null or <= 0 ||
                !string.Equals(result.DeviceId, identity.AndroidId, StringComparison.OrdinalIgnoreCase))) return false;
            if (attempt.State == "PROCESSING" && result.Status == "COMMIT_UNKNOWN") return false;
            // A failure after entering commit cannot claim that no registration occurred.
            if (attempt.State == "COMMITTING" && result.Status is not ("REGISTERED" or "COOLDOWN" or "COMMIT_UNKNOWN"))
                result = new FaceAccessResponse(identity.AttemptId, "COMMIT_UNKNOWN", "COMMIT_UNKNOWN");
            attempt.State = result.Status;
            attempt.Result = result;
            return true;
        }
    }

    private bool FindSigned(SignedFaceAccessAttempt identity, TimeSpan now, out SignedAttempt attempt)
    {
        SweepSigned(now);
        if (identity is not null && _signedAttempts.TryGetValue(identity.AttemptId, out var found) && found.Matches(identity))
        {
            attempt = found;
            return true;
        }
        attempt = null!;
        return false;
    }

    private void SweepSigned(TimeSpan now)
    {
        foreach (var id in _signedAttempts.Where(pair => pair.Value.RetainUntil <= now).Select(pair => pair.Key).ToArray())
            _signedAttempts.Remove(id);
    }

    // Un único temporizador, dirigido al vencimiento más próximo, sin renovar retención.
    private void ScheduleSignedCleanup(TimeSpan now)
    {
        if (_signedAttempts.Count == 0)
        {
            _signedCleanupTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }
        var due = _signedAttempts.Values.Min(x => x.RetainUntil) - now;
        if (due < TimeSpan.Zero) due = TimeSpan.Zero;
        _signedCleanupTimer ??= _timerProvider.CreateTimer(_ => CleanupSignedOnTimer(), null,
            Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _signedCleanupTimer.Change(due, Timeout.InfiniteTimeSpan);
    }

    private void CleanupSignedOnTimer()
    {
        lock (_signedGate)
        {
            if (_disposed) return;
            var now = _monotonicNow();
            SweepSigned(now);
            ScheduleSignedCleanup(now);
        }
    }

    public void Dispose()
    {
        lock (_signedGate)
        {
            if (_disposed) return;
            _disposed = true;
            _signedCleanupTimer?.Dispose();
            _signedCleanupTimer = null;
            _signedAttempts.Clear();
        }
    }

    private sealed class SignedAttempt
    {
        private readonly SignedFaceAccessAttempt _identity;
        private readonly TimeSpan _deadline;
        public TimeSpan RetainUntil { get; }
        private readonly DateTimeOffset _deadlineUtc;
        private readonly DateTimeOffset _retainUntilUtc;
        public string State { get; set; } = "PROCESSING";
        public FaceAccessResponse? Result { get; set; }

        public SignedAttempt(SignedFaceAccessAttempt identity, TimeSpan now, DateTimeOffset utcNow)
        {
            _identity = identity;
            _deadline = now.Add(TimeSpan.FromMilliseconds(identity.RemainingBudgetMs));
            RetainUntil = now.Add(Retention);
            _deadlineUtc = utcNow.AddMilliseconds(identity.RemainingBudgetMs);
            _retainUntilUtc = utcNow.Add(Retention);
        }

        public bool Matches(SignedFaceAccessAttempt other) =>
            string.Equals(_identity.Owner, other.Owner, StringComparison.Ordinal) &&
            string.Equals(_identity.AndroidId, other.AndroidId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_identity.ImageSha256, other.ImageSha256, StringComparison.OrdinalIgnoreCase);

        public void Refresh(TimeSpan now)
        {
            if (now < _deadline || State is not ("PROCESSING" or "COMMITTING")) return;
            State = State == "COMMITTING" ? "COMMIT_UNKNOWN" : "EXPIRED";
            Result = new FaceAccessResponse(_identity.AttemptId, State, State);
        }

        public SignedFaceAccessSnapshot Snapshot(TimeSpan now)
        {
            Refresh(now);
            var remaining = Math.Max(0, (int)Math.Ceiling((_deadline - now).TotalMilliseconds));
            return new(_identity.AttemptId, State, _deadlineUtc, _retainUntilUtc, remaining, Result);
        }
    }

    public FaceAccessAttemptSnapshot? Start(FaceAccessAttemptStart start)
    {
        SweepExpired();
        if (!Guid.TryParse(start.AttemptId, out _) || string.IsNullOrWhiteSpace(start.Owner) ||
            !IsAndroidId(start.AndroidId) ||
            start.RemainingBudgetMs is < 1 or > MaxBudgetMs)
            return null;

        var now = _utcNow();
        var attempt = new Attempt(start, now, now.Add(Retention));
        if (!_attempts.TryAdd(start.AttemptId, attempt)) return null;
        return attempt.Snapshot();
    }

    public bool TryAttachSession(string attemptId, string owner, string androidId, string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return false;
        return WithActiveOwner(attemptId, owner, androidId, attempt =>
        {
            if (attempt.State != "PROCESSING" || attempt.SessionId is not null) return false;
            attempt.SessionId = sessionId;
            return true;
        });
    }

    public bool TryBeginCommit(string attemptId, string owner, string androidId)
    {
        return WithActiveOwner(attemptId, owner, androidId, attempt =>
        {
            if (attempt.State != "PROCESSING") return false;
            attempt.State = "COMMITTING";
            return true;
        });
    }

    public bool TrySetTerminal(string attemptId, string owner, string androidId, string state, FaceAccessResponse? result = null)
    {
        if (state is not ("REGISTERED" or "COOLDOWN" or "NOT_IDENTIFIED" or "LIVENESS_REJECTED" or "INCONCLUSIVE" or "FAILED" or "EXPIRED" or "CANCELLED" or "COMMIT_UNKNOWN"))
            return false;
        return WithActiveOwner(attemptId, owner, androidId, attempt =>
        {
            if (attempt.IsTerminal) return false;
            attempt.State = state;
            attempt.Result = result ?? new FaceAccessResponse(attempt.AttemptId, state);
            return true;
        });
    }

    public FaceAccessAttemptSnapshot? GetForOwner(string attemptId, string owner, string androidId)
    {
        SweepExpired();
        if (!_attempts.TryGetValue(attemptId, out var attempt)) return null;
        lock (attempt.Gate)
        {
            return attempt.IsOwnedBy(owner, androidId) ? attempt.Snapshot() : null;
        }
    }

    private bool WithActiveOwner(string attemptId, string owner, string androidId, Func<Attempt, bool> change)
    {
        SweepExpired();
        if (!_attempts.TryGetValue(attemptId, out var attempt)) return false;
        lock (attempt.Gate)
        {
            if (!attempt.IsOwnedBy(owner, androidId) || attempt.ExpiresAtUtc <= _utcNow()) return false;
            return change(attempt);
        }
    }

    private void SweepExpired()
    {
        var now = _utcNow();
        foreach (var pair in _attempts.Where(pair => pair.Value.ExpiresAtUtc <= now))
        {
            if (_attempts.TryRemove(pair.Key, out var removed))
            {
                lock (removed.Gate) { removed.State = removed.IsTerminal ? removed.State : "EXPIRED"; }
            }
        }
    }

    private static bool IsAndroidId(string? value) => value is { Length: 16 } && value.All(char.IsAsciiHexDigit);

    private sealed class Attempt
    {
        public readonly object Gate = new();
        private readonly string _owner;
        private readonly string _androidId;
        public string AttemptId { get; }
        public string State { get; set; } = "PROCESSING";
        public string? SessionId { get; set; }
        public FaceAccessResponse? Result { get; set; }
        public DateTimeOffset ExpiresAtUtc { get; }
        public bool IsTerminal => State is not ("PROCESSING" or "COMMITTING");

        public Attempt(FaceAccessAttemptStart start, DateTimeOffset _, DateTimeOffset expiresAtUtc)
        {
            AttemptId = start.AttemptId;
            _owner = start.Owner;
            _androidId = start.AndroidId.ToLowerInvariant();
            ExpiresAtUtc = expiresAtUtc;
        }

        public bool IsOwnedBy(string owner, string androidId) =>
            string.Equals(_owner, owner, StringComparison.Ordinal) &&
            string.Equals(_androidId, androidId, StringComparison.OrdinalIgnoreCase);
        public FaceAccessAttemptSnapshot Snapshot() => new(AttemptId, _androidId, State, SessionId, ExpiresAtUtc, Result);
    }
}
