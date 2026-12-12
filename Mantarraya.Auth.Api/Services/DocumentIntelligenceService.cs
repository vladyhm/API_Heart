using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace Mantarraya.Auth.Api.Services
{
    public sealed class DocumentIntelligenceService
    {
        private const string EndpointSecretName = "turnno-document-intelligence-endpoint";
        private const string KeySecretName = "turnno-document-intelligence-key";
        private const string ModelId = "prebuilt-read";
        private const string ApiVersion = "2024-11-30";
        private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(30);

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ISecretProvider _secretProvider;
        private readonly TimeProvider _timeProvider;

        public DocumentIntelligenceService(
            IHttpClientFactory httpClientFactory,
            ISecretProvider secretProvider,
            TimeProvider? timeProvider = null)
        {
            _httpClientFactory = httpClientFactory;
            _secretProvider = secretProvider;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public async Task<string> AnalyzeReadTextAsync(Stream imageStream, string contentType, CancellationToken cancellationToken)
        {
            using var budget = new CancellationTokenSource(OperationTimeout, _timeProvider);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);

            try
            {
                var endpoint = await _secretProvider.GetSecretAsync(EndpointSecretName, timeoutCts.Token);
                var key = await _secretProvider.GetSecretAsync(KeySecretName, timeoutCts.Token);
                var client = _httpClientFactory.CreateClient();
                var analyzeUri = $"{endpoint.TrimEnd('/')}/documentintelligence/documentModels/{ModelId}:analyze?api-version={ApiVersion}&locale=es-MX";
                using var request = new HttpRequestMessage(HttpMethod.Post, analyzeUri);
                request.Headers.Add("Ocp-Apim-Subscription-Key", key);
                // Request disposal must not close the caller's stream: a partial INE may need a second reading.
                request.Content = new StreamContent(new BorrowedReadStream(imageStream));
                request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                if (response.StatusCode != HttpStatusCode.Accepted)
                {
                    throw new DocumentIntelligenceException(
                        "TURNNO_OCR_AZURE_REJECTED",
                        (int)response.StatusCode,
                        "Document Intelligence did not accept the OCR request.",
                        GetRetryAfterSeconds(response));
                }

                if (!response.Headers.TryGetValues("Operation-Location", out var operationLocationValues))
                {
                    throw new DocumentIntelligenceException(
                        "TURNNO_OCR_OPERATION_LOCATION_MISSING",
                        null,
                        "Document Intelligence did not return an operation location.");
                }

                var operationLocation = operationLocationValues.FirstOrDefault();
                if (string.IsNullOrWhiteSpace(operationLocation))
                {
                    throw new DocumentIntelligenceException(
                        "TURNNO_OCR_OPERATION_LOCATION_EMPTY",
                        null,
                        "Document Intelligence returned an empty operation location.");
                }

                var started = _timeProvider.GetTimestamp();
                while (_timeProvider.GetElapsedTime(started) < OperationTimeout)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(900), _timeProvider, timeoutCts.Token);

                    using var pollRequest = new HttpRequestMessage(HttpMethod.Get, operationLocation);
                    pollRequest.Headers.Add("Ocp-Apim-Subscription-Key", key);

                    using var pollResponse = await client.SendAsync(pollRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                    if (!pollResponse.IsSuccessStatusCode)
                    {
                        throw new DocumentIntelligenceException(
                            "TURNNO_OCR_AZURE_POLLING_FAILED",
                            (int)pollResponse.StatusCode,
                            "Document Intelligence OCR polling failed.",
                            GetRetryAfterSeconds(pollResponse));
                    }

                    await using var contentStream = await pollResponse.Content.ReadAsStreamAsync(timeoutCts.Token);
                    using var document = await JsonDocument.ParseAsync(contentStream, cancellationToken: timeoutCts.Token);
                    var status = document.RootElement.GetProperty("status").GetString();

                    if (string.Equals(status, "succeeded", StringComparison.OrdinalIgnoreCase))
                    {
                        return ExtractReadText(document.RootElement.GetProperty("analyzeResult"));
                    }

                    if (string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new DocumentIntelligenceException(
                            "TURNNO_OCR_AZURE_FAILED",
                            null,
                            "Document Intelligence OCR failed.");
                    }
                }

                throw new TimeoutException("Document Intelligence OCR timed out.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
            {
                throw new TimeoutException("Document Intelligence OCR timed out.");
            }

        }

        private static int? GetRetryAfterSeconds(HttpResponseMessage response)
        {
            var retry = response.Headers.RetryAfter;
            var delay = retry?.Delta ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : (TimeSpan?)null);
            return delay is { } value ? (int)Math.Clamp(Math.Ceiling(value.TotalSeconds), 1, int.MaxValue) : null;
        }

        private sealed class BorrowedReadStream(Stream source) : Stream
        {
            public override bool CanRead => source.CanRead;
            public override bool CanSeek => source.CanSeek;
            public override bool CanWrite => false;
            public override long Length => source.Length;
            public override long Position { get => source.Position; set => source.Position = value; }
            public override int Read(byte[] buffer, int offset, int count) => source.Read(buffer, offset, count);
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => source.ReadAsync(buffer, cancellationToken);
            public override long Seek(long offset, SeekOrigin origin) => source.Seek(offset, origin);
            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            // Stream's base Dispose releases this wrapper only; the caller owns source.
        }

        private static string ExtractReadText(JsonElement analyzeResult)
        {
            var lines = new List<string>();
            // The aggregate content can merge surnames and given names into one paragraph.
            if (analyzeResult.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Array)
            {
                foreach (var page in pages.EnumerateArray())
                {
                    if (!page.TryGetProperty("lines", out var pageLines) || pageLines.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    if (MichoacanOcrLayout.TryOrder(pageLines, out var ordered))
                    {
                        lines.AddRange(ordered);
                        continue;
                    }
                    foreach (var line in pageLines.EnumerateArray())
                    {
                        if (line.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String &&
                            !string.IsNullOrWhiteSpace(content.GetString()))
                        {
                            lines.Add(content.GetString()!);
                        }
                    }
                }
            }

            return lines.Count > 0
                ? string.Join("\n", lines)
                : analyzeResult.GetProperty("content").GetString() ?? string.Empty;
        }
    }

    public sealed class DocumentIntelligenceException : Exception
    {
        public DocumentIntelligenceException(string code, int? upstreamStatusCode, string message, int? retryAfterSeconds = null)
            : base(message)
        {
            Code = code;
            UpstreamStatusCode = upstreamStatusCode;
            RetryAfterSeconds = retryAfterSeconds;
        }

        public string Code { get; }
        public int? UpstreamStatusCode { get; }
        public int? RetryAfterSeconds { get; }
    }
}
