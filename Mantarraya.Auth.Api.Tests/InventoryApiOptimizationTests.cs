using System.Diagnostics;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.HinebaCatalog;
using Mantarraya.Auth.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

internal static class InventoryApiOptimizationTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Inventory API container validation shares success only within one instance", () => ContainerValidationIsScoped().GetAwaiter().GetResult()),
        ("Inventory API container validation retries failures and cancellation", () => ContainerValidationRetries().GetAwaiter().GetResult()),
        ("Inventory API cancelled waiter does not invalidate another validation", () => CancelledWaiterIsIsolated().GetAwaiter().GetResult()),
        ("Inventory API timing correlates stages and is emitted once", TimingIsCorrelated),
        ("Inventory API logging failure preserves result exception and cancellation", () => TimingPreservesOutcome().GetAwaiter().GetResult()),
        ("Inventory API no-photo save preserves scope lease and two phases", () => NoPhotoSave().GetAwaiter().GetResult()),
        ("Inventory API denied reservation cannot confirm", () => DeniedReservation().GetAwaiter().GetResult()),
        ("Inventory API replay and busy reservation cannot duplicate writes", () => ReplayAndBusy().GetAwaiter().GetResult()),
        ("Inventory API ambiguous confirmation does not fail or clean reservation", () => UnknownConfirmation().GetAwaiter().GetResult()),
        ("Inventory API SQL authorization and lease failures retain HTTP status", SqlErrorsRemainStable)
    ];

    private static async Task ContainerValidationIsScoped()
    {
        var gate = new InventoryContainerValidationGate();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        async Task Validate(CancellationToken token)
        {
            Interlocked.Increment(ref count);
            started.SetResult();
            await release.Task.WaitAsync(token);
        }

        var owner = gate.EnsureAsync(Validate, CancellationToken.None);
        await started.Task;
        var waiters = Enumerable.Range(0, 8).Select(_ => gate.EnsureAsync(Validate, CancellationToken.None)).ToArray();
        release.SetResult();
        await Task.WhenAll(waiters.Append(owner));
        await gate.EnsureAsync(_ => throw new Exception("Successful validation was repeated."), CancellationToken.None);
        Check(count == 1, "Concurrent requests repeated container validation.");
        await new InventoryContainerValidationGate().EnsureAsync(_ => { count++; return Task.CompletedTask; }, CancellationToken.None);
        Check(count == 2, "A new service instance must validate again.");
    }

    private static async Task ContainerValidationRetries()
    {
        var gate = new InventoryContainerValidationGate();
        var expected = new IOException("Storage unavailable.");
        var failure = await Throws<IOException>(() => gate.EnsureAsync(_ => Task.FromException(expected), CancellationToken.None));
        Check(ReferenceEquals(failure, expected), "Validation failure changed.");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Throws<OperationCanceledException>(() => gate.EnsureAsync(_ => Task.CompletedTask, cancelled.Token));
        await Throws<OperationCanceledException>(() => gate.EnsureAsync(_ => Task.FromCanceled(cancelled.Token), CancellationToken.None));
        var calls = 0;
        await gate.EnsureAsync(_ => { calls++; return Task.CompletedTask; }, CancellationToken.None);
        Check(calls == 1, "Failed validation prevented retry.");
        await Throws<OperationCanceledException>(() => gate.EnsureAsync(_ => throw new Exception("Unexpected validation."), cancelled.Token));
    }

    private static async Task CancelledWaiterIsIsolated()
    {
        var gate = new InventoryContainerValidationGate();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var owner = gate.EnsureAsync(_ => { count++; return release.Task; }, CancellationToken.None);
        using var cancelled = new CancellationTokenSource();
        var waiter = gate.EnsureAsync(_ => { count++; return Task.CompletedTask; }, cancelled.Token);
        cancelled.Cancel();
        await Throws<OperationCanceledException>(() => waiter);
        release.SetResult();
        await owner;
        await gate.EnsureAsync(_ => { count++; return Task.CompletedTask; }, CancellationToken.None);
        Check(count == 1, "Cancelled waiter poisoned the shared successful validation.");
    }

    private static void TimingIsCorrelated()
    {
        var logger = new RecordingLogger();
        using var activity = new Activity("inventory-test").SetIdFormat(ActivityIdFormat.W3C).Start();
        var timing = InventoryTiming.Measure(logger, "sql.mobile.confirm");
        timing.Dispose();
        timing.Dispose();
        Check(logger.Entries.Count == 1, "A timing was logged more than once.");
        var values = logger.Entries.Single();
        Check(Equals(values["Stage"], "sql.mobile.confirm"), "Missing timing stage.");
        Check(values["ElapsedMs"] is double elapsed && elapsed >= 0, "Invalid elapsed time.");
        Check(Equals(values["TraceId"], activity.TraceId.ToString()), "Missing request correlation.");
        Check(values.Keys.OrderBy(key => key).SequenceEqual(new[] { "ElapsedMs", "Stage", "TraceId", "{OriginalFormat}" }.OrderBy(key => key)),
            "Timing contains unexpected request fields.");
        Check(InventoryTiming.MobileStage("untrusted-action") == "invalid", "Unknown request action leaked into timing stage.");
    }

    private static async Task TimingPreservesOutcome()
    {
        var logger = new RecordingLogger { ThrowOnLog = true };
        var value = await InventoryTiming.RunAsync(logger, "sql.open", () => Task.FromResult(42));
        Check(value == 42, "Logging changed successful result.");
        var expected = new IOException("SQL connection failed.");
        var failure = await Throws<IOException>(() => InventoryTiming.RunAsync<int>(logger, "sql.open", () => Task.FromException<int>(expected)));
        Check(ReferenceEquals(expected, failure), "Logging masked the original failure.");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var cancellation = await Throws<OperationCanceledException>(() => InventoryTiming.RunAsync<int>(logger, "sql.open", () => Task.FromCanceled<int>(cancelled.Token)));
        Check(cancellation.CancellationToken == cancelled.Token, "Logging masked cancellation.");
    }

    private static CatalogInventoryMobileRequest SaveRequest() => new()
    {
        Action = "save", OperationId = Guid.NewGuid(), ProductId = 42,
        ExpectedOnHandQuantity = 2m, TargetOnHandQuantity = 3m
    };

    private static HinebaInventoryMobileService Service(FakeHinebaCatalogRepository repository) => new(repository,
        new AzureBlobStorageService(new ConfigurationBuilder().Build()));

    private static CatalogInventoryMobileSqlRow Reserved(CatalogInventoryMobileSqlRequest request, Guid token) => new()
    {
        Outcome = "RESERVED", ProductId = 42, OperationId = request.OperationId,
        LeaseToken = token, LeaseGeneration = 7, HasPhoto = false, OperationState = "RESERVED"
    };

    private static async Task NoPhotoSave()
    {
        var request = SaveRequest();
        var token = Guid.NewGuid();
        var calls = new List<CatalogInventoryMobileSqlRequest>();
        var repository = new FakeHinebaCatalogRepository
        {
            InventoryAction = action =>
            {
                calls.Add(action);
                return action.MobileAction == "reserve" ? Reserved(action, token) : new CatalogInventoryMobileSqlRow
                {
                    Outcome = "APPLIED", ProductId = 42, OperationId = request.OperationId,
                    OnHandQuantity = 3m, MovementId = 456, OperationState = "CONFIRMED"
                };
            }
        };
        var result = await Service(repository).ExecuteAsync(HinebaCatalogContractTests.UserA,
            HinebaCatalogContractTests.HinebaAppApplication, request, CancellationToken.None);
        Check(calls.Select(call => call.MobileAction).SequenceEqual(new[] { "reserve", "confirm" }), "Save phases changed.");
        Check(calls.All(call => call.OperationId == request.OperationId && call.ProductId == 42), "Operation scope changed.");
        Check(calls[0].ExpectedOnHandQuantity == 2m && calls[0].TargetOnHandQuantity == 3m && calls[0].HasPhoto == false, "Reservation payload changed.");
        Check(calls[1].LeaseToken == token && calls[1].LeaseGeneration == 7, "Confirmation lost its lease.");
        Check(repository.LastUserId == HinebaCatalogContractTests.UserA
            && repository.LastApplicationId == HinebaCatalogContractTests.HinebaAppApplication, "Authenticated scope changed.");
        Check(result.Response.Outcome == "APPLIED" && result.Response.OnHandQuantity == 3m && result.Response.MovementId == 456,
            "Save response changed.");
    }

    private static async Task DeniedReservation()
    {
        var calls = 0;
        var repository = new FakeHinebaCatalogRepository { InventoryAction = _ => { calls++; return null; } };
        var failure = await Throws<HinebaCatalogOperationException>(() => Service(repository).ExecuteAsync(
            HinebaCatalogContractTests.UserA, HinebaCatalogContractTests.HinebaAppApplication, SaveRequest(), CancellationToken.None));
        Check(failure.StatusCode == 403 && calls == 1, "Denied reservation reached confirmation.");
    }

    private static async Task ReplayAndBusy()
    {
        foreach (var outcome in new[] { "REPLAY", "BUSY", "CONFLICT" })
        {
            var calls = 0;
            var repository = new FakeHinebaCatalogRepository
            {
                InventoryAction = request =>
                {
                    calls++;
                    return new CatalogInventoryMobileSqlRow { Outcome = outcome, ProductId = 42, OperationId = request.OperationId };
                }
            };
            var result = await Service(repository).ExecuteAsync(HinebaCatalogContractTests.UserA,
                HinebaCatalogContractTests.HinebaAppApplication, SaveRequest(), CancellationToken.None);
            Check(result.Response.Outcome == outcome && calls == 1, "Replay or busy reservation triggered another write.");
        }
    }

    private static async Task UnknownConfirmation()
    {
        var calls = new List<string>();
        var repository = new FakeHinebaCatalogRepository
        {
            InventoryAction = request =>
            {
                calls.Add(request.MobileAction);
                return request.MobileAction == "reserve" ? Reserved(request, Guid.NewGuid()) : throw new IOException("Connection lost after confirm.");
            }
        };
        await Throws<HinebaCatalogUnavailableException>(() => Service(repository).ExecuteAsync(HinebaCatalogContractTests.UserA,
            HinebaCatalogContractTests.HinebaAppApplication, SaveRequest(), CancellationToken.None));
        Check(calls.SequenceEqual(new[] { "reserve", "confirm" }), "Unknown confirmation triggered unsafe fail/cleanup.");
    }

    private static void SqlErrorsRemainStable()
    {
        foreach (var number in new[] { 51133, 51134, 53030, 53031 })
        {
            var error = HinebaCatalogSqlErrorMapper.Map(number);
            Check(error is { StatusCode: 403, Code: "FORBIDDEN" }, "SQL authorization no longer maps to 403.");
        }
        Check(HinebaCatalogSqlErrorMapper.Map(53046) is { StatusCode: 409, Code: "CONFLICT" }, "Lease conflict mapping changed.");
        Check(HinebaCatalogSqlErrorMapper.Map(-1) is null, "Unknown SQL error must not be treated as authorization.");
    }

    private static async Task<T> Throws<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T exception) { return exception; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private sealed class RecordingLogger : ILogger
    {
        public bool ThrowOnLog { get; init; }
        public List<Dictionary<string, object?>> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (ThrowOnLog) throw new IOException("Logger unavailable.");
            Entries.Add(((IEnumerable<KeyValuePair<string, object?>>)(object)state!).ToDictionary(pair => pair.Key, pair => pair.Value));
        }
    }
}
