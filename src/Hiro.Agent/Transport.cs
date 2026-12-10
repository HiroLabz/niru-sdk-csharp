using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Hiro.Agent;

/// <summary>
/// The retrying request core every resource shares. Not part of the public surface.
/// </summary>
/// <remarks>
/// Retry rule (spec 16.6, shared with <c>hiro_agent_sdk/_retry.py</c> and
/// <c>@hiro/agent-server</c>'s <c>transport.ts</c>): a <c>429</c> is always retried, honouring
/// <c>Retry-After</c>. A <c>502</c>/<c>503</c>/<c>504</c>, or a connection error raised before any
/// response arrives, is retried for <c>GET</c>, <c>PUT</c> and <c>DELETE</c>, and for a <c>POST</c>
/// marked idempotent: Niru itself guarantees a retry has no extra effect there
/// (<c>tasks.create</c>'s idempotency key, <c>events.send</c>'s event id, <c>links.create</c>'s
/// upsert, and the one-way state changes of <c>users.forget</c>, <c>tasks.cancel</c> and
/// <c>routines.pause</c>). A <c>500</c> or any other <c>5xx</c>, and this transport's own timeout
/// (which may fire after the request was sent), are never retried: Niru may already have applied
/// a write before failing that way.
/// </remarks>
internal sealed class Transport : IDisposable
{
    internal const string UserAgent = "hiro-agent-sdk-csharp/0.1.0";
    private static readonly TimeSpan FirstRetry = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxRetry = TimeSpan.FromSeconds(4);

    internal static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        PropertyNameCaseInsensitive = false,
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _apiKey;
    private readonly TimeSpan _timeout;
    private readonly int _maxRetries;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    internal Transport(string baseUrl, string apiKey, HiroAgentOptions options)
    {
        BaseUrl = baseUrl;
        _apiKey = apiKey;
        _timeout = options.Timeout;
        _maxRetries = Math.Max(0, options.MaxRetries);
        _delay = options.Delay ?? Task.Delay;
        if (options.HttpClient is not null)
        {
            _http = options.HttpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = options.HttpHandler is not null
                ? new HttpClient(options.HttpHandler, disposeHandler: false)
                : new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            _http.Timeout = Timeout.InfiniteTimeSpan;
            _ownsHttp = true;
        }
    }

    internal string BaseUrl { get; }

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }

    /// <summary>Send one call and parse a 2xx JSON answer into <typeparamref name="T"/>.</summary>
    internal async Task<T> CallAsync<T>(Request request, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var value = bytes.Length == 0 ? default : JsonSerializer.Deserialize<T>(bytes, Json);
        return value ?? throw new HiroAgentException(
            (int)response.StatusCode, "invalid_response", "The response has no body.",
            correlationId: CorrelationId(response));
    }

    /// <summary>Send one call whose 2xx answer (<c>202</c>/<c>204</c>) carries nothing to read.</summary>
    internal async Task CallNoContentAsync(Request request, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(Request request, CancellationToken cancellationToken)
    {
        var uri = new Uri(BaseUrl + request.Path + QueryString(request.Query));
        var body = request.RawBody ?? (request.Body is null
            ? null
            : JsonSerializer.SerializeToUtf8Bytes(request.Body, request.Body.GetType(), Json));
        var canRetryFailure = request.Method == HttpMethod.Get || request.Method == HttpMethod.Put
            || request.Method == HttpMethod.Delete || request.Idempotent;
        for (var attempt = 0; ; attempt++)
        {
            using var message = new HttpRequestMessage(request.Method, uri);
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            message.Headers.UserAgent.ParseAdd(UserAgent);
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            foreach (var (name, value) in request.Headers)
            {
                message.Headers.TryAddWithoutValidation(name, value);
            }

            if (body is not null)
            {
                message.Content = new ByteArrayContent(body);
                message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(message, HttpCompletionOption.ResponseContentRead, timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"{request.Method} {request.Path} timed out after {_timeout.TotalSeconds:0.###} s.");
            }
            catch (HttpRequestException error) when (
                attempt < _maxRetries && canRetryFailure && IsConnectError(error))
            {
                await _delay(RetryDelay(attempt, null), cancellationToken).ConfigureAwait(false);
                continue;
            }

            var status = (int)response.StatusCode;
            var retryable = status == 429 || ((status is 502 or 503 or 504) && canRetryFailure);
            if (retryable && attempt < _maxRetries)
            {
                var wait = RetryDelay(attempt, RetryAfter(response));
                response.Dispose();
                await _delay(wait, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                using (response)
                {
                    throw await ErrorFromAsync(response, cancellationToken).ConfigureAwait(false);
                }
            }

            return response;
        }
    }

    /// <summary>A failure before any response arrived: the request never reached Niru.</summary>
    private static bool IsConnectError(HttpRequestException error) =>
        error.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError;

    /// <summary>
    /// <c>Retry-After</c> verbatim when the response sends a well-formed, non-negative one, else
    /// exponential backoff from 250 ms, capped at 4 s, with half-jitter.
    /// </summary>
    internal static TimeSpan RetryDelay(int attempt, TimeSpan? retryAfter, Func<double>? random = null)
    {
        if (retryAfter is { } given)
        {
            return given;
        }

        var delay = Math.Min(FirstRetry.TotalMilliseconds * Math.Pow(2, attempt), MaxRetry.TotalMilliseconds);
        var rand = random ?? Random.Shared.NextDouble;
        return TimeSpan.FromMilliseconds(delay / 2 + rand() * (delay / 2));
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Retry-After", out var values))
        {
            return null;
        }

        var text = values.FirstOrDefault();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && seconds >= 0 && double.IsFinite(seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;
    }

    private static string? CorrelationId(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-Correlation-Id", out var values) ? values.FirstOrDefault() : null;

    /// <summary>The <see cref="HiroAgentException"/> for a non-2xx response.</summary>
    internal static async Task<HiroAgentException> ErrorFromAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var status = (int)response.StatusCode;
        var correlation = CorrelationId(response);
        JsonElement error = default;
        try
        {
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var found))
            {
                error = found.Clone();
            }
        }
        catch (JsonException)
        {
        }

        if (error.ValueKind != JsonValueKind.Object
            || !error.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.String)
        {
            return new HiroAgentException(status, "http_error", "Unexpected response.", correlationId: correlation);
        }

        var extra = new Dictionary<string, JsonElement>();
        string message = "";
        var retryable = false;
        string? userAction = null;
        foreach (var property in error.EnumerateObject())
        {
            switch (property.Name)
            {
                case "code":
                    break;
                case "message":
                    message = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString() ?? ""
                        : property.Value.ValueKind == JsonValueKind.Null ? "" : property.Value.GetRawText();
                    break;
                case "retryable":
                    retryable = property.Value.ValueKind == JsonValueKind.True;
                    break;
                case "user_action":
                    userAction = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                    break;
                default:
                    extra[property.Name] = property.Value.Clone();
                    break;
            }
        }

        return new HiroAgentException(status, code.GetString()!, message, retryable, userAction, extra, correlation);
    }

    private static string QueryString(IReadOnlyList<KeyValuePair<string, string>> query)
    {
        if (query.Count == 0)
        {
            return "";
        }

        var text = new StringBuilder();
        foreach (var (key, value) in query)
        {
            text.Append(text.Length == 0 ? '?' : '&')
                .Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
        }

        return text.ToString();
    }
}

/// <summary>One HTTP call: method, path, query, body and whether a POST is safe to repeat.</summary>
internal sealed class Request
{
    internal Request(HttpMethod method, string path)
    {
        Method = method;
        Path = path;
    }

    internal HttpMethod Method { get; }

    internal string Path { get; }

    internal List<KeyValuePair<string, string>> Query { get; } = new();

    internal List<KeyValuePair<string, string>> Headers { get; } = new();

    internal object? Body { get; init; }

    /// <summary>Bytes sent exactly as given (a signed body), instead of <see cref="Body"/>.</summary>
    internal byte[]? RawBody { get; init; }

    /// <summary>A POST Niru guarantees is safe to repeat; ignored for GET, PUT and DELETE.</summary>
    internal bool Idempotent { get; init; }

    /// <summary>Add a query parameter unless <paramref name="value"/> is null.</summary>
    internal Request With(string name, object? value)
    {
        var text = value switch
        {
            null => null,
            string s => s,
            bool b => b ? "true" : "false",
            DateTimeOffset when_ => when_.ToString("O", CultureInfo.InvariantCulture),
            DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };
        if (text is not null)
        {
            Query.Add(new KeyValuePair<string, string>(name, text));
        }

        return this;
    }

    /// <summary>A path segment, percent-encoded (a <c>/</c> included).</summary>
    internal static string Segment(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        return Uri.EscapeDataString(value);
    }
}
