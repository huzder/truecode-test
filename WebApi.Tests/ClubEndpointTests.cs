using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WebApi.Auth;
using WebApi.ClubEndpoints;

namespace WebApi.Tests;

[TestClass]
[TestCategory("Integration")]
public class ClubEndpointTests
{
    private readonly ApiApplicationFactory _factory = new();

    [TestCleanup]
    public void DisposeFactory() => _factory.Dispose();

    [DataTestMethod]
    [DataRow("POST", "/enrollments")]
    [DataRow("POST", "/enrollments/1/seats")]
    [DataRow("POST", "/enrollments/1/cancel")]
    [DataRow("GET", "/enrollments/1")]
    [DataRow("GET", "/schedule")]
    [DataRow("GET", "/analytics/load")]
    [DataRow("POST", "/enrollments/waitlist")]
    [DataRow("POST", "/enrollments/waitlist/1/cancel")]
    public async Task ExactRoutesRequireJwt(string method, string path)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task AnalyticsRejectsWrongRoleAndBadDate()
    {
        using var client = _factory.CreateClient();
        const string path = "/analytics/load?from=2026-09-22T00:00:00Z&to=2026-09-22";

        using var forbidden = await SendAsync(client, Token("user"), HttpMethod.Get, path);
        using var badDate = await SendAsync(client, Token("admin"), HttpMethod.Get, path);
        using var invalidToken = await SendAsync(client, "invalid", HttpMethod.Get, path);

        Assert.AreEqual(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, badDate.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, invalidToken.StatusCode);
    }

    [DataTestMethod]
    [DataRow(null)]
    [DataRow("{")]
    [DataRow("{}")]
    [DataRow("""{"classId":"abc","seats":1}""")]
    [DataRow("""{"classId":3,"seats":0}""")]
    public async Task InvalidCreationBodiesReturnBadRequest(string? json)
    {
        using var client = _factory.CreateClient();
        using var response = await SendAsync(client, Token("user"), HttpMethod.Post, "/enrollments", json, "key");
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [TestMethod]
    public async Task RateBudgetIsSharedAcrossRoutesAndIsolatedByUser()
    {
        using var client = _factory.CreateClient();
        var token = Token("user");

        for (var i = 0; i < 30; i++)
        {
            using var enrollment = await SendAsync(client, token, HttpMethod.Get, "/enrollments/not-a-number");
            using var schedule = await SendAsync(client, token, HttpMethod.Get, "/schedule");
            Assert.AreEqual(HttpStatusCode.BadRequest, enrollment.StatusCode);
            Assert.AreEqual(HttpStatusCode.BadRequest, schedule.StatusCode);
        }

        using var limited = await SendAsync(client, token, HttpMethod.Post, "/enrollments/waitlist/1/cancel");
        Assert.AreEqual(HttpStatusCode.TooManyRequests, limited.StatusCode);
        using var other = await SendAsync(client, Token("user"), HttpMethod.Get, "/schedule");
        Assert.AreEqual(HttpStatusCode.BadRequest, other.StatusCode);
    }

    [TestMethod]
    public async Task ConcurrentCreationReplaysFirst201AndIgnoresUnknownFields()
    {
        var handler = new CreationHandler();
        using var application = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IRequestHandler<CreateEnrollment, IActionResult>>();
            services.AddSingleton<IRequestHandler<CreateEnrollment, IActionResult>>(handler);
        }));
        using var client = application.CreateClient();
        var token = Token("user");
        var key = new string('a', 3500);
        const string first = """{"classId":7,"seats":2,"userId":999}""";
        const string second = """{"seats":2,"classId":7}""";

        var pending = SendAsync(client, token, HttpMethod.Post, "/enrollments", first, key);
        using var repeated = await SendAsync(client, token, HttpMethod.Post, "/enrollments", second, key);
        using var original = await pending;

        Assert.AreEqual(HttpStatusCode.Created, original.StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, repeated.StatusCode);
        var responseBody = await original.Content.ReadAsStringAsync();
        Assert.AreEqual(responseBody, await repeated.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(responseBody);
        Assert.AreEqual(2, json.RootElement.GetProperty("seats").GetInt32());
        Assert.AreEqual(1, handler.Calls);

        using var changed = await SendAsync(client, token, HttpMethod.Post, "/enrollments",
            """{"classId":7,"seats":3}""", key);
        Assert.AreEqual(HttpStatusCode.Conflict, changed.StatusCode);
        using var conflict = JsonDocument.Parse(await changed.Content.ReadAsStringAsync());
        Assert.AreEqual("idempotency-key-conflict", conflict.RootElement.GetProperty("reason").GetString());
        Assert.AreEqual(1, handler.Calls);
    }

    private string Token(string role)
    {
        var tokens = _factory.Services.GetRequiredService<AccessTokenService>();
        return tokens.Create(new User { Id = Random.Shared.NextInt64(1000000, long.MaxValue), Role = role,
            Email = "test@club.test" }).AccessToken;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string token, HttpMethod method,
        string path, string? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request);
    }

    private sealed class CreationHandler : IRequestHandler<CreateEnrollment, IActionResult>
    {
        private int _calls;

        public int Calls => _calls;

        public async Task<IActionResult> Handle(CreateEnrollment request, CancellationToken cancellationToken)
        {
            var id = Interlocked.Increment(ref _calls);
            await Task.Yield();
            return new ObjectResult(new { id, request.ClassId, request.Seats, status = "active",
                createdAt = new DateTime(2026, 9, 22, 12, 0, 0, DateTimeKind.Utc) })
            {
                StatusCode = (int)HttpStatusCode.Created
            };
        }
    }
}
