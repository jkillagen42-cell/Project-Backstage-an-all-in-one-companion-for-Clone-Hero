using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class ChorusClientTests
{
    private const string SampleSearch = """
    {
      "found": 1, "out_of": 89000, "page": 1, "search_time_ms": 3.2,
      "data": [{
        "chartId": "abc", "md5": "0123456789abcdef0123456789abcdef", "chartHash": "test-hash",
        "name": "Test Song", "artist": "Example Artist", "album": "Example Album", "genre": "Test Genre", "year": "2020",
        "charter": "Example Charter", "song_length": 200000, "albumArtMd5": "abcdef0123456789abcdef0123456789",
        "diff_guitar": 5, "diff_bass": -1, "diff_drums": 4, "diff_keys": -1, "diff_guitarghl": -1,
        "hasVideoBackground": false, "modifiedTime": "2024-01-01T00:00:00Z",
        "notesData": {"chartIssues": [], "instruments": ["guitar"], "hasSoloSections": true}
      }]
    }
    """;

    private sealed class DelegateHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> _fn;
        public List<(HttpMethod Method, string Url, string Body)> Requests { get; } = new();
        public DelegateHandler(Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> fn) { _fn = fn; }
        public DelegateHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> fn) : this((r, b) => Task.FromResult(fn(r, b))) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests) Requests.Add((request.Method, request.RequestUri!.ToString(), body ?? ""));
            return await _fn(request, body);
        }
    }

    private static HttpResponseMessage Json(int status, string json, Action<HttpResponseMessage>? configure = null)
    {
        var r = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        configure?.Invoke(r);
        return r;
    }

    private static ChorusClient Create(DelegateHandler handler, Func<TimeSpan, Task>? delay = null)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri(ChorusClient.DefaultBaseUrl) };
        return new ChorusClient(http, new RateLimiter(TimeSpan.Zero), delay ?? (_ => Task.CompletedTask));
    }

    [Fact]
    public async Task Search_sends_post_with_source_api_and_maps_results()
    {
        var handler = new DelegateHandler((_, _) => Json(201, SampleSearch));
        using var client = Create(handler);

        var res = await client.SearchAsync("Test Song", page: 1, perPage: 10);

        Assert.Equal(1, res.Found);
        Assert.Single(res.Data);
        var c = res.Data[0];
        Assert.Equal("Test Song", c.Name);
        Assert.Equal("Example Artist", c.Artist);
        Assert.Equal("0123456789abcdef0123456789abcdef", c.Md5);
        Assert.Equal(-1, c.DiffBass);
        Assert.Equal("https://files.enchor.us/0123456789abcdef0123456789abcdef.sng", c.GetSngUrl());
        Assert.Equal("https://files.enchor.us/abcdef0123456789abcdef0123456789.jpg", c.AlbumArtUrl);
        Assert.False(c.HasIssues);

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.EndsWith("search", req.Url);
        using var doc = JsonDocument.Parse(req.Body);
        Assert.Equal("api", doc.RootElement.GetProperty("source").GetString());
        Assert.Equal("Test Song", doc.RootElement.GetProperty("search").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("page").GetInt32());
    }

    [Fact]
    public async Task Numeric_chartId_and_year_from_the_live_api_are_parsed()
    {
        // Shape captured from api.enchor.us/v1/search on 2026-12-21: chartId is a number (393408).
        const string liveShape = """
        {
          "found": 769, "out_of": 769, "page": 1, "search_time_ms": 12,
          "data": [{
            "ordering": 1, "encoderVersion": 29, "name": "FUNK FIGHT", "artist": "DOMi vs. Louis Cole",
            "album": "FUNK FIGHT", "genre": "Electro Funk", "year": "2017", "chartName": null,
            "chartId": 393408, "songId": null, "groupId": 1234, "albumArtMd5": "abcdef0123456789abcdef0123456789",
            "md5": "4f6cd847a087412c9bef11e649db8d58", "chartHash": "Eyi6ottSf0MFIDU3tCHa76WYdm31y2N3Xvew30yJ_Os=",
            "charter": "OHM", "song_length": 191500, "diff_guitar": 4, "diff_bass": 3, "diff_drums": -1,
            "diff_keys": -1, "diff_guitarghl": -1, "preview_start_time": 30000, "icon": "icon.png",
            "hasVideoBackground": true, "modifiedTime": "2023-09-16T20:18:07.000Z",
            "folderIssues": [], "metadataIssues": [],
            "notesData": {"instruments": ["guitar"], "drumType": null, "hasSoloSections": true, "hasLyrics": false,
              "hasVocals": false, "hasForcedNotes": false, "hasTapNotes": true, "hasOpenNotes": false, "has2xKick": false,
              "hasFlexLanes": false, "chartIssues": [], "noteCounts": [], "maxNps": [], "trackHashes": [],
              "tempoMapHash": "x", "tempoMarkerCount": 100, "effectiveLength": 191000}
          }]
        }
        """;
        var handler = new DelegateHandler((_, _) => Json(201, liveShape));
        using var client = Create(handler);

        var res = await client.SearchAsync("Funk", page: 1, perPage: 10);

        var c = Assert.Single(res.Data);
        Assert.Equal("393408", c.ChartId);
        Assert.Equal("2017", c.Year);
        Assert.Equal("FUNK FIGHT", c.Name);
        Assert.Equal("DOMi vs. Louis Cole", c.Artist);
        Assert.Equal("4f6cd847a087412c9bef11e649db8d58", c.Md5);
        Assert.True(c.HasVideoBackground);
        Assert.False(c.HasIssues);
        Assert.Equal("https://files.enchor.us/4f6cd847a087412c9bef11e649db8d58.sng", c.GetSngUrl());
    }

    [Fact]
    public async Task Numeric_year_and_null_chartId_are_read()
    {
        var handler = new DelegateHandler((_, _) => Json(201,
            """{"found":1,"out_of":1,"page":1,"data":[{"chartId":null,"md5":"a","name":"N","year":1999}]}"""));
        using var client = Create(handler);
        var res = await client.SearchAsync("t");
        Assert.Null(res.Data[0].ChartId);
        Assert.Equal("1999", res.Data[0].Year);
    }

    [Fact]
    public async Task Issue_objects_from_the_live_api_are_read_and_flagged()
    {
        // Shape captured from api.enchor.us/v1/search on 2026-12-21: issue lists hold objects.
        const string liveShape = """
        {
          "found": 1, "out_of": 1, "page": 1, "search_time_ms": 5,
          "data": [{
            "chartId": 393031, "md5": "ed07dc2df013a05977f916371fd6eea9", "name": "Objection Funk", "artist": "iteachvader",
            "folderIssues": [{"folderIssue": "badVideo", "description": "\"video.mp4\" will not work on Linux and should be converted to .webm."}],
            "metadataIssues": [{"metadataIssue": "missingYear", "description": "Year is missing."}],
            "notesData": {
              "instruments": ["guitar"],
              "chartIssues": [{"instrument": "guitar", "difficulty": "expert", "noteIssue": "badSustainGap", "description": "[01:10.12]: This note is not far enough ahead of the previous sustain."}],
              "issues": ["legacy string issue"]
            }
          }]
        }
        """;
        var handler = new DelegateHandler((_, _) => Json(201, liveShape));
        using var client = Create(handler);

        var res = await client.SearchAsync("Objection Funk");

        var c = Assert.Single(res.Data);
        Assert.Equal("393031", c.ChartId);
        Assert.True(c.HasIssues);
        Assert.Equal("badVideo: \"video.mp4\" will not work on Linux and should be converted to .webm.", Assert.Single(c.FolderIssues!));
        Assert.Equal("missingYear: Year is missing.", Assert.Single(c.MetadataIssues!));
        Assert.Contains("badSustainGap", Assert.Single(c.NotesData!.ChartIssues!));
        Assert.Equal("legacy string issue", Assert.Single(c.NotesData!.Issues!));
    }

    [Fact]
    public async Task Empty_search_uses_star()
    {
        var handler = new DelegateHandler((_, _) => Json(201, SampleSearch));
        using var client = Create(handler);
        await client.SearchAsync("  ");
        using var doc = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("*", doc.RootElement.GetProperty("search").GetString());
    }

    [Fact]
    public async Task Advanced_search_uses_advanced_endpoint_and_passes_fields()
    {
        var handler = new DelegateHandler((_, _) => Json(201, SampleSearch));
        using var client = Create(handler);
        var fields = new Dictionary<string, object?>
        {
            ["instrument"] = "guitar",
            ["difficulty"] = "expert",
            ["year"] = new { value = "2005", exact = false, exclude = false },
            ["hasIssues"] = false,
        };
        await client.SearchAdvancedAsync(fields, page: 2, perPage: 2);
        var req = Assert.Single(handler.Requests);
        Assert.EndsWith("search/advanced", req.Url);
        using var doc = JsonDocument.Parse(req.Body);
        Assert.Equal("api", doc.RootElement.GetProperty("source").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("per_page").GetInt32());
        Assert.Equal("2005", doc.RootElement.GetProperty("year").GetProperty("value").GetString());
        Assert.False(doc.RootElement.GetProperty("hasIssues").GetBoolean());
    }

    [Fact]
    public async Task Bad_request_exposes_problems()
    {
        var handler = new DelegateHandler((_, _) => Json(400, """{"problems":["year must include exact and exclude"]}"""));
        using var client = Create(handler);
        var ex = await Assert.ThrowsAsync<ChorusException>(() => client.SearchAsync("x"));
        Assert.Equal(ChorusErrorKind.BadRequest, ex.Kind);
        Assert.Contains("year must include", ex.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Bad_request_with_error_list_strings_is_parsed()
    {
        var handler = new DelegateHandler((_, _) => Json(400, """{"errors":["search is required"]}"""));
        using var client = Create(handler);
        var ex = await Assert.ThrowsAsync<ChorusException>(() => client.SearchAdvancedAsync(new Dictionary<string, object?>()));
        Assert.Equal(ChorusErrorKind.BadRequest, ex.Kind);
        Assert.NotNull(ex.Problems);
        Assert.Contains("search is required", ex.Problems![0]);
    }

    [Fact]
    public async Task Rate_limit_honours_retry_after_and_does_not_resend()
    {
        var handler = new DelegateHandler((_, _) => Json(429, "{}", r => r.Headers.TryAddWithoutValidation("Retry-After", "7")));
        using var client = Create(handler);
        var ex = await Assert.ThrowsAsync<ChorusException>(() => client.SearchAsync("x"));
        Assert.Equal(ChorusErrorKind.RateLimited, ex.Kind);
        Assert.Single(handler.Requests);
        Assert.Contains("7 s", ex.Message);
    }

    [Fact]
    public async Task Rate_limit_honours_the_longer_of_both_backoff_headers()
    {
        var handler = new DelegateHandler((_, _) => Json(429, "{}", r =>
        {
            r.Headers.TryAddWithoutValidation("Retry-After", "1");
            r.Headers.TryAddWithoutValidation("X-Search-Backoff-Ms", "2500");
        }));
        using var client = Create(handler);

        var ex = await Assert.ThrowsAsync<ChorusException>(() => client.SearchAsync("x"));

        Assert.Equal(ChorusErrorKind.RateLimited, ex.Kind);
        Assert.Contains("2 s", ex.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Busy_503_honours_backoff_header_and_retries_twice_then_fails()
    {
        var handler = new DelegateHandler((_, _) => Json(503, "{}", r => r.Headers.TryAddWithoutValidation("X-Search-Backoff-Ms", "1500")));
        var delays = new List<TimeSpan>();
        using var client = Create(handler, t => { delays.Add(t); return Task.CompletedTask; });

        var ex = await Assert.ThrowsAsync<ChorusException>(() => client.SearchAsync("x"));
        Assert.Equal(ChorusErrorKind.BackendBusy, ex.Kind);
        Assert.Equal(3, handler.Requests.Count); // first try + 2 retries
        Assert.Equal(TimeSpan.FromMilliseconds(1500), delays[0]);
        Assert.Equal(TimeSpan.FromMilliseconds(3000), delays[1]);
    }

    [Fact]
    public async Task Busy_503_then_success_returns_results()
    {
        int n = 0;
        var handler = new DelegateHandler((_, _) => ++n == 1
            ? Json(503, "{}", r => r.Headers.TryAddWithoutValidation("Retry-After", "1"))
            : Json(201, SampleSearch));
        var delays = new List<TimeSpan>();
        using var client = Create(handler, t => { delays.Add(t); return Task.CompletedTask; });

        var res = await client.SearchAsync("x");
        Assert.Equal("Test Song", res.Data[0].Name);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), delays[0]);
    }

    [Fact]
    public async Task Timeout_504_is_never_resent()
    {
        var handler = new DelegateHandler((_, _) => Json(504, "{}"));
        using var client = Create(handler);
        var ex = await Assert.ThrowsAsync<ChorusException>(() => client.SearchAsync("huge query"));
        Assert.Equal(ChorusErrorKind.SearchTooLong, ex.Kind);
        Assert.Single(handler.Requests);
        Assert.Contains("Narrow", ex.Message);
    }

    [Fact]
    public async Task Server_error_is_reported()
    {
        var handler = new DelegateHandler((_, _) => Json(500, "{}"));
        using var client = Create(handler);
        var ex = await Assert.ThrowsAsync<ChorusException>(() => client.SearchAsync("x"));
        Assert.Equal(ChorusErrorKind.ServerError, ex.Kind);
    }

    [Fact]
    public async Task Invalid_json_is_reported()
    {
        var handler = new DelegateHandler((_, _) => Json(201, "not json"));
        using var client = Create(handler);
        var ex = await Assert.ThrowsAsync<ChorusException>(() => client.SearchAsync("x"));
        Assert.Equal(ChorusErrorKind.InvalidResponse, ex.Kind);
    }

    [Fact]
    public async Task Results_with_issues_are_flagged()
    {
        var handler = new DelegateHandler((_, _) => Json(201,
            """{"found":1,"out_of":1,"page":1,"data":[{"md5":"a","name":"Test Song","notesData":{"chartIssues":["bad end event"]}}],"search_time_ms":1}"""));
        using var client = Create(handler);
        var res = await client.SearchAsync("t");
        Assert.True(res.Data[0].HasIssues);
        Assert.Equal("Unknown artist", res.Data[0].DisplayArtist);
    }

    [Fact]
    public async Task Only_one_search_in_flight_and_all_requests_arrive()
    {
        int inFlight = 0, maxInFlight = 0;
        var handler = new DelegateHandler(async (_, _) =>
        {
            var cur = Interlocked.Increment(ref inFlight);
            if (cur > maxInFlight) maxInFlight = cur;
            await Task.Delay(30);
            Interlocked.Decrement(ref inFlight);
            return Json(201, SampleSearch);
        });
        var http = new HttpClient(handler) { BaseAddress = new Uri(ChorusClient.DefaultBaseUrl) };
        using var client = new ChorusClient(http, new RateLimiter(TimeSpan.FromMilliseconds(1)));
        var tasks = Enumerable.Range(0, 5).Select(i => client.SearchAsync("q" + i)).ToArray();
        await Task.WhenAll(tasks);
        Assert.Equal(1, maxInFlight);
        Assert.Equal(5, handler.Requests.Count);
    }

    [Fact]
    public async Task Default_rate_limiter_spaces_requests_one_second_apart()
    {
        var times = new List<DateTimeOffset>();
        var limiter = new RateLimiter(TimeSpan.FromSeconds(1));
        await limiter.WaitAsync();
        times.Add(DateTimeOffset.UtcNow);
        await limiter.WaitAsync();
        times.Add(DateTimeOffset.UtcNow);
        Assert.True(times[1] - times[0] >= TimeSpan.FromMilliseconds(950), $"gap was {times[1] - times[0]}");
    }

    [Fact]
    public async Task Immediate_calls_without_interval_do_not_wait()
    {
        var limiter = new RateLimiter(TimeSpan.Zero);
        var before = DateTimeOffset.UtcNow;
        await limiter.WaitAsync();
        await limiter.WaitAsync();
        Assert.True(DateTimeOffset.UtcNow - before < TimeSpan.FromMilliseconds(200));
    }

    [Fact]
    public async Task Backoff_blocks_next_request()
    {
        var limiter = new RateLimiter(TimeSpan.FromMilliseconds(10));
        await limiter.BackoffAsync(TimeSpan.FromMilliseconds(150));
        var before = DateTimeOffset.UtcNow;
        await limiter.WaitAsync();
        Assert.True(DateTimeOffset.UtcNow - before >= TimeSpan.FromMilliseconds(140));
    }
}
