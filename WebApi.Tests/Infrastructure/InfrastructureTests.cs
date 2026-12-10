using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Common;
using Common.Caching;
using Common.Infrastructure.Auth;
using Common.Infrastructure.RateLimiting;
using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.Seeding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;
using WebApi.Filters;

namespace WebApi.Tests;

[TestClass]
internal sealed class InfrastructureTests
{
    private const string Route = "/infrastructure-tests";
    private const long UserId = 100_000;
    private static readonly DateTimeOffset RequestTime = new(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
    private static WebApplicationFactory<Program> _factory = null!;
    private static HttpClient _client = null!;

    [ClassInitialize]
    public static void Initialize(TestContext _)
    {
        _factory = new ApiApplicationFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(InfrastructureTestController).Assembly);
            services.AddSingleton<TimeProvider>(new FixedTimeProvider());
        }));
        _client = _factory.CreateClient();
    }

    [ClassCleanup]
    public static async Task CleanupAsync()
    {
        _client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task LoginReturnsJwtAcceptedByProtectedEndpoint()
    {
        using var login = await _client.PostAsJsonAsync("/auth/login", new LoginRequest
        {
            Email = "user001@club.test",
            Password = DatabaseSeeder.DefaultPassword
        });
        login.EnsureSuccessStatusCode();
        var response = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.IsNotNull(response);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Route}/limited");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", response.AccessToken);
        using var protectedResponse = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.NoContent, protectedResponse.StatusCode);
    }

    [TestMethod]
    [DataRow("2026-02-03T04:05:06", "2026-02-03T08:05:06+04:00", "2026-02-03T04:05:06.0000000")]
    [DataRow("2026-02-03T07:05:06.1234567890+03", "2026-02-03T04:05:06.1234567890Z", "2026-02-03T04:05:06.1234567")]
    public async Task JsonBodyUsesUtcAndIgnoresPayloadUserId(string at, string offset, string expectedUtc)
    {
        using var request = CreateRequest(HttpMethod.Post, $"{Route}/body", UserId);
        request.Content = JsonContent.Create(new { userId = new { untrusted = true }, at, dates = new { offset } });

        using var response = await _client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<BoundRequest>();
        Assert.AreEqual(new BoundRequest(UserId, $"{expectedUtc}Z", $"{expectedUtc}+00:00"), result);
    }

    [TestMethod]
    public async Task QueryAndRouteUseUtcAndIgnoreQueryUserId()
    {
        using var query = await GetAsync(
            $"{Route}/query?userId=invalid&at=2026-02-03T02:05:06-02:00&dates.offset=2026-02-03T04:05:06", UserId);
        query.EnsureSuccessStatusCode();
        var result = await query.Content.ReadFromJsonAsync<BoundRequest>();
        Assert.AreEqual(new BoundRequest(UserId, "2026-02-03T04:05:06.0000000Z",
            "2026-02-03T04:05:06.0000000+00:00"), result);

        using var route = await GetAsync($"{Route}/date/2026-02-03T08%3A05%3A06%2B04%3A00", UserId);
        route.EnsureSuccessStatusCode();
        Assert.AreEqual("2026-02-03T04:05:06.0000000Z", await route.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task FormUsesUtcAndIgnoresFormUserId()
    {
        using var request = CreateRequest(HttpMethod.Post, $"{Route}/form", UserId);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["userId"] = "invalid",
            ["at"] = "2026-02-03T08:05:06+04:00",
            ["dates.offset"] = "2026-02-03T04:05:06"
        });

        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<BoundRequest>();
        Assert.AreEqual(new BoundRequest(UserId, "2026-02-03T04:05:06.0000000Z",
            "2026-02-03T04:05:06.0000000+00:00"), result);
    }

    [TestMethod]
    public async Task ConstructorBoundModelIgnoresPayloadAndQueryUserId()
    {
        using var request = CreateRequest(HttpMethod.Post, $"{Route}/record", UserId);
        request.Content = JsonContent.Create(new { userId = new { untrusted = true } });

        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        Assert.AreEqual(UserId, await response.Content.ReadFromJsonAsync<long>());

        using var query = await GetAsync($"{Route}/record?userId=invalid", UserId);
        query.EnsureSuccessStatusCode();
        Assert.AreEqual(UserId, await query.Content.ReadFromJsonAsync<long>());
    }

    [TestMethod]
    [DataRow("user", true, false)]
    [DataRow("admin", false, true)]
    public async Task BodyAndQueryUseTheSameTrustedServerContext(string role, bool suppliedAdmin, bool actualAdmin)
    {
        using var request = CreateRequest(HttpMethod.Post,
            $"{Route}/context?userId=999&isAdmin={suppliedAdmin}&requestDateTime=not-a-date", UserId, role: role);
        request.Content = JsonContent.Create(new { userId = 999, isAdmin = suppliedAdmin, requestDateTime = "not-a-date" });

        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var actual = await response.Content.ReadFromJsonAsync<BoundServerContext[]>();
        var expected = new BoundServerContext(UserId, actualAdmin, RequestTime.UtcDateTime);
        CollectionAssert.AreEqual(new[] { expected, expected }, actual);
    }

    [TestMethod]
    [DataRow("object", true)]
    [DataRow("object", false)]
    [DataRow("custom-object", true)]
    [DataRow("json", true)]
    [DataRow("custom-json", true)]
    public async Task TimeZoneAdjustsNestedResultsAfterRequestDatesBecomeUtc(string format, bool localize)
    {
        using var request = CreateRequest(HttpMethod.Post, $"{Route}/zone/{format}", UserId);
        if (localize)
            request.Headers.Add("Time-Zone", "America/New_York");
        request.Headers.AcceptLanguage.ParseAdd("ru-RU");
        request.Content = JsonContent.Create(new
        {
            at = "2026-07-10T10:11:12.1234567+03:00",
            dates = new { offset = "2026-01-10T07:11:12" },
            atKeys = new Dictionary<string, string> { ["2026-07-10T10:11:12.1234567+03:00"] = "summer" },
            offsetKeys = new Dictionary<string, string> { ["2026-01-10T07:11:12-02:00"] = "winter" }
        });

        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        Assert.IsTrue(response.Headers.Vary.Contains("Time-Zone"));
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual("2026-07-10T07:11:12.1234567Z", result.GetProperty("utcInAction").GetString());
        var at = localize ? "2026-07-10T03:11:12.1234567-04:00" : "2026-07-10T07:11:12.1234567Z";
        var offset = localize ? "2026-01-10T02:11:12-05:00" : "2026-01-10T07:11:12+00:00";
        var offsetKey = localize ? "2026-01-10T04:11:12.0000000-05:00" : "2026-01-10T09:11:12.0000000+00:00";
        Assert.AreEqual(at, result.GetProperty("at").GetString());
        Assert.AreEqual(offset, result.GetProperty("dates")[0].GetProperty("offset").GetString());
        Assert.AreEqual("2026-07-10", result.GetProperty("day").GetString());
        Assert.AreEqual("summer", result.GetProperty("atKeys").GetProperty(at).GetString());
        Assert.AreEqual("winter", result.GetProperty("offsetKeys").GetProperty(offsetKey).GetString());
    }

    [TestMethod]
    [DataRow("unknown/time_zone", null)]
    [DataRow("Europe/Moscow", "America/New_York")]
    public async Task InvalidOrRepeatedTimeZoneHeaderReturnsBadRequest(string header, string? secondHeader)
    {
        using var request = CreateRequest(HttpMethod.Get, $"{Route}/query", UserId);
        request.Headers.TryAddWithoutValidation("Time-Zone", header);
        if (secondHeader is not null)
            request.Headers.TryAddWithoutValidation("Time-Zone", secondHeader);

        using var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.AreEqual("Invalid Time-Zone header", problem.RootElement.GetProperty("title").GetString());
    }

    [TestMethod]
    public async Task InvalidJsonDateAndDateOnlyWithTimeReturnBadRequest()
    {
        using var request = CreateRequest(HttpMethod.Post, $"{Route}/body", UserId);
        request.Content = JsonContent.Create(new { at = "03/02/2026 04:05:06" });
        using var body = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.BadRequest, body.StatusCode);

        using var numericRequest = CreateRequest(HttpMethod.Post, $"{Route}/body", UserId);
        numericRequest.Content = JsonContent.Create(new { at = 123 });
        using var numericResponse = await _client.SendAsync(numericRequest);
        Assert.AreEqual(HttpStatusCode.BadRequest, numericResponse.StatusCode);

        using var query = await GetAsync($"{Route}/day?day=2026-02-03T04:05:06Z", UserId);
        Assert.AreEqual(HttpStatusCode.BadRequest, query.StatusCode);
    }

    [TestMethod]
    public async Task DomainResponseUsesStatusAndProblemReasonAndPreservesLocation()
    {
        using var created = await GetAsync($"{Route}/result/created", UserId);
        Assert.AreEqual(HttpStatusCode.Created, created.StatusCode);
        Assert.AreEqual($"{Route}/pass", created.Headers.Location?.AbsolutePath);
        using var payload = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        Assert.AreEqual("created", payload.RootElement.GetProperty("value").GetString());

        using var conflict = await GetAsync($"{Route}/result/conflict", UserId);
        await AssertConflictAsync(conflict, "test-conflict");

        using var noContent = await GetAsync($"{Route}/result/no-content", UserId);
        Assert.AreEqual(HttpStatusCode.NoContent, noContent.StatusCode);
        Assert.AreEqual(string.Empty, await noContent.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task RateLimitIsSharedPerUserAcrossControllerAndAction()
    {
        using var anonymous = await _client.GetAsync($"{Route}/limited");
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var accepted = await Task.WhenAll(Enumerable.Range(0, 60).Select(async index =>
        {
            var endpoint = index % 2 == 0 ? "limited" : "controller/limited";
            using var response = await GetAsync($"{Route}/{endpoint}", UserId);
            return response.StatusCode;
        }));
        Assert.IsTrue(accepted.All(status => status == HttpStatusCode.NoContent));

        using var rejected = await GetAsync($"{Route}/controller/limited", UserId, "second-token@club.test");
        Assert.AreEqual(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.IsTrue(rejected.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        using var otherUser = await GetAsync($"{Route}/limited", UserId + 1);
        Assert.AreEqual(HttpStatusCode.NoContent, otherUser.StatusCode);
    }

    [TestMethod]
    public async Task RateLimitLeavesUnmatchedRequestsToRouting()
    {
        using var response = await _client.GetAsync($"{Route}/unmatched");
        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [TestMethod]
    public async Task RateLimitFilterStillRequiresAnIdentityForEndpointsAllowingAnonymous()
    {
        using var anonymous = await _client.GetAsync($"{Route}/limited-anonymous");
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var invalidId = await GetAsync($"{Route}/limited-anonymous", 0);
        Assert.AreEqual(HttpStatusCode.Unauthorized, invalidId.StatusCode);
    }

    [TestMethod]
    public async Task RateLimitReadsCurrentConfigurationForEachRequest()
    {
        const string setting = "RpsLimitation:RequestsPerMinute";
        await using var configured = _factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(
            (_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [setting] = "1"
            })));
        using var client = configured.CreateClient();
        using var first = CreateRequest(HttpMethod.Get, $"{Route}/limited", UserId + 2);
        using var second = CreateRequest(HttpMethod.Get, $"{Route}/controller/limited", UserId + 2);
        using var third = CreateRequest(HttpMethod.Get, $"{Route}/limited", UserId + 2);

        using var accepted = await client.SendAsync(first);
        using var rejected = await client.SendAsync(second);

        Assert.AreEqual(HttpStatusCode.NoContent, accepted.StatusCode);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, rejected.StatusCode);

        configured.Services.GetRequiredService<IConfiguration>()[setting] = "2";

        using var acceptedAfterChange = await client.SendAsync(third);
        Assert.AreEqual(HttpStatusCode.NoContent, acceptedAfterChange.StatusCode);
    }

    [TestMethod]
    public async Task PassIsActiveThroughValidUntilEvenWithNoVisits()
    {
        using var anonymous = await _client.GetAsync($"{Route}/pass");
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var today = DateOnly.FromDateTime(RequestTime.UtcDateTime);
        var activeUser = await CreateUserWithPassAsync(today);
        var expiredUser = await CreateUserWithPassAsync(today.AddDays(-1));

        using var active = await GetAsync($"{Route}/pass", activeUser);
        Assert.AreEqual(HttpStatusCode.NoContent, active.StatusCode);

        using var expired = await GetAsync($"{Route}/pass", expiredUser);
        await AssertConflictAsync(expired, "pass-expired");
    }

    [TestMethod]
    public async Task ActivePassFilterRejectsAuthenticatedUserWithoutPass()
    {
        using var response = await GetAsync($"{Route}/pass", UserId + 10);
        await AssertConflictAsync(response, "pass-expired");
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("invalid")]
    [DataRow("0")]
    public void AuthenticatedIdentityNeedsPositiveNumericUserId(string? claimValue)
    {
        var identity = new ClaimsIdentity(authenticationType: "Bearer");
        if (claimValue is not null)
        {
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, claimValue));
        }

        Assert.IsFalse(AuthenticatedUser.TryGetId(new ClaimsPrincipal(identity), out _));
    }

    [TestMethod]
    public async Task RegisteredRedisCacheStoresReadsAndRemovesValues()
    {
        var cache = _factory.Services.GetRequiredService<ICacheService>();
        var key = $"infrastructure-tests:cache:{Guid.NewGuid():N}";

        Assert.IsNull(await cache.GetAsync<string>(key));
        try
        {
            await cache.SetAsync(key, "default TTL");
            Assert.AreEqual("default TTL", await cache.GetAsync<string>(key));

            await cache.SetAsync(key, "explicit TTL", TimeSpan.FromMinutes(1));
            Assert.AreEqual("explicit TTL", await cache.GetAsync<string>(key));
        }
        finally
        {
            await cache.RemoveAsync(key);
        }

        Assert.IsNull(await cache.GetAsync<string>(key));
    }

    private static async Task<long> CreateUserWithPassAsync(DateOnly validUntil)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var user = new User
        {
            Email = $"{Guid.NewGuid():N}@club.test",
            PasswordHash = "unused",
            Role = "user",
            CreatedAt = RequestTime.UtcDateTime
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.Passes.Add(new Pass { UserId = user.Id, RemainingVisits = 0, ValidUntil = validUntil });
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response, string reason)
    {
        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.AreEqual(StatusCodes.Status409Conflict, problem.RootElement.GetProperty("status").GetInt32());
        Assert.AreEqual(reason, problem.RootElement.GetProperty("reason").GetString());
    }

    private static async Task<HttpResponseMessage> GetAsync(string path, long userId, string? email = null)
    {
        using var request = CreateRequest(HttpMethod.Get, path, userId, email);
        return await _client.SendAsync(request);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string path, long userId, string? email = null,
        string role = "user")
    {
        var tokens = _factory.Services.GetRequiredService<AccessTokenService>();
        var user = new User { Id = userId, Email = email ?? $"{userId}@club.test", Role = role };
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Create(user).AccessToken);
        return request;
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => RequestTime;
    }
}

[ApiController]
[Route("infrastructure-tests")]
public sealed class InfrastructureTestController : ControllerBase
{
    [Authorize]
    [HttpPost("body")]
    public BoundRequest Body([FromBody] TestDomainRequest request) => BoundRequest.From(request);

    [Authorize]
    [HttpGet("query")]
    public BoundRequest Query([FromQuery] TestDomainRequest request) => BoundRequest.From(request);

    [Authorize]
    [HttpPost("form")]
    public BoundRequest Form([FromForm] TestDomainRequest request) => BoundRequest.From(request);

    [Authorize]
    [HttpPost("record")]
    public long RecordBody([FromBody] ConstructorRequest request) => request.UserId;

    [Authorize]
    [HttpGet("record")]
    public long RecordQuery([FromQuery] ConstructorRequest request) => request.UserId;

    [Authorize]
    [HttpPost("context")]
    public BoundServerContext[] RequestContext([FromBody] ContextRequest body, [FromQuery] ContextRequest query) =>
        [new(body.UserId, body.IsAdmin, body.RequestDateTime), new(query.UserId, query.IsAdmin, query.RequestDateTime)];

    [Authorize]
    [HttpPost("zone/{format}")]
    public IActionResult Zone([FromRoute] string format, [FromBody] TestDomainRequest request)
    {
        var payload = new
        {
            utcInAction = request.At.ToString("O"),
            request.At,
            dates = new[] { request.Dates },
            request.AtKeys,
            request.OffsetKeys,
            day = DateOnly.FromDateTime(request.At)
        };
        return format switch
        {
            "json" => new JsonResult(payload),
            "custom-json" => new JsonResult(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            "custom-object" => new ObjectResult(payload)
            {
                Formatters =
                {
                    new SystemTextJsonOutputFormatter(new JsonSerializerOptions(JsonSerializerDefaults.Web)
                    {
                        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
                    })
                }
            },
            _ => Ok(payload)
        };
    }

    [HttpGet("date/{date}")]
    public string RouteDate(DateTime date) => date.ToString("O");

    [HttpGet("day")]
    public DateOnly Day([FromQuery] DateOnly day) => day;

    [HttpGet("result/created")]
    public IActionResult CreatedResponse() => CreatedAtAction(nameof(Pass), new TestDomainResponse(201, null, "created"));

    [HttpGet("result/conflict")]
    public ActionResult<TestDomainResponse> ConflictResult() => new TestDomainResponse(409, "test-conflict", "unused");

    [HttpGet("result/no-content")]
    public ActionResult<TestDomainResponse> EmptyResult() => new TestDomainResponse(204, null, "unused");

    [HttpGet("limited")]
    [RpsLimitation]
    public IActionResult Limited() => NoContent();

    [HttpGet("limited-anonymous")]
    [RpsLimitation]
    [AllowAnonymous]
    public IActionResult LimitedAnonymous() => NoContent();

    [HttpGet("pass")]
    [OnlyActivePassAllowed]
    public IActionResult Pass() => NoContent();
}

[ApiController]
[Route("infrastructure-tests/controller")]
[RpsLimitation]
public sealed class RateLimitTestController : ControllerBase
{
    [HttpGet("limited")]
    public IActionResult Limited() => NoContent();
}

public sealed class TestDomainRequest : IDomainRequest
{
    [Range(1, long.MaxValue)]
    public long UserId { get; set; }
    public DateTime At { get; set; }
    public NestedDates? Dates { get; set; }
    public Dictionary<DateTime, string>? AtKeys { get; set; }
    public Dictionary<DateTimeOffset, string>? OffsetKeys { get; set; }
}

public sealed record NestedDates(DateTimeOffset? Offset);

public sealed class ContextRequest : DomainRequestBase;

public sealed record BoundServerContext(long UserId, bool IsAdmin, DateTime RequestDateTime);

public sealed record ConstructorRequest(long UserId) : IDomainRequest
{
    public long UserId { get; set; } = UserId;
}

public sealed record BoundRequest(long UserId, string At, string? Offset)
{
    public static BoundRequest From(TestDomainRequest request) =>
        new(request.UserId, request.At.ToString("O"), request.Dates?.Offset?.ToString("O"));
}

public sealed record TestDomainResponse(int Status, string? Failure, string Value) : IDomainResponse
{
    int IDomainResponse.Code => Status;
    string? IDomainResponse.Reason => Failure;
}
