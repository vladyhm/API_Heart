using System.Collections;
using System.Reflection;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;

internal static class FaceAccessRetentionTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Spec013 retention timer removes entries without further requests", RemovesWithoutRequests),
        ("Spec013 retention timer protects later attempts and late callbacks", PreservesLaterAndLateCallbacks),
        ("Spec013 retention timer serializes cleanup with concurrent admission", ConcurrentCleanup),
        ("Spec013 retention timer is disposed and clears entries", DisposesTimer)
    ];

    private static SignedFaceAccessAttempt Request() => new(Guid.NewGuid().ToString(), "synthetic-owner", "a1b2c3d4e5f60708", new string('a', 64), 30_000);
    private static int StoredCount(FaceAccessAttemptCoordinator coordinator)
    {
        // Observa únicamente el número de entradas sin activar AdmitSigned/SweepSigned.
        var type = typeof(FaceAccessAttemptCoordinator);
        var gate = type.GetField("_signedGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
        lock (gate) return ((IDictionary)type.GetField("_signedAttempts", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!).Count;
    }
    private static void RemovesWithoutRequests()
    {
        var clock = new ManualClock();
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => clock.Now, clock);
        var request = Request();
        Check(coordinator.AdmitSigned(request).Outcome == "NEW", "Admission failed.");
        Check(coordinator.TryBeginSignedCommit(request), "Commit did not start.");
        var result = new FaceAccessResponse(request.AttemptId, "REGISTERED", AttendanceId: 1, DeviceId: request.AndroidId);
        Check(coordinator.TrySetSignedTerminal(request, result), "Confirmation failed.");
        clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromMilliseconds(1));
        Check(StoredCount(coordinator) == 1, "Record removed before retention expired.");
        Check(coordinator.AdmitSigned(request with { RemainingBudgetMs = 30_000 }).Attempt?.Result == result, "Terminal retry changed before expiry.");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Check(StoredCount(coordinator) == 0, "Timer did not remove retained record without a new request.");
    }
    private static void PreservesLaterAndLateCallbacks()
    {
        var clock = new ManualClock();
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => clock.Now, clock);
        var first = Request(); var second = Request();
        coordinator.AdmitSigned(first);
        Check(coordinator.TryBeginSignedCommit(first), "Commit did not start.");
        clock.Advance(TimeSpan.FromMinutes(2));
        coordinator.AdmitSigned(second);
        clock.Advance(TimeSpan.FromMinutes(3));
        Check(StoredCount(coordinator) == 1, "Timer removed a newer attempt or retained the expired one.");
        Check(!coordinator.TrySetSignedTerminal(first, new FaceAccessResponse(first.AttemptId, "REGISTERED", AttendanceId: 1, DeviceId: first.AndroidId)), "Late callback confirmed removed entry.");
        Check(coordinator.AdmitSigned(second).Outcome == "EXISTING", "Newer entry was lost.");
        clock.Advance(TimeSpan.FromMinutes(2));
        Check(StoredCount(coordinator) == 0, "Second deadline was not scheduled.");
    }
    private static void ConcurrentCleanup()
    {
        var clock = new ManualClock();
        using var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => clock.Now, clock);
        var first = Request(); var later = Request();
        coordinator.AdmitSigned(first);
        clock.Advance(TimeSpan.FromMinutes(4));
        coordinator.AdmitSigned(later);
        Parallel.Invoke(
            () => clock.Advance(TimeSpan.FromMinutes(1)),
            () => Parallel.For(0, 100, _ => { Check(coordinator.AdmitSigned(later).Outcome == "EXISTING", "Later attempt not isolated."); }),
            () => Parallel.For(0, 100, _ => { Check(!coordinator.TryBeginSignedCommit(later with { Owner = "other" }), "Crossed owner committed."); })
        );
        Check(StoredCount(coordinator) == 1 && coordinator.AdmitSigned(later).Outcome == "EXISTING", "Cleanup raced with active admission.");
        clock.Advance(TimeSpan.FromMinutes(4));
        Check(StoredCount(coordinator) == 0, "Later entry not removed autonomously.");
    }
    private static void DisposesTimer()
    {
        var clock = new ManualClock();
        var coordinator = new FaceAccessAttemptCoordinator(() => DateTimeOffset.UnixEpoch, () => clock.Now, clock);
        coordinator.AdmitSigned(Request());
        coordinator.Dispose(); coordinator.Dispose();
        Check(StoredCount(coordinator) == 0 && clock.Disposed, "Dispose left entries or timer active.");
        clock.Advance(TimeSpan.FromMinutes(6));
        try { coordinator.AdmitSigned(Request()); throw new Exception("Disposed coordinator accepted work."); }
        catch (ObjectDisposedException) { }
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    // Reloj y timer virtuales deterministas; el callback se invoca fuera del lock del reloj.
    private sealed class ManualClock : TimeProvider
    {
        private readonly object gate = new();
        private TimeSpan now;
        private ManualTimer? timer;
        public TimeSpan Now { get { lock (gate) return now; } }
        public bool Disposed { get { lock (gate) return timer?.disposed ?? false; } }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (gate)
            {
                if (timer != null) throw new Exception("More than one cleanup timer created.");
                timer = new ManualTimer(this, callback, state);
                timer.Change(dueTime, period);
                return timer;
            }
        }
        public void Advance(TimeSpan amount)
        {
            if (amount < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(amount));
            lock (gate) now += amount;
            while (true)
            {
                TimerCallback? callback; object? state;
                lock (gate)
                {
                    if (timer == null || timer.disposed || timer.due is null || timer.due > now) return;
                    callback = timer.callback; state = timer.state; timer.due = null;
                }
                callback(state);
            }
        }
        private sealed class ManualTimer(ManualClock clock, TimerCallback timerCallback, object? timerState) : ITimer
        {
            public readonly TimerCallback callback = timerCallback;
            public readonly object? state = timerState;
            public TimeSpan? due;
            public bool disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock.gate)
                {
                    if (disposed) return false;
                    if (period != Timeout.InfiniteTimeSpan) throw new Exception("Expected one-shot timer.");
                    due = dueTime == Timeout.InfiniteTimeSpan ? null : clock.now + dueTime;
                    return true;
                }
            }
            public void Dispose() { lock (clock.gate) { disposed = true; due = null; } }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
