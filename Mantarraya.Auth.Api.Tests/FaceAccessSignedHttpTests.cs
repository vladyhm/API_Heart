using System.IdentityModel.Tokens.Jwt;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;

internal static class FaceAccessSignedHttpTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Spec013 HTTP signed request registers exact bytes and caches terminal", () => Positive().GetAwaiter().GetResult()),
        ("Spec013 HTTP rejects invalid JWT multipart signature and replay", () => InvalidRequests().GetAwaiter().GetResult()),
        ("Spec013 HTTP serializes concurrent requests and does not duplicate commit", () => Concurrent().GetAwaiter().GetResult()),
        ("Spec013 HTTP reports downstream failures and commit uncertainty", () => Failures().GetAwaiter().GetResult()),
        ("Spec013 HTTP rejects crossed and replayed retries during uncertain commit", () => CrossedRetriesDuringUncertainCommit().GetAwaiter().GetResult()),
        ("Spec013 HTTP stops on rejection cooldown and expired budget", () => Rejections().GetAwaiter().GetResult()),
        ("Spec013 HTTP validates larger synthetic JPEG without changing signed bytes", () => LargerJpeg().GetAwaiter().GetResult()),
        ("Spec013 HTTP precommit failure caches terminal without attendance", () => PrecommitFailure().GetAwaiter().GetResult())
    ];

    private static async Task Positive()
    {
        using var f = new Fixture();
        var id = Guid.NewGuid().ToString();
        using var first = await f.Send(id, "n1");
        Check(first.StatusCode == HttpStatusCode.OK && await Status(first) == "REGISTERED", "Valid request did not register.");
        Check(f.Azure.DetectBytes!.SequenceEqual(f.Image) && f.Attendance.Commits == 1 && f.Attendance.Device == Fixture.Device && f.Attendance.Confidence == .82m, "Bytes or attendance arguments differ.");
        using var again = await f.Send(id, "n2");
        Check(again.StatusCode == HttpStatusCode.OK && await Status(again) == "REGISTERED" && f.Attendance.Commits == 1, "Terminal retry duplicated commit.");
        using var owner = await f.Send(id, "n3", owner: "other-owner");
        Check(owner.StatusCode == HttpStatusCode.Conflict, "Crossed owner accepted.");
        using var photo = await f.Send(id, "n4", alternatePhoto: true);
        Check(photo.StatusCode == HttpStatusCode.Conflict && f.Attendance.Commits == 1, "Crossed photo accepted for an existing attempt.");
    }

    private static async Task InvalidRequests()
    {
        using var f = new Fixture();
        var id = Guid.NewGuid().ToString();
        using var noJwt = await f.Send(id, "a", token: false);
        Check(noJwt.StatusCode == HttpStatusCode.Unauthorized, "Missing JWT accepted.");
        using var badPolicy = await f.Send(id, "b", turnno: false);
        Check(badPolicy.StatusCode == HttpStatusCode.Forbidden, "Non-TURNNO token accepted.");
        using var missingSubject = await f.Send(id, "b2", owner: null);
        Check(missingSubject.StatusCode == HttpStatusCode.Forbidden, "JWT without an owner was accepted.");
        using var duplicate = await f.Send(id, "c", duplicate: true);
        Check(duplicate.StatusCode == HttpStatusCode.BadRequest, "Repeated multipart field accepted.");
        using var budget = await f.Send(id, "d", budget: "030000");
        Check(budget.StatusCode == HttpStatusCode.BadRequest, "Noncanonical budget accepted.");
        using var changed = await f.Send(id, "e", tamper: true);
        Check(changed.StatusCode == HttpStatusCode.Forbidden, "Modified image accepted with original signature.");
        using var wrongType = await f.Send(id, "f", imageType: "image/png");
        Check(wrongType.StatusCode == HttpStatusCode.BadRequest, "Wrong content type accepted.");
        using var unsignedBadImage = await f.Send(Guid.NewGuid().ToString(), "g0", badImage: true, badKey: true);
        Check(unsignedBadImage.StatusCode == HttpStatusCode.Forbidden, "Invalid device must be rejected before image parsing.");
        using var fakeJpeg = await f.Send(Guid.NewGuid().ToString(), "g", badImage: true);
        Check(fakeJpeg.StatusCode == HttpStatusCode.BadRequest, "Invalid JPEG accepted.");
        using var tooLarge = await f.Send(id, "h", oversized: true);
        Check(tooLarge.StatusCode == HttpStatusCode.RequestEntityTooLarge, "Oversized JPEG accepted or not mapped to 413.");
        using var old = await f.Send(id, "i", stale: true);
        Check(old.StatusCode == HttpStatusCode.Forbidden, "Expired signature accepted.");
        using var wrongKey = await f.Send(id, "j", badKey: true);
        Check(wrongKey.StatusCode == HttpStatusCode.Forbidden, "Unknown key accepted.");
        using var wrongDevice = await f.Send(id, "j2", otherDevice: true);
        Check(wrongDevice.StatusCode == HttpStatusCode.Forbidden, "Crossed device accepted.");
        f.Devices.Revoked = true;
        using var revoked = await f.Send(id, "j3");
        Check(revoked.StatusCode == HttpStatusCode.Forbidden, "Revoked device accepted.");
        f.Devices.Revoked = false;
        using var extra = await f.Send(id, "k", extra: true);
        Check(extra.StatusCode == HttpStatusCode.BadRequest, "Extra field accepted.");
        Check(f.Azure.DetectBytes is null && f.Attendance.Commits == 0, "Invalid request reached downstream dependencies.");
        using var first = await f.Send(id, "replay");
        using var replay = await f.Send(id, "replay");
        Check(first.StatusCode == HttpStatusCode.OK && replay.StatusCode == HttpStatusCode.Forbidden && f.Attendance.Commits == 1, "Replay accepted.");
    }

    private static async Task Concurrent()
    {
        using var f = new Fixture();
        f.Azure.BlockDetect = true;
        var id = Guid.NewGuid().ToString();
        var first = f.Send(id, "first");
        await f.Azure.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var second = await f.Send(id, "second");
        Check(second.StatusCode == HttpStatusCode.Accepted && await Status(second) == "PROCESSING", "Concurrent retry did not report PROCESSING.");
        f.Azure.Release.TrySetResult();
        using var result = await first;
        Check(await Status(result) == "REGISTERED" && f.Attendance.Commits == 1, "Concurrent request duplicated or lost commit.");
    }

    private static async Task CrossedRetriesDuringUncertainCommit()
    {
        long elapsedMs = 0;
        using var f = new Fixture(monotonicNow: () => TimeSpan.FromMilliseconds(Interlocked.Read(ref elapsedMs)));
        f.Attendance.BlockCommit = true;
        var id = Guid.NewGuid().ToString();
        var original = f.Send(id, "held-original", budget: "10000");
        try
        {
            await f.Attendance.CommitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(f.Attendance.Commits == 1 && f.Azure.DetectedHashes.Count == 1, "Original did not reach exactly one simulated commit.");
            using var replay = await f.Send(id, "held-original", budget: "10000");
            Check(replay.StatusCode == HttpStatusCode.Forbidden, "Replayed nonce was accepted while committing.");
            using var owner = await f.Send(id, "held-owner", owner: "other-owner", budget: "10000");
            Check(owner.StatusCode == HttpStatusCode.Conflict, "Crossed owner was accepted while committing.");
            using var photo = await f.Send(id, "held-photo", budget: "10000", alternatePhoto: true);
            Check(photo.StatusCode == HttpStatusCode.Conflict, "Crossed photo was accepted while committing.");
            using var device = await f.Send(id, "held-device", budget: "10000", otherDevice: true);
            Check(device.StatusCode == HttpStatusCode.Forbidden, "Crossed device bypassed signature validation.");
            Interlocked.Exchange(ref elapsedMs, 9_999);
            using var active = await f.Send(id, "held-fresh", budget: "30000");
            Check(active.StatusCode == HttpStatusCode.Accepted && await Status(active) == "PROCESSING", "Fresh retry changed the in-flight commit.");
            Interlocked.Exchange(ref elapsedMs, 10_000);
            using var expired = await f.Send(id, "held-expired", budget: "30000");
            Check(expired.StatusCode == HttpStatusCode.GatewayTimeout && await Status(expired) == "COMMIT_UNKNOWN", "Retry extended deadline or resolved uncertain commit.");
            Check(f.Attendance.Commits == 1 && f.Azure.DetectedHashes.Count == 1, "A retry invoked downstream work again.");
        }
        finally
        {
            f.Attendance.CommitRelease.TrySetResult();
        }
        using var late = await original;
        Check(late.StatusCode == HttpStatusCode.GatewayTimeout && await Status(late) == "COMMIT_UNKNOWN", "Late confirmation replaced uncertain terminal.");
        using var again = await f.Send(id, "held-terminal", budget: "30000");
        Check(again.StatusCode == HttpStatusCode.GatewayTimeout && await Status(again) == "COMMIT_UNKNOWN" && f.Attendance.Commits == 1, "Uncertain terminal was not cached.");
    }

    private static async Task Failures()
    {
        using var f = new Fixture();
        f.Attendance.Fail = true;
        var id = Guid.NewGuid().ToString();
        using var result = await f.Send(id, "one");
        Check(result.StatusCode == HttpStatusCode.BadGateway && await Status(result) == "COMMIT_UNKNOWN", "Failure after commit was not uncertain.");
        using var retry = await f.Send(id, "two");
        Check(await Status(retry) == "COMMIT_UNKNOWN" && f.Attendance.Commits == 1, "Uncertain commit was retried.");
        using var g = new Fixture();
        g.Attendance.InvalidResponse = true;
        using var unconfirmed = await g.Send(Guid.NewGuid().ToString(), "invalid-response");
        Check(await Status(unconfirmed) == "COMMIT_UNKNOWN", "Invalid confirmation did not remain uncertain.");
    }

    private static async Task PrecommitFailure()
    {
        using var f = new Fixture();
        f.Azure.FailDetect = true;
        var id = Guid.NewGuid().ToString();
        using var first = await f.Send(id, "precommit-one");
        Check(await Status(first) == "FAILED" && f.Attendance.Commits == 0, "Precommit failure reached attendance or returned success.");
        using var repeated = await f.Send(id, "precommit-two", budget: "29999");
        Check(await Status(repeated) == "FAILED" && f.Attendance.Commits == 0 &&
            f.Azure.DetectedHashes.Count == 1, "Terminal retry reprocessed the photo or reached attendance.");
    }

    private static async Task Rejections()
    {
        using var noFace = new Fixture();
        noFace.Azure.NoFace = true;
        using var missing = await noFace.Send(Guid.NewGuid().ToString(), "no-face");
        Check(await Status(missing) == "NOT_IDENTIFIED" && noFace.Attendance.Commits == 0, "Unidentified person reached commit.");
        using var cooldown = new Fixture();
        cooldown.Attendance.Cooldown = true;
        using var blocked = await cooldown.Send(Guid.NewGuid().ToString(), "cooldown");
        Check(await Status(blocked) == "COOLDOWN" && cooldown.Attendance.Commits == 0, "Cooldown reached commit.");
        using var expired = new Fixture();
        expired.Azure.BlockDetect = true;
        using var timeout = await expired.Send(Guid.NewGuid().ToString(), "timeout", budget: "500");
        Check(await Status(timeout) == "EXPIRED" && expired.Attendance.Commits == 0, "Timed out request reached commit.");
    }

    private static async Task LargerJpeg()
    {
        using var f = new Fixture(2048, 1536);
        using var source = new MemoryStream(f.Image);
        using var preview = await Image.LoadAsync(new DecoderOptions { TargetSize = new Size(1, 1), SkipMetadata = true }, source);
        Check(preview.Width < 2048 && preview.Height < 1536, "Validation target did not reduce the decoded image size.");
        using var result = await f.Send(Guid.NewGuid().ToString(), "large-synthetic");
        Check(result.StatusCode == HttpStatusCode.OK && await Status(result) == "REGISTERED", "Valid larger JPEG was rejected.");
        Check(f.Azure.DetectBytes!.SequenceEqual(f.Image), "Validation changed the signed image bytes.");
    }

    // Opt-in local probe, run only under the external process supervisor.
    public static async Task RunConcurrentMemoryProbe()
    {
        const int count = 3;
        const int dimension = 6144;
        var watch = Stopwatch.StartNew();
        static long WorkingSet() { using var process = Process.GetCurrentProcess(); process.Refresh(); return process.WorkingSet64; }
        var images = new List<byte[]>();
        for (var index = 0; index < count; index++)
        {
            using var image = new Image<Rgba32>(dimension, dimension);
            for (var y = 0; y < 128; y++)
                for (var x = 0; x < 128; x++)
                    image[x, y] = new Rgba32((byte)(70 * (index + 1)), (byte)(25 * index), 0);
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            images.Add(stream.ToArray());
        }
        var hashes = images.Select(bytes => Convert.ToHexString(SHA256.HashData(bytes))).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new { stage = "generated", count, dimension, workingSetBytes = WorkingSet(), elapsedMs = watch.ElapsedMilliseconds }));
        Check(hashes.Distinct().Count() == count, "Synthetic JPEGs must have distinct bytes.");
        using var fixture = new Fixture(diagnostics: true);
        fixture.Azure.BlockDetect = true;
        fixture.Azure.ExpectedDetections = count;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = images.Select((bytes, index) => fixture.Send(Guid.NewGuid().ToString(),
            $"probe-{index}-{Guid.NewGuid():N}", syntheticImage: bytes, startGate: start.Task)).ToArray();
        start.TrySetResult();
        try
        {
            await fixture.Azure.AllDetections.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Console.WriteLine(JsonSerializer.Serialize(new { stage = "all_detected_held", count, dimension,
                jpegBytes = images.Select(i => i.Length).ToArray(), hashes, workingSetBytes = WorkingSet(), elapsedMs = watch.ElapsedMilliseconds }));
            Check(fixture.Azure.DetectedHashes.Order().SequenceEqual(hashes.Order()), "Simulated service received different bytes.");
        }
        catch (TimeoutException)
        {
            var completed = requests.Where(t => t.IsCompletedSuccessfully).Select(t => new { http = (int)t.Result.StatusCode }).ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new { stage = "detection_timeout", detected = fixture.Azure.DetectedHashes.Count,
                requestStates = requests.Select(t => t.Status.ToString()).ToArray(), completed, elapsedMs = watch.ElapsedMilliseconds }));
            throw;
        }
        finally { fixture.Azure.Release.TrySetResult(); }
        var responses = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            var statuses = new List<string?>();
            foreach (var response in responses)
            {
                Check(response.StatusCode == HttpStatusCode.OK, $"Unexpected HTTP status {(int)response.StatusCode}.");
                statuses.Add(await Status(response));
            }
            Check(statuses.All(status => status == "REGISTERED") && fixture.Attendance.Commits == count,
                "Responses or simulated commit count differ.");
            Console.WriteLine(JsonSerializer.Serialize(new { stage = "completed", count, statuses,
                simulatedCommits = fixture.Attendance.Commits, workingSetBytes = WorkingSet(), elapsedMs = watch.ElapsedMilliseconds }));
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    // El supervisor proporciona una carpeta exclusiva vacía y datos artificiales.
    public static async Task RunMultipartTempProbe(string mode)
    {
        var temp = Environment.GetEnvironmentVariable("ASPNETCORE_TEMP");
        Check(temp is not null && Directory.Exists(temp) && !Directory.EnumerateFileSystemEntries(temp).Any(), "Expected an exclusive empty temporary directory.");
        Check(mode is "success" or "error" or "cancel" or "crash", "Invalid probe mode.");
        byte[] jpeg;
        using (var image = new Image<Rgba32>(512, 512))
        using (var stream = new MemoryStream())
        {
            uint seed = 0x13579bdf;
            for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                {
                    seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                    image[x, y] = new Rgba32((byte)seed, (byte)(seed >> 8), (byte)(seed >> 16));
                }
            image.SaveAsJpeg(stream);
            jpeg = stream.ToArray();
        }
        Check(jpeg.Length > 65_536 && jpeg.Length < 10 * 1024 * 1024, "Synthetic JPEG did not cross the default threshold.");
        using var f = new Fixture();
        using var cancel = new CancellationTokenSource();
        f.Devices.Pause = true;
        var request = f.Send(Guid.NewGuid().ToString(), "temp-probe", badKey: mode == "error", syntheticImage: jpeg, cancellationToken: cancel.Token);
        try
        {
            await f.Devices.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var files = Directory.GetFiles(temp!);
            Console.WriteLine(JsonSerializer.Serialize(new { stage = "held", mode, syntheticBytes = jpeg.Length, tempFileCount = files.Length, tempBytes = files.Sum(path => new FileInfo(path).Length) }));
            Console.Out.Flush();
            if (mode == "crash") await Task.Delay(Timeout.InfiniteTimeSpan);
            if (mode == "cancel")
            {
                cancel.Cancel();
                try { using var unused = await request; throw new Exception("Cancellation did not interrupt client."); }
                catch (OperationCanceledException) { }
                await f.Devices.CancelObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            else
            {
                f.Devices.Release.TrySetResult();
                using var response = await request;
                Check(mode == "success" ? response.StatusCode == HttpStatusCode.OK : response.StatusCode == HttpStatusCode.Forbidden, "Unexpected response.");
            }
        }
        finally { f.Devices.Release.TrySetResult(); }
        var until = Stopwatch.StartNew();
        while (Directory.EnumerateFileSystemEntries(temp!).Any() && until.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(25);
        var remaining = Directory.GetFiles(temp!);
        Console.WriteLine(JsonSerializer.Serialize(new { stage = "after", mode, tempFileCount = remaining.Length, waitedMs = until.ElapsedMilliseconds }));
    }

    private static async Task<string?> Status(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("status").GetString();
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    private sealed class Fixture : IDisposable
    {
        public const string Device = "a1b2c3d4e5f60708";
        private const string Route = "/api/rag-turnno/face-detection/identify-signed";
        private static readonly byte[] JwtKey = Encoding.UTF8.GetBytes("synthetic-local-jwt-secret-for-spec013-1234567890");
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly WebApplication _app;
        private readonly HttpClient _client;
        private readonly FaceAccessAttemptCoordinator _coordinator;
        public byte[] Image { get; }
        public AzureHandler Azure { get; } = new();
        public Attendance Attendance { get; } = new();
        public Devices Devices { get; }

        public Fixture(int width = 3, int height = 3, bool diagnostics = false, Func<TimeSpan>? monotonicNow = null)
        {
            using (var image = new Image<Rgba32>(width, height))
            using (var stream = new MemoryStream()) { image.SaveAsJpeg(stream); Image = stream.ToArray(); }
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            if (diagnostics) builder.Logging.AddConsole().SetMinimumLevel(LogLevel.Error);
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Services.AddControllers().AddApplicationPart(typeof(RagTurnnoController).Assembly).AddControllersAsServices();
            var azure = new AzureFaceIdentificationService(new Factory(new HttpClient(Azure)), new Secrets(), new ConfigurationBuilder().Build(), NullLogger<AzureFaceIdentificationService>.Instance);
            // MVC controllers must be per request: a singleton shares ControllerContext across concurrent requests.
            builder.Services.AddTransient(_ => new RagTurnnoController(null!, null!, null, null, azure, Attendance, NullLogger<RagTurnnoController>.Instance));
            var device = new KioskDeviceRecord(1, Device, "synthetic-key", _key.ExportSubjectPublicKeyInfo(), "fingerprint", "kiosk", "ENTRY", "ACTIVE", DateTime.UtcNow, null, null);
            Devices = new Devices(device);
            builder.Services.AddSingleton(new TurnnoDeviceRequestSignatureValidator(Devices));
            _coordinator = new FaceAccessAttemptCoordinator(monotonicNow: monotonicNow);
            builder.Services.AddSingleton(_coordinator);
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => o.TokenValidationParameters = new()
            { ValidIssuer = "local-test", ValidAudience = "local-test", IssuerSigningKey = new SymmetricSecurityKey(JwtKey), ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true });
            builder.Services.AddAuthorization(RagTurnnoAccessPolicy.Configure);
            _app = builder.Build();
            _app.UseAuthentication(); _app.UseAuthorization(); _app.MapControllers();
            _app.StartAsync().GetAwaiter().GetResult();
            var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            _client = new HttpClient { BaseAddress = new Uri(address) };
        }

        public async Task<HttpResponseMessage> Send(string id, string nonce, string? owner = "owner", bool token = true, bool turnno = true,
            bool duplicate = false, string budget = "30000", bool tamper = false, string imageType = "image/jpeg",
            bool badImage = false, bool oversized = false, bool stale = false, bool badKey = false, bool extra = false, bool alternatePhoto = false, bool otherDevice = false,
            byte[]? syntheticImage = null, Task? startGate = null, CancellationToken cancellationToken = default)
        {
            var device = otherDevice ? "1234567890abcdef" : Device;
            var signedImage = badImage ? new byte[] { 1, 2, 3 } : alternatePhoto ? Image.Concat(new byte[] { 1 }).ToArray() : syntheticImage ?? Image;
            var imageHash = Convert.ToHexString(SHA256.HashData(signedImage)).ToLowerInvariant();
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{id}\n{device}\n{imageHash}\n{budget}"))).ToLowerInvariant();
            var now = DateTimeOffset.UtcNow.AddMinutes(stale ? -15 : 0);
            var canonical = TurnnoDeviceRequestSignatureValidator.CanonicalPayload("POST", Route, digest, nonce, now);
            using var message = new HttpRequestMessage(HttpMethod.Post, Route);
            message.Headers.Add(TurnnoDeviceRequestSignatureValidator.DeviceKeyIdHeader, badKey ? "unknown-key" : "synthetic-key");
            message.Headers.Add(TurnnoDeviceRequestSignatureValidator.NonceHeader, nonce);
            message.Headers.Add(TurnnoDeviceRequestSignatureValidator.TimeHeader, now.ToString("O"));
            message.Headers.Add(TurnnoDeviceRequestSignatureValidator.SignatureHeader, Convert.ToBase64String(_key.SignData(Encoding.UTF8.GetBytes(canonical), HashAlgorithmName.SHA256)));
            if (token)
            {
                var claims = new List<Claim> { new Claim("applicationCode", turnno ? "TURNNO" : "OTHER"), new Claim("applicationId", "9CEDF724-D6FE-F011-832E-0022487BBE5D"), new Claim("jti", nonce) };
                if (owner is not null) claims.Add(new Claim("sub", owner));
                var jwt = new JwtSecurityToken("local-test", "local-test", claims, expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(new SymmetricSecurityKey(JwtKey), SecurityAlgorithms.HmacSha256));
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
            }
            var form = new MultipartFormDataContent();
            form.Add(new StringContent(id), "attemptId"); form.Add(new StringContent(device), "deviceId"); form.Add(new StringContent(budget), "remainingBudgetMs");
            if (duplicate) form.Add(new StringContent(id), "attemptId");
            if (extra) form.Add(new StringContent("unexpected"), "extra");
            var bytes = oversized ? new byte[10 * 1024 * 1024 + 1] : badImage ? new byte[] { 1, 2, 3 } : tamper ? Image.Concat(new byte[] { 0 }).ToArray() : signedImage;
            var imageContent = new ByteArrayContent(bytes); imageContent.Headers.ContentType = new MediaTypeHeaderValue(imageType);
            form.Add(imageContent, "image", "synthetic.jpg"); message.Content = form;
            if (startGate is not null) await startGate;
            return await _client.SendAsync(message, cancellationToken);
        }
        public void Dispose() { _client.Dispose(); _app.DisposeAsync().AsTask().GetAwaiter().GetResult(); _coordinator.Dispose(); _key.Dispose(); }
    }

    private sealed class Devices(KioskDeviceRecord device) : ITurnnoKioskDeviceRepository
    {
        public bool Revoked; public bool Pause;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously), Release = new(TaskCreationOptions.RunContinuationsAsynchronously), CancelObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<KioskDeviceRecord?> GetActiveByKeyIdAsync(string key, CancellationToken cancellationToken)
        {
            if (Pause)
            {
                Started.TrySetResult();
                try { await Release.Task.WaitAsync(cancellationToken); }
                catch (OperationCanceledException) { CancelObserved.TrySetResult(); throw; }
            }
            return !Revoked && key == device.DeviceKeyId ? device : null;
        }
    }
    private sealed class Attendance : ITurnnoEmployeeAttendanceRepository
    {
        public int Commits; public string? Device; public decimal? Confidence; public bool Fail; public bool InvalidResponse; public bool Cooldown; public bool BlockCommit;
        public TaskCompletionSource CommitStarted = new(TaskCreationOptions.RunContinuationsAsynchronously), CommitRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<RecentEmployeeAttendanceRecord?> GetRecentAsync(long id, DateTime? now, CancellationToken token) => Task.FromResult<RecentEmployeeAttendanceRecord?>(Cooldown ? new RecentEmployeeAttendanceRecord { IsWithinCooldown = true } : null);
        public async Task<EmployeeAttendanceRecord> RegisterAsync(long id, DateTime? now, string? device, decimal? confidence, CancellationToken token)
        {
            Interlocked.Increment(ref Commits); Device = device; Confidence = confidence;
            CommitStarted.TrySetResult();
            if (BlockCommit) await CommitRelease.Task; // El doble puede confirmar tarde, aun si el transporte se cancela.
            if (Fail) throw new InvalidOperationException("synthetic");
            return new EmployeeAttendanceRecord { AttendanceId = InvalidResponse ? 0 : 10, EmployeeId = id, DeviceId = device, AttendanceType = "ENTRY" };
        }
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory { public HttpClient CreateClient(string name) => client; }
    private sealed class Secrets : ISecretProvider
    {
        public Task<string> GetSecretAsync(string name, CancellationToken token = default) => Task.FromResult(name switch
        { "turnno-face-endpoint" => "https://face.example.test", "turnno-face-key" => "synthetic", "turnno-face-person-group-id" => "test-group", "turnno-face-recognition-model" => "recognition_04", "turnno-face-detection-model" => "detection_03", "turnno-face-confidence-threshold" => "0.70", _ => throw new Exception("Unknown synthetic secret") });
    }
    private sealed class AzureHandler : HttpMessageHandler
    {
        public byte[]? DetectBytes; public bool BlockDetect; public bool NoFace; public bool FailDetect;
        public int ExpectedDetections = 1;
        private int _detections;
        public ConcurrentBag<string> DetectedHashes = new();
        public TaskCompletionSource AllDetections = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously), Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            string body;
            if (path.EndsWith("/detect")) { var bytes = await request.Content!.ReadAsByteArrayAsync(token); DetectBytes = bytes; DetectedHashes.Add(Convert.ToHexString(SHA256.HashData(bytes))); if (Interlocked.Increment(ref _detections) == ExpectedDetections) AllDetections.TrySetResult(); Started.TrySetResult(); if (BlockDetect) await Release.Task.WaitAsync(token); if (FailDetect) throw new InvalidOperationException("synthetic precommit failure"); body = NoFace ? "[]" : "[{\"faceId\":\"face-1\",\"faceAttributes\":{\"qualityForRecognition\":\"high\"}}]"; }
            else if (path.EndsWith("/identify")) body = "[{\"faceId\":\"face-1\",\"candidates\":[{\"personId\":\"person-1\",\"confidence\":0.82}]}]";
            else body = "{\"userData\":\"123\"}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }
}
