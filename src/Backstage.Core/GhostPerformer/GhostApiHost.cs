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
    private readonly IGhostPerformanceBridge? _performanceBridge;
    private readonly string? _tokenFilePath;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _eventLock = new();
    private readonly List<Channel<string>> _subscribers = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;
    private int _authenticatedRequests;
    private int _eventSubscribers;
    private bool _performanceSubscribed;

    public GhostApiHost(GhostPerformanceSession session, string? token = null, string? tokenFilePath = null, int port = 0,
        IGhostPerformanceBridge? performanceBridge = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _performanceBridge = performanceBridge;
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
        if (!_performanceSubscribed)
        {
            _session.PerformanceChanged += OnPerformanceChanged;
            _performanceSubscribed = true;
        }
        WriteTokenFile();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _stop.Token));
    }

    private void OnPerformanceChanged(GhostPerformanceState state) => Publish("performance", state);

    public async Task StopAsync()
    {
        if (_performanceSubscribed)
        {
            _session.PerformanceChanged -= OnPerformanceChanged;
            _performanceSubscribed = false;
        }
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
                // Browser and Electron renderers (prs://app, loopback test pages) send a CORS
                // preflight before requests that carry X-Ghost-Token. Preflights never carry the
                // token and receive no data; every real route still requires the per-run token.
                if (request.Method == "OPTIONS")
                {
                    await WritePreflightAsync(stream, ct);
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

            case "/ghost/v1/perform/song":
                if (request.Method != "GET") { await WriteJsonAsync(stream, 405, Error("Use GET."), ct); return; }
                await HandlePerformSongAsync(stream, ct);
                return;

            case "/ghost/v1/perform/candidates":
                if (request.Method != "GET") { await WriteJsonAsync(stream, 405, Error("Use GET."), ct); return; }
                await WriteJsonAsync(stream, 200, JsonSerializer.Serialize(_performanceBridge?.ListCandidates() ?? Array.Empty<GhostSongCandidate>(), EventOptions), ct);
                return;

            case "/ghost/v1/perform/select":
                if (request.Method != "POST") { await WriteJsonAsync(stream, 405, Error("Use POST."), ct); return; }
                await HandlePerformSelectAsync(request, stream, ct);
                return;

            case "/ghost/v1/perform/routing-mode":
                if (request.Method != "POST") { await WriteJsonAsync(stream, 405, Error("Use POST."), ct); return; }
                await HandleRoutingModeAsync(request, stream, ct);
                return;

            case "/ghost/v1/perform/transport":
                if (request.Method != "POST") { await WriteJsonAsync(stream, 405, Error("Use POST."), ct); return; }
                await HandleTransportAsync(request, stream, ct);
                return;

            default:
                if (request.Path.StartsWith("/ghost/v1/perform/audio/", StringComparison.Ordinal))
                {
                    if (request.Method != "GET") { await WriteJsonAsync(stream, 405, Error("Use GET."), ct); return; }
                    await HandlePerformAudioAsync(request, stream, ct);
                    return;
                }
                await WriteJsonAsync(stream, 404, Error("Unknown ghost/v1 endpoint."), ct);
                return;
        }
    }

    private async Task HandlePerformSongAsync(NetworkStream stream, CancellationToken ct)
    {
        var song = _performanceBridge?.CurrentSong;
        if (song is null)
        {
            await WriteJsonAsync(stream, 404, Error("No Clone Hero song is prepared."), ct);
            return;
        }
        await WriteJsonAsync(stream, 200, JsonSerializer.Serialize(song, EventOptions), ct);
    }

    private async Task HandlePerformSelectAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        if (_performanceBridge is null)
        {
            await WriteJsonAsync(stream, 404, Error("No song bridge is active in this Backstage session."), ct);
            return;
        }
        try
        {
            using var document = JsonDocument.Parse(request.Body);
            var root = document.RootElement;
            if (!root.TryGetProperty("songId", out var idElement) || idElement.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(idElement.GetString()))
            {
                await WriteJsonAsync(stream, 400, Error("songId is required."), ct);
                return;
            }
            var selection = await _performanceBridge.SelectSongAsync(idElement.GetString()!.Trim(), ct);
            if (!selection.Ok || selection.Song is null)
            {
                await WriteJsonAsync(stream, 404, Error(selection.Detail), ct);
                return;
            }
            await WriteJsonAsync(stream, 200, JsonSerializer.Serialize(selection.Song, EventOptions), ct);
        }
        catch (JsonException)
        {
            await WriteJsonAsync(stream, 400, Error("Body is not valid JSON."), ct);
        }
    }

    private async Task HandlePerformAudioAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        const string prefix = "/ghost/v1/perform/audio/";
        var tail = request.Path[prefix.Length..];
        var segments = tail.Split('/');
        if (segments.Length != 2 || segments[0].Length == 0 || segments[1].Length == 0 || _performanceBridge is null)
        {
            await WriteJsonAsync(stream, 404, Error("The requested prepared stem was not found."), ct);
            return;
        }
        string songId, stemId;
        try
        {
            songId = Uri.UnescapeDataString(segments[0]);
            stemId = Uri.UnescapeDataString(segments[1]);
        }
        catch (UriFormatException)
        {
            await WriteJsonAsync(stream, 400, Error("The audio path is not valid."), ct);
            return;
        }
        if (songId.Contains('/') || songId.Contains('\\') || stemId.Contains('/') || stemId.Contains('\\'))
        {
            await WriteJsonAsync(stream, 400, Error("The audio path is not valid."), ct);
            return;
        }
        var content = await _performanceBridge.OpenStemAsync(songId, stemId, ct);
        if (content is null || content.Length <= 0)
        {
            content?.Stream.Dispose();
            await WriteJsonAsync(stream, 404, Error("The requested prepared stem was not found."), ct);
            return;
        }
        try
        {
            var head =
                "HTTP/1.1 200 OK\r\n"
                + "Content-Type: " + content.ContentType + "\r\n"
                + "Content-Length: " + content.Length + "\r\n"
                + "Cache-Control: no-store\r\n"
                + "Access-Control-Allow-Origin: *\r\n"
                + "Connection: close\r\n"
                + "X-Ghost-Protocol: " + Protocol + "\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
            var buffer = new byte[64 * 1024];
            long remaining = content.Length;
            while (remaining > 0)
            {
                int want = (int)Math.Min(buffer.Length, remaining);
                int read = await content.Stream.ReadAsync(buffer.AsMemory(0, want), ct);
                if (read <= 0) break;
                await stream.WriteAsync(buffer.AsMemory(0, read), ct);
                remaining -= read;
            }
            await stream.FlushAsync(ct);
        }
        finally
        {
            content.Stream.Dispose();
        }
    }

    private async Task HandleRoutingModeAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        try
        {
            using var document = JsonDocument.Parse(request.Body);
            var root = document.RootElement;
            if (!root.TryGetProperty("mode", out var modeElement) || modeElement.ValueKind != JsonValueKind.String
                || !TryParseRoutingMode(modeElement.GetString(), out var mode))
            {
                await WriteJsonAsync(stream, 400, Error("mode must be NormalCloneHero, LiveRemixPerformance or Monitoring."), ct);
                return;
            }
            if (_performanceBridge is not null) _performanceBridge.UpdateRoutingMode(mode);
            else _session.SetRoutingMode(mode);
            await WriteJsonAsync(stream, 200, JsonSerializer.Serialize(_session.Performance, EventOptions), ct);
        }
        catch (JsonException)
        {
            await WriteJsonAsync(stream, 400, Error("Body is not valid JSON."), ct);
        }
    }

    private static bool TryParseRoutingMode(string? text, out PerformanceRoutingMode mode)
    {
        mode = PerformanceRoutingMode.NormalCloneHero;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var value = text.Trim();
        if (Enum.TryParse<PerformanceRoutingMode>(value, true, out mode)) return true;
        switch (value.Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant())
        {
            case "normal":
            case "normalclonehero": mode = PerformanceRoutingMode.NormalCloneHero; return true;
            case "live":
            case "liveremix":
            case "liveremixperformance": mode = PerformanceRoutingMode.LiveRemixPerformance; return true;
            case "monitor":
            case "monitoring": mode = PerformanceRoutingMode.Monitoring; return true;
            default: return false;
        }
    }

    private async Task HandleTransportAsync(HttpRequest request, NetworkStream stream, CancellationToken ct)
    {
        try
        {
            using var document = JsonDocument.Parse(request.Body);
            var root = document.RootElement;
            if (!TryGetDouble(root, "positionMs", out var positionMs) || !TryGetDouble(root, "durationMs", out var durationMs))
            {
                await WriteJsonAsync(stream, 400, Error("positionMs and durationMs are required numbers."), ct);
                return;
            }
            double latency = 0;
            if (root.TryGetProperty("latencyOffsetMs", out var latencyElement) && latencyElement.ValueKind != JsonValueKind.Null
                && (!TryGetDouble(root, "latencyOffsetMs", out latency) || Math.Abs(latency) > 5000))
            {
                await WriteJsonAsync(stream, 400, Error("latencyOffsetMs must be between -5000 and 5000."), ct);
                return;
            }
            string? songId = null;
            if (root.TryGetProperty("songId", out var songElement) && songElement.ValueKind == JsonValueKind.String)
            {
                var rawSongId = songElement.GetString()!.Trim();
                if (rawSongId.Length > 128) { await WriteJsonAsync(stream, 400, Error("songId is too long."), ct); return; }
                songId = rawSongId.Length == 0 ? null : rawSongId;
            }
            var clockSource = "manual";
            if (root.TryGetProperty("clockSource", out var sourceElement) && sourceElement.ValueKind == JsonValueKind.String)
            {
                var rawSource = sourceElement.GetString()!.Trim();
                if (rawSource.Length > 40) { await WriteJsonAsync(stream, 400, Error("clockSource is too long."), ct); return; }
                if (rawSource.Length > 0) clockSource = rawSource;
            }
            var connected = GetBool(root, "connected");
            if (!root.TryGetProperty("connected", out _)) connected = true;
            var transport = new GhostPocketRemixTransport(
                connected,
                songId,
                GetBool(root, "isPlaying"),
                GetBool(root, "ended"),
                Math.Max(0, positionMs),
                Math.Max(0, durationMs),
                latency,
                clockSource,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            var state = _performanceBridge is not null ? _performanceBridge.ReportTransport(transport) : _session.ReportPocketTransport(transport);
            await WriteJsonAsync(stream, 200, JsonSerializer.Serialize(state, EventOptions), ct);
        }
        catch (JsonException)
        {
            await WriteJsonAsync(stream, 400, Error("Body is not valid JSON."), ct);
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
            + "Access-Control-Allow-Origin: *\r\n"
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
            + "Access-Control-Allow-Origin: *\r\n"
            + "Connection: close\r\n"
            + "X-Ghost-Protocol: " + Protocol + "\r\n\r\n";
        await stream.WriteAsync(Encoding.UTF8.GetBytes(head), ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task WritePreflightAsync(NetworkStream stream, CancellationToken ct)
    {
        var head =
            "HTTP/1.1 204 No Content\r\n"
            + "Access-Control-Allow-Origin: *\r\n"
            + "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n"
            + "Access-Control-Allow-Headers: X-Ghost-Token, Content-Type, Authorization\r\n"
            + "Access-Control-Allow-Private-Network: true\r\n"
            + "Access-Control-Max-Age: 600\r\n"
            + "Content-Length: 0\r\n"
            + "Connection: close\r\n"
            + "X-Ghost-Protocol: " + Protocol + "\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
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

    /// <summary>Returns the prepared Clone Hero song, or null when none is prepared (HTTP 404).</summary>
    public async Task<GhostPreparedSong?> GetPreparedSongAsync(CancellationToken ct = default)
    {
        using var cts = LinkTimeout(ct);
        using var response = await _http.GetAsync(BaseUrl + "/ghost/v1/perform/song", cts.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(cts.Token);
        return JsonSerializer.Deserialize<GhostPreparedSong>(text, GhostApiCodec.Options)
            ?? throw new InvalidDataException("The ghost/v1 song response is empty.");
    }

    public async Task<IReadOnlyList<GhostSongCandidate>> GetCandidatesAsync(CancellationToken ct = default)
    {
        using var cts = LinkTimeout(ct);
        var text = await _http.GetStringAsync(BaseUrl + "/ghost/v1/perform/candidates", cts.Token);
        return JsonSerializer.Deserialize<List<GhostSongCandidate>>(text, GhostApiCodec.Options)
            ?? new List<GhostSongCandidate>();
    }

    public async Task<GhostSongSelection> SelectSongAsync(string songId, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(new { songId }, GhostApiCodec.Options);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var cts = LinkTimeout(ct);
        using var response = await _http.PostAsync(BaseUrl + "/ghost/v1/perform/select", content, cts.Token);
        var text = await response.Content.ReadAsStringAsync(cts.Token);
        if (!response.IsSuccessStatusCode)
        {
            var detail = "Song selection failed (HTTP " + (int)response.StatusCode + ").";
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
                    detail = err.GetString() ?? detail;
            }
            catch (JsonException) { }
            return new GhostSongSelection(false, null, detail);
        }
        var song = JsonSerializer.Deserialize<GhostPreparedSong>(text, GhostApiCodec.Options);
        return song is null
            ? new GhostSongSelection(false, null, "The ghost/v1 select response was empty.")
            : new GhostSongSelection(true, song, "Selected " + song.Title + ".");
    }

    /// <summary>Downloads one prepared stem from Backstage's loopback host using the per-run token.</summary>
    public async Task<byte[]> GetStemBytesAsync(string songId, string stemId, CancellationToken ct = default)
    {
        using var cts = LinkTimeout(ct);
        var url = BaseUrl + "/ghost/v1/perform/audio/" + Uri.EscapeDataString(songId) + "/" + Uri.EscapeDataString(stemId);
        using var response = await _http.GetAsync(url, cts.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cts.Token);
    }

    public async Task<GhostPerformanceState> SetRoutingModeAsync(PerformanceRoutingMode mode, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(new { mode = mode.ToString() }, GhostApiCodec.Options);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var cts = LinkTimeout(ct);
        using var response = await _http.PostAsync(BaseUrl + "/ghost/v1/perform/routing-mode", content, cts.Token);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(cts.Token);
        return JsonSerializer.Deserialize<GhostPerformanceState>(text, GhostApiCodec.Options)
            ?? throw new InvalidDataException("The ghost/v1 routing-mode response is empty.");
    }

    public async Task<GhostPerformanceState> ReportTransportAsync(GhostPocketRemixTransport transport, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(new
        {
            connected = transport.Connected,
            songId = transport.SongId,
            isPlaying = transport.IsPlaying,
            ended = transport.Ended,
            positionMs = transport.PositionMs,
            durationMs = transport.DurationMs,
            latencyOffsetMs = transport.LatencyOffsetMs,
            clockSource = transport.ClockSource,
        }, GhostApiCodec.Options);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var cts = LinkTimeout(ct);
        using var response = await _http.PostAsync(BaseUrl + "/ghost/v1/perform/transport", content, cts.Token);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(cts.Token);
        return JsonSerializer.Deserialize<GhostPerformanceState>(text, GhostApiCodec.Options)
            ?? throw new InvalidDataException("The ghost/v1 transport response is empty.");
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
