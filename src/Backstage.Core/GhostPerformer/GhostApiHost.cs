using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Backstage.Core.GhostPerformer;

public sealed record GhostMidiIntent(
    string DeviceId,
    PerformanceAction Action,
    bool Pressed,
    double Value,
    ControlDomain Domain,
    bool IsContinuous = false);

public sealed record GhostMidiIntentDecision(bool Accepted, string Reason, MidiActionEvent? Event);

public sealed record GhostApiEvent(string Type, string Json);

/// <summary>
/// Loopback-only Ghost Performer HTTP host (ghost/v1). It binds 127.0.0.1 only, writes a random
/// per-run token to a user-owned file and requires the token on every request. It exposes state,
/// a server-sent event stream, clock anchors, route claims and MIDI intents. No external network
/// call is made. The session starts simulated and unverified until a real capture adapter exists.
/// </summary>
public sealed class GhostApiHost : IAsyncDisposable
{
    public const string Protocol = GhostPerformanceSession.Protocol;
    public const string BindAddress = "127.0.0.1";

    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxBodyBytes = 64 * 1024;

    private static readonly JsonSerializerOptions EventOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private readonly GhostPerformanceSession _session;
    private readonly string? _tokenFilePath;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _eventLock = new();
    private readonly List<Channel<string>> _subscribers = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;
    private int _authenticatedRequests;
    private int _eventSubscribers;

    public GhostApiHost(GhostPerformanceSession session, string? token = null, string? tokenFilePath = null, int port = 0)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _tokenFilePath = string.IsNullOrWhiteSpace(tokenFilePath) ? null : tokenFilePath;
        Token = string.IsNullOrWhiteSpace(token) ? NewToken() : token.Trim();
        Port = port;
    }

    public string Token { get; }

    public int Port { get; private set; }

    public string? TokenFilePath => _tokenFilePath;

    public bool IsRunning => _listener is not null;

    /// <summary>Authorized requests served so far. Used to detect a local client (never exposes the token).</summary>
    public int AuthenticatedRequestCount => Volatile.Read(ref _authenticatedRequests);

    /// <summary>Event-stream clients subscribed right now (an authenticated SSE connection).</summary>
    public int EventSubscriberCount => Volatile.Read(ref _eventSubscribers);

    public string BaseUrl => "http://" + BindAddress + ":" + Port;

    /// <summary>Raised for each event written to the event stream (for local UI logs).</summary>
    public event Action<GhostApiEvent>? EventPublished;

    public void Start()
    {
        if (_listener is not null) return;
        var listener = new TcpListener(IPAddress.Loopback, Port);
        listener.Start();
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        WriteTokenFile();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _stop.Token));
    }

    public async Task StopAsync()
    {
        if (_listener is null) return;
        _stop.Cancel();
        _listener.Stop();
        _listener = null;
        if (_acceptLoop is not null)
        {
            try { await _acceptLoop; } catch { }
            _acceptLoop = null;
        }
        lock (_eventLock)
        {
            foreach (var subscriber in _subscribers) subscriber.Writer.TryComplete();
            _subscribers.Clear();
        }
        DeleteTokenFile();
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    /// <summary>Writes an event to every connected event-stream client.</summary>
    public void Publish(string type, object payload)
    {
        var json = payload is string text ? text : JsonSerializer.Serialize(payload, EventOptions);
        var message = FormatEvent(type, json);
        lock (_eventLock)
        {
            foreach (var subscriber in _subscribers) subscriber.Writer.TryWrite(message);
        }
        EventPublished?.Invoke(new GhostApiEvent(type, json));
    }

    private static string NewToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    private void WriteTokenFile()
    {
        if (_tokenFilePath is null) return;
        var dir = Path.GetDirectoryName(Path.GetFullPath(_tokenFilePath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(_tokenFilePath, Token, new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
        {
            try { File.SetUnixFileMode(_tokenFilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }
    }

    private void DeleteTokenFile()
    {
        if (_tokenFilePath is null) return;
        try { if (File.Exists(_tokenFilePath)) File.Delete(_tokenFilePath); } catch { }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { if (ct.IsCancellationRequested) break; continue; }
            _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                var request = await ReadRequestAsync(stream, ct);
                if (request is null)
                {
                    await WriteJsonAsync(stream, 400, Error("Bad request."), ct);
                    return;
                }
                if (!IsAuthorized(request))
                {
                    await WriteJsonAsync(stream, 401, Error("A valid per-run token is required: Authorization: Bearer <token> or X-Ghost-Token."), ct);
                    return;
                }
                Interlocked.Increment(ref _authenticatedRequests);
                await RouteAsync(request, stream, ct);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (SocketException) { }
        }
    }

    private bool IsAuthorized(HttpRequest request)
    {
        string? supplied = null;
        if (request.Headers.TryGetValue("authorization", out var authorization)
            && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            supplied = authorization["Bearer ".Length..].Trim();
        }
        else if (request.Headers.TryGetValue("x-ghost-token", out var header))
        {
            supplied = header.Trim();
        }
        if (string.IsNullOrWhiteSpace(supplied)) return false;
        var a = Encoding.UTF8.GetBytes(supplied);
        var b = Encoding.UTF8.GetBytes(Token);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private async Task RouteAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        switch (request.Path)
        {
            case "/ghost/v1/state":
                if (request.Method != "GET") { await WriteJsonAsync(stream, 405, Error("Use GET."), ct); return; }
                await WriteJsonAsync(stream, 200, GhostApiCodec.Serialize(_session.Snapshot(QueryValue(request.Query, "output"))), ct);
                return;

            case "/ghost/v1/events":
                if (request.Method != "GET") { await WriteJsonAsync(stream, 405, Error("Use GET."), ct); return; }
                await StreamEventsAsync(request, stream, ct);
                return;

            case "/ghost/v1/clock/anchor":
                if (request.Method != "POST") { await WriteJsonAsync(stream, 405, Error("Use POST."), ct); return; }
                await HandleAnchorAsync(request, stream, ct);
                return;

            case "/ghost/v1/route/claim":
                if (request.Method != "POST") { await WriteJsonAsync(stream, 405, Error("Use POST."), ct); return; }
                await HandleRouteClaimAsync(request, stream, ct);
                return;

            case "/ghost/v1/midi/intent":
                if (request.Method != "POST") { await WriteJsonAsync(stream, 405, Error("Use POST."), ct); return; }
                await HandleMidiIntentAsync(request, stream, ct);
                return;

            default:
                await WriteJsonAsync(stream, 404, Error("Unknown ghost/v1 endpoint."), ct);
                return;
        }
    }

    private async Task HandleAnchorAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        try
        {
            using var document = JsonDocument.Parse(request.Body);
            var root = document.RootElement;
            if (!TryGetDouble(root, "positionMs", out var positionMs)
                || !TryGetDouble(root, "confidence", out var confidence)
                || !root.TryGetProperty("source", out var sourceElement)
                || sourceElement.ValueKind != JsonValueKind.String
                || !Enum.TryParse<SyncSource>(sourceElement.GetString(), true, out var source))
            {
                await WriteJsonAsync(stream, 400, Error("positionMs, source and confidence are required."), ct);
                return;
            }
            double? monotonicMs = null;
            if (root.TryGetProperty("monotonicMs", out var mono) && mono.ValueKind != JsonValueKind.Null)
            {
                if (!TryGetDouble(root, "monotonicMs", out var value))
                {
                    await WriteJsonAsync(stream, 400, Error("monotonicMs must be a number."), ct);
                    return;
                }
                monotonicMs = value;
            }
            if (!_session.Anchor(positionMs, source, confidence, monotonicMs))
            {
                await WriteJsonAsync(stream, 400, Error("Anchor rejected. Check the source, confidence and position."), ct);
                return;
            }
            var snapshot = _session.Snapshot();
            Publish("clock", snapshot);
            await WriteJsonAsync(stream, 200, GhostApiCodec.Serialize(snapshot), ct);
        }
        catch (JsonException)
        {
            await WriteJsonAsync(stream, 400, Error("Body is not valid JSON."), ct);
        }
    }

    private async Task HandleRouteClaimAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        try
        {
            using var document = JsonDocument.Parse(request.Body);
            var root = document.RootElement;
            if (!root.TryGetProperty("owner", out var ownerElement) || ownerElement.ValueKind != JsonValueKind.String
                || !Enum.TryParse<AudioOwner>(ownerElement.GetString(), true, out var owner)
                || !root.TryGetProperty("outputDeviceId", out var outputElement) || outputElement.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(outputElement.GetString()))
            {
                await WriteJsonAsync(stream, 400, Error("owner and outputDeviceId are required."), ct);
                return;
            }
            string? input = null;
            if (root.TryGetProperty("inputDeviceId", out var inputElement) && inputElement.ValueKind == JsonValueKind.String)
                input = inputElement.GetString();
            TryGetDouble(root, "peakLevel", out var peak);
            var claim = new AudioRouteClaim(
                owner,
                outputElement.GetString()!.Trim(),
                input,
                GetBool(root, "isPlaying"),
                GetBool(root, "isCapturing"),
                double.IsFinite(peak) ? Math.Max(0, peak) : 0);
            var decision = _session.ClaimRoute(claim);
            Publish("route", decision);
            await WriteJsonAsync(stream, 200, JsonSerializer.Serialize(decision, EventOptions), ct);
        }
        catch (JsonException)
        {
            await WriteJsonAsync(stream, 400, Error("Body is not valid JSON."), ct);
        }
    }

    private async Task HandleMidiIntentAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        try
        {
            using var document = JsonDocument.Parse(request.Body);
            var root = document.RootElement;
            if (!root.TryGetProperty("action", out var actionElement) || actionElement.ValueKind != JsonValueKind.String
                || !Enum.TryParse<PerformanceAction>(actionElement.GetString(), true, out var action))
            {
                await WriteJsonAsync(stream, 400, Error("action is required."), ct);
                return;
            }
            var deviceId = root.TryGetProperty("deviceId", out var deviceElement) && deviceElement.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(deviceElement.GetString()) ? deviceElement.GetString()!.Trim() : "ghost-api";
            var pressed = true;
            if (root.TryGetProperty("pressed", out var pressedElement) && pressedElement.ValueKind == JsonValueKind.False)
                pressed = false;
            var domain = ControlDomain.LivePerformance;
            if (root.TryGetProperty("domain", out var domainElement) && domainElement.ValueKind == JsonValueKind.String
                && Enum.TryParse<ControlDomain>(domainElement.GetString(), true, out var parsedDomain))
                domain = parsedDomain;
            var isContinuous = GetBool(root, "isContinuous");
            if (!TryGetDouble(root, "value", out var value)) value = pressed ? 1 : 0;
            if (!double.IsFinite(value) || value < 0 || value > 1)
            {
                await WriteJsonAsync(stream, 400, Error("value must be between 0 and 1."), ct);
                return;
            }

            var decision = SubmitIntent(new GhostMidiIntent(deviceId, action, pressed, value, domain, isContinuous));
            await WriteJsonAsync(stream, 200, JsonSerializer.Serialize(decision, EventOptions), ct);
        }
        catch (JsonException)
        {
            await WriteJsonAsync(stream, 400, Error("Body is not valid JSON."), ct);
        }
    }

    /// <summary>
    /// Routes one remote MIDI intent. It is accepted only when a MIDI device is connected (and the
    /// named device is that device or the generic ghost-api id). Accepted intents are published as
    /// virtual MIDI action events for the connected session.
    /// </summary>
    public GhostMidiIntentDecision SubmitIntent(GhostMidiIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        if (!Enum.IsDefined(intent.Action) || !double.IsFinite(intent.Value) || intent.Value < 0 || intent.Value > 1)
            return new GhostMidiIntentDecision(false, "Invalid action or value.", null);

        var devices = _session.Midi.Devices.Connected;
        var device = devices.FirstOrDefault(d => string.Equals(d.Id, intent.DeviceId, StringComparison.Ordinal));
        GhostMidiIntentDecision decision;
        if (device is null && devices.Count == 0)
        {
            decision = new GhostMidiIntentDecision(false, "No MIDI device is connected, so the host did not route the intent.", null);
        }
        else if (device is null && intent.DeviceId != "ghost-api")
        {
            decision = new GhostMidiIntentDecision(false, "The named MIDI device is not connected, so the host did not route the intent.", null);
        }
        else
        {
            var actionEvent = new MidiActionEvent(
                intent.DeviceId,
                intent.Action,
                intent.Domain,
                intent.Pressed ? intent.Value : 0,
                intent.Pressed,
                intent.IsContinuous,
                "ghost-api",
                Environment.TickCount64,
                true);
            decision = new GhostMidiIntentDecision(true, "Accepted. The host created a virtual MIDI action event for the connected MIDI session.", actionEvent);
        }
        Publish("midi", decision);
        return decision;
    }

    private async Task StreamEventsAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        var headers =
            "HTTP/1.1 200 OK\r\n"
            + "Content-Type: text/event-stream; charset=utf-8\r\n"
            + "Cache-Control: no-cache\r\n"
            + "Connection: keep-alive\r\n"
            + "X-Ghost-Protocol: " + Protocol + "\r\n\r\n";
        await stream.WriteAsync(Encoding.UTF8.GetBytes(headers), ct);
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        lock (_eventLock) _subscribers.Add(channel);
        Interlocked.Increment(ref _eventSubscribers);
        try
        {
            var output = QueryValue(request.Query, "output");
            var initialJson = JsonSerializer.Serialize(_session.Snapshot(output), EventOptions);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(FormatEvent("state", initialJson)), ct);
            await stream.FlushAsync(ct);

            while (!ct.IsCancellationRequested)
            {
                string? message;
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    // Short keep-alive lets a closed client be noticed within about two seconds.
                    timeout.CancelAfter(TimeSpan.FromSeconds(2));
                    try { message = await channel.Reader.ReadAsync(timeout.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        await stream.WriteAsync(Encoding.UTF8.GetBytes(": keep-alive\n\n"), ct);
                        await stream.FlushAsync(ct);
                        continue;
                    }
                    catch (ChannelClosedException) { break; }
                }
                if (message is null) break;
                await stream.WriteAsync(Encoding.UTF8.GetBytes(message), ct);
                await stream.FlushAsync(ct);
            }
        }
        catch (IOException) { }
        catch (SocketException) { }
        catch (OperationCanceledException) { }
        finally
        {
            lock (_eventLock) _subscribers.Remove(channel);
            Interlocked.Decrement(ref _eventSubscribers);
            channel.Writer.TryComplete();
        }
    }

    private static string FormatEvent(string type, string json)
    {
        var singleLine = json.Replace("\r", "").Replace("\n", "");
        return "event: " + type + "\ndata: " + singleLine + "\n\n";
    }

    private static async Task WriteJsonAsync(NetworkStream stream, int status, string json, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var reason = status switch
        {
            200 => "OK",
            400 => "Bad Request",
            401 => "Unauthorized",
            404 => "Not Found",
            405 => "Method Not Allowed",
            _ => "Error",
        };
        var head =
            "HTTP/1.1 " + status + " " + reason + "\r\n"
            + "Content-Type: application/json; charset=utf-8\r\n"
            + "Content-Length: " + body.Length + "\r\n"
            + "Connection: close\r\n"
            + "X-Ghost-Protocol: " + Protocol + "\r\n\r\n";
        await stream.WriteAsync(Encoding.UTF8.GetBytes(head), ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    private static string Error(string message) =>
        JsonSerializer.Serialize(new { error = message }, EventOptions);

    private sealed record HttpRequest(
        string Method,
        string Path,
        string Query,
        Dictionary<string, string> Headers,
        byte[] Body);

    private static async Task<HttpRequest?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var headerBytes = new List<byte>(512);
        var one = new byte[1];
        int headerEnd = -1;
        while (headerBytes.Count < MaxHeaderBytes)
        {
            int read = await stream.ReadAsync(one.AsMemory(0, 1), ct);
            if (read == 0) return null;
            headerBytes.Add(one[0]);
            if (headerBytes.Count >= 4
                && headerBytes[^4] == (byte)'\r' && headerBytes[^3] == (byte)'\n'
                && headerBytes[^2] == (byte)'\r' && headerBytes[^1] == (byte)'\n')
            {
                headerEnd = headerBytes.Count;
                break;
            }
        }
        if (headerEnd < 0) return null;

        var headerText = Encoding.ASCII.GetString(headerBytes.ToArray(), 0, headerEnd);
        var lines = headerText.Split("\r\n");
        if (lines.Length == 0) return null;
        var requestLine = lines[0].Split(' ');
        if (requestLine.Length < 3) return null;
        var method = requestLine[0].ToUpperInvariant();
        var target = requestLine[1];
        var path = target;
        var query = "";
        var q = target.IndexOf('?');
        if (q >= 0)
        {
            path = target[..q];
            query = target[(q + 1)..];
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0) continue;
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        int contentLength = 0;
        if (headers.TryGetValue("content-length", out var lengthText))
        {
            if (!int.TryParse(lengthText, out contentLength) || contentLength < 0 || contentLength > MaxBodyBytes)
                return null;
        }
        var body = new byte[contentLength];
        int offset = 0;
        while (offset < contentLength)
        {
            int read = await stream.ReadAsync(body.AsMemory(offset, contentLength - offset), ct);
            if (read <= 0) return null;
            offset += read;
        }
        return new HttpRequest(method, path, query, headers, body);
    }

    private static string? QueryValue(string query, string key)
    {
        if (string.IsNullOrEmpty(query)) return null;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var name = eq < 0 ? pair : pair[..eq];
            if (!string.Equals(Uri.UnescapeDataString(name), key, StringComparison.OrdinalIgnoreCase)) continue;
            if (eq < 0) return "";
            return Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
        }
        return null;
    }

    private static bool TryGetDouble(JsonElement root, string name, out double value)
    {
        value = 0;
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number) return false;
        return element.TryGetDouble(out value) && double.IsFinite(value);
    }

    private static bool GetBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.True;
}

public sealed record GhostSseEvent(string Type, string Data);

/// <summary>Official links used by the Ghost Performer screen. No source is shared with Pocket Remix.</summary>
public static class GhostPerformanceLinks
{
    public const string PocketRemixStudioPwa = "https://jkillagen42-cell.github.io/pocket-remix-studio-app/";
}

/// <summary>
/// Small loopback client for the documented ghost/v1 API. It sends the per-run token and is used by
/// the contract tests. No external endpoint is called.
/// </summary>
public sealed class GhostApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public GhostApiClient(string baseUrl, string token, HttpClient? httpClient = null)
    {
        BaseUrl = (baseUrl ?? "").TrimEnd('/');
        Token = token ?? "";
        _ownsHttp = httpClient is null;
        _http = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.Remove("X-Ghost-Token");
        _http.DefaultRequestHeaders.Add("X-Ghost-Token", Token);
    }

    public string BaseUrl { get; }

    public string Token { get; }

    public async Task<GhostStateSnapshot> GetStateAsync(CancellationToken ct = default)
    {
        using var cts = LinkTimeout(ct);
        var json = await _http.GetStringAsync(BaseUrl + "/ghost/v1/state", cts.Token);
        return JsonSerializer.Deserialize<GhostStateSnapshot>(json, GhostApiCodec.Options)
            ?? throw new InvalidDataException("The ghost/v1 state response is empty.");
    }

    public async Task<bool> AnchorAsync(double positionMs, SyncSource source, double confidence, double? monotonicMs = null, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["positionMs"] = positionMs,
            ["source"] = source,
            ["confidence"] = confidence,
        };
        if (monotonicMs is not null) payload["monotonicMs"] = monotonicMs;
        using var content = new StringContent(JsonSerializer.Serialize(payload, GhostApiCodec.Options), Encoding.UTF8, "application/json");
        using var cts = LinkTimeout(ct);
        using var response = await _http.PostAsync(BaseUrl + "/ghost/v1/clock/anchor", content, cts.Token);
        return response.IsSuccessStatusCode;
    }

    public async Task<AudioRouteDecision> ClaimRouteAsync(AudioRouteClaim claim, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(new
        {
            owner = claim.Owner,
            outputDeviceId = claim.OutputDeviceId,
            inputDeviceId = claim.InputDeviceId,
            isPlaying = claim.IsPlaying,
            isCapturing = claim.IsCapturing,
            peakLevel = claim.PeakLevel,
        }, GhostApiCodec.Options);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var cts = LinkTimeout(ct);
        using var response = await _http.PostAsync(BaseUrl + "/ghost/v1/route/claim", content, cts.Token);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(cts.Token);
        return JsonSerializer.Deserialize<AudioRouteDecision>(text, GhostApiCodec.Options)
            ?? throw new InvalidDataException("The ghost/v1 route response is empty.");
    }

    public async Task<GhostMidiIntentDecision> SendMidiIntentAsync(GhostMidiIntent intent, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(new
        {
            deviceId = intent.DeviceId,
            action = intent.Action,
            pressed = intent.Pressed,
            value = intent.Value,
            domain = intent.Domain,
            isContinuous = intent.IsContinuous,
        }, GhostApiCodec.Options);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var cts = LinkTimeout(ct);
        using var response = await _http.PostAsync(BaseUrl + "/ghost/v1/midi/intent", content, cts.Token);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(cts.Token);
        return JsonSerializer.Deserialize<GhostMidiIntentDecision>(text, GhostApiCodec.Options)
            ?? throw new InvalidDataException("The ghost/v1 intent response is empty.");
    }

    /// <summary>Reads server-sent events until the token is cancelled or the stream ends.</summary>
    public async IAsyncEnumerable<GhostSseEvent> ReadEventsAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + "/ghost/v1/events");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string? type = null;
        var data = new StringBuilder();
        while (!ct.IsCancellationRequested)
        {
            string? line;
            try { line = await reader.ReadLineAsync(ct); }
            catch (IOException) { break; }
            if (line is null) yield break;
            if (line.Length == 0)
            {
                if (data.Length > 0)
                {
                    yield return new GhostSseEvent(type ?? "message", data.ToString());
                    type = null;
                    data.Clear();
                }
                continue;
            }
            if (line.StartsWith("event:", StringComparison.Ordinal))
                type = line["event:".Length..].Trim();
            else if (line.StartsWith("data:", StringComparison.Ordinal))
                data.Append(line["data:".Length..].Trim());
        }
    }

    private static CancellationTokenSource LinkTimeout(CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        return cts;
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
