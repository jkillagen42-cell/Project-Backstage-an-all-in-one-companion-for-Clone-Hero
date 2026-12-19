using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Backstage.Core;

/// <summary>
/// One shared request pace for Chorus Encore: at least <paramref name="minInterval"/> between
/// requests (default 1 s, which is 30 requests per 30 s, well below the 50/30 s limit).
/// </summary>
public sealed class RateLimiter
{
    private readonly TimeSpan _minInterval;
    private readonly Func<DateTimeOffset> _clock;
    private DateTimeOffset _nextAllowed = DateTimeOffset.MinValue;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public RateLimiter(TimeSpan? minInterval = null, Func<DateTimeOffset>? clock = null)
    {
        _minInterval = minInterval ?? TimeSpan.FromSeconds(1);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public TimeSpan MinInterval => _minInterval;

    /// <summary>Wait until the next request slot, then reserve it.</summary>
    public async Task WaitAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _clock();
            var wait = _nextAllowed - now;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, ct).ConfigureAwait(false);
                now = _clock();
            }
            _nextAllowed = now + _minInterval;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Block all requests for the given duration (for example after a 429).</summary>
    public async Task BackoffAsync(TimeSpan duration, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var target = _clock() + duration;
            if (target > _nextAllowed) _nextAllowed = target;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>How long until the next request may be sent.</summary>
    public TimeSpan Remaining
    {
        get
        {
            var d = _nextAllowed - _clock();
            return d > TimeSpan.Zero ? d : TimeSpan.Zero;
        }
    }
}

/// <summary>Error raised for a Chorus Encore API failure, with a stable kind for the CLI and UI.</summary>
public sealed class ChorusException : Exception
{
    public ChorusErrorKind Kind { get; }
    public HttpStatusCode? StatusCode { get; }
    public IReadOnlyList<string>? Problems { get; }

    public ChorusException(ChorusErrorKind kind, string message, HttpStatusCode? status = null, IReadOnlyList<string>? problems = null)
        : base(message)
    {
        Kind = kind;
        StatusCode = status;
        Problems = problems;
    }
}

public enum ChorusErrorKind
{
    BadRequest,
    RateLimited,
    BackendBusy,
    SearchTooLong,
    ServerError,
    Network,
    InvalidResponse,
}

/// <summary>
/// Chorus Encore API v1 client. One search in flight at a time; respects the shared rate limiter.
/// </summary>
public sealed class ChorusClient : IDisposable
{
    public const string DefaultBaseUrl = "https://api.enchor.us/v1/";
    public static readonly TimeSpan DefaultBackoff = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly RateLimiter _limiter;
    private readonly Func<TimeSpan, Task> _delay;
    private readonly SemaphoreSlim _searchGate = new(1, 1);
    private readonly bool _ownsHttp;

    public ChorusClient(HttpClient? http = null, RateLimiter? limiter = null, Func<TimeSpan, Task>? delay = null)
    {
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { BaseAddress = new Uri(DefaultBaseUrl), Timeout = TimeSpan.FromSeconds(30) };
        _limiter = limiter ?? new RateLimiter();
        _delay = delay ?? (t => Task.Delay(t));
    }

    /// <summary>General search: POST /v1/search with "source":"api".</summary>
    public async Task<SearchResponse> SearchAsync(string text, int page = 1, int perPage = 10, string? instrument = null, string? difficulty = null, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object?>
        {
            ["search"] = string.IsNullOrWhiteSpace(text) ? "*" : text.Trim(),
            ["page"] = Math.Max(1, page),
            ["per_page"] = Math.Clamp(perPage, 1, 250),
            ["source"] = "api",
        };
        if (!string.IsNullOrWhiteSpace(instrument)) body["instrument"] = instrument;
        if (!string.IsNullOrWhiteSpace(difficulty)) body["difficulty"] = difficulty;
        return await PostAsync("search", body, ct).ConfigureAwait(false);
    }

    /// <summary>Advanced search: POST /v1/search/advanced with "source":"api".</summary>
    public async Task<SearchResponse> SearchAdvancedAsync(IDictionary<string, object?> fields, int page = 1, int perPage = 10, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object?>(fields)
        {
            ["page"] = Math.Max(1, page),
            ["per_page"] = Math.Clamp(perPage, 1, 250),
            ["source"] = "api",
        };
        return await PostAsync("search/advanced", body, ct).ConfigureAwait(false);
    }

    private async Task<SearchResponse> PostAsync(string path, Dictionary<string, object?> body, CancellationToken ct)
    {
        await _searchGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var json = JsonSerializer.Serialize(body);
            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

            int attempt = 0; // 503 retries only
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                await _limiter.WaitAsync(ct).ConfigureAwait(false);

                HttpResponseMessage response;
                try
                {
                    response = await _http.PostAsync(path, content, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new ChorusException(ChorusErrorKind.Network, "Could not reach Chorus Encore: " + ex.Message);
                }

                using (response)
                {
                    var status = (int)response.StatusCode;
                    if (status == 200 || status == 201)
                    {
                        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        return ParseResponse(text);
                    }

                    if (status == 400)
                    {
                        var problems = await ReadProblemsAsync(response, ct).ConfigureAwait(false);
                        var msg = problems.Count > 0 ? "Invalid search: " + string.Join("; ", problems) : "Invalid search request (HTTP 400).";
                        throw new ChorusException(ChorusErrorKind.BadRequest, msg, response.StatusCode, problems);
                    }

                    if (status == 429)
                    {
                        var wait = ComputeBackoff(response, DefaultBackoff);
                        await _limiter.BackoffAsync(wait, ct).ConfigureAwait(false);
                        throw new ChorusException(ChorusErrorKind.RateLimited,
                            $"Rate limited by Chorus Encore. Wait {(int)wait.TotalSeconds} s before trying again.", response.StatusCode);
                    }

                    if (status == 503)
                    {
                        var serverWait = ComputeBackoff(response, TimeSpan.FromSeconds(5));
                        attempt++;
                        var scaledTicks = Math.Min(serverWait.Ticks * (long)attempt, TimeSpan.FromMinutes(10).Ticks);
                        var wait = TimeSpan.FromTicks(scaledTicks);
                        await _limiter.BackoffAsync(wait, ct).ConfigureAwait(false);
                        if (attempt <= 2)
                        {
                            await _delay(wait).ConfigureAwait(false);
                            ct.ThrowIfCancellationRequested();
                            continue;
                        }
                        throw new ChorusException(ChorusErrorKind.BackendBusy,
                            $"Chorus Encore is busy. Wait {(int)wait.TotalSeconds} s before trying again.", response.StatusCode);
                    }

                    if (status == 504)
                    {
                        // Never resend the same query: the server already spent its time budget on it.
                        throw new ChorusException(ChorusErrorKind.SearchTooLong,
                            "The search took too long on Chorus Encore. Narrow the search (fewer terms or stricter filters) and try again.", response.StatusCode);
                    }

                    throw new ChorusException(ChorusErrorKind.ServerError, $"Chorus Encore returned HTTP {status}.", response.StatusCode);
                }
            }
        }
        finally
        {
            _searchGate.Release();
        }
    }

    private static SearchResponse ParseResponse(string json)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<SearchResponse>(json, JsonOptions);
            if (parsed is null) throw new JsonException("empty response");
            parsed.Data ??= new List<ChartResult>();
            return parsed;
        }
        catch (JsonException ex)
        {
            throw new ChorusException(ChorusErrorKind.InvalidResponse, "Unexpected response from Chorus Encore: " + ex.Message);
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    private TimeSpan ComputeBackoff(HttpResponseMessage response, TimeSpan fallback)
    {
        var waits = new List<TimeSpan>();
        var maxWait = TimeSpan.FromMinutes(10);
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
            waits.Add(delta);
        else if (retryAfter?.Date is { } date)
        {
            var dateWait = date - DateTimeOffset.UtcNow;
            if (dateWait > TimeSpan.Zero) waits.Add(dateWait);
        }

        var retryAfterText = response.Headers.TryGetValues("Retry-After", out var retryValues)
            ? retryValues.FirstOrDefault()
            : null;
        if (retryAfterText is not null
            && int.TryParse(retryAfterText.Trim('"'), out var seconds)
            && seconds > 0)
            waits.Add(TimeSpan.FromSeconds(seconds));

        var backoffText = response.Headers.TryGetValues("X-Search-Backoff-Ms", out var backoffValues)
            ? backoffValues.FirstOrDefault()
            : null;
        if (backoffText is not null
            && double.TryParse(backoffText, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var milliseconds)
            && double.IsFinite(milliseconds)
            && milliseconds > 0)
            waits.Add(TimeSpan.FromMilliseconds(Math.Min(milliseconds, maxWait.TotalMilliseconds)));

        var wait = waits.Count == 0 ? fallback : waits.Max();
        return wait > maxWait ? maxWait : wait;
    }

    private static async Task<List<string>> ReadProblemsAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var list = new List<string>();
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            void Collect(JsonElement el)
            {
                if (el.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in el.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString()!);
                        else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                            list.Add(m.GetString()!);
                    }
                }
                else if (el.ValueKind == JsonValueKind.String)
                {
                    list.Add(el.GetString()!);
                }
            }
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var name in new[] { "problems", "errors", "message", "messages" })
                    if (doc.RootElement.TryGetProperty(name, out var p)) Collect(p);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                Collect(doc.RootElement);
            }
        }
        catch
        {
            // Body was not JSON; the status code message is enough.
        }
        return list;
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
        _searchGate.Dispose();
    }
}
