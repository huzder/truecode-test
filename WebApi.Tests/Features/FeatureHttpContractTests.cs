using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;

namespace WebApi.Tests;

[TestClass]
internal sealed class FeatureHttpContractTests
{
    private const string Schedule = "/schedule?from=2026-09-22T00:00:00Z&to=2026-09-23T00:00:00Z";
    private const string Analytics = "/analytics/load?from=2026-09-22&to=2026-09-22";

    [TestMethod]
    public async Task SwaggerPublishesIdempotencyAsARequiredHeaderAndSeatsAsTheBody()
    {
        await using var factory = new ApiApplicationFactory();
        using var client = factory.CreateClient();
        var swagger = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var paths = swagger.GetProperty("paths");
        var schemas = swagger.GetProperty("components").GetProperty("schemas");

        foreach (var path in new[] { "/enrollments", "/enrollments/waitlist" })
        {
            var post = paths.GetProperty(path).GetProperty("post");
            var header = post.GetProperty("parameters").EnumerateArray().Single();
            Assert.AreEqual("Idempotency-Key", header.GetProperty("name").GetString());
            Assert.AreEqual("header", header.GetProperty("in").GetString());
            Assert.IsTrue(header.GetProperty("required").GetBoolean());
            var body = post.GetProperty("requestBody");
            Assert.IsTrue(body.GetProperty("required").GetBoolean());
            var schema = body.GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString()!;
            var properties = schemas.GetProperty(schema[(schema.LastIndexOf('/') + 1)..]).GetProperty("properties")
                .EnumerateObject().Select(property => property.Name).ToArray();
            CollectionAssert.AreEquivalent(new[] { "classId", "seats" }, properties);
        }
    }

    [TestMethod]
    public async Task AllFeatureRoutesRequireJwtAndShareOneRequestLimit()
    {
        await using var factory = new ApiApplicationFactory();
        using var client = factory.CreateClient();
        var routes = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, Schedule, null),
            (HttpMethod.Get, Analytics, null),
            (HttpMethod.Get, "/enrollments/1", null),
            (HttpMethod.Post, "/enrollments", new { classId = 1, seats = 1 }),
            (HttpMethod.Post, "/enrollments/1/seats", new { seats = 1 }),
            (HttpMethod.Post, "/enrollments/1/cancel", null),
            (HttpMethod.Post, "/enrollments/waitlist", new { classId = 1, seats = 1 }),
            (HttpMethod.Post, "/enrollments/waitlist/1/cancel", null)
        };

        foreach (var route in routes)
        {
            using var request = CreateRequest(route);
            using var response = await client.SendAsync(request);
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode, route.Path);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var admin = new User
        {
            Email = $"http-contract-{Guid.NewGuid():N}@club.test",
            PasswordHash = "unused",
            Role = "admin",
            CreatedAt = DateTime.UtcNow
        };
        dbContext.Users.Add(admin);
        await dbContext.SaveChangesAsync();
        var token = scope.ServiceProvider.GetRequiredService<AccessTokenService>().Create(admin).AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        for (var index = 0; index < 30; index++)
        {
            using var schedule = await client.GetAsync(Schedule);
            using var analytics = await client.GetAsync(Analytics);
            Assert.AreEqual(HttpStatusCode.OK, schedule.StatusCode);
            Assert.AreEqual(HttpStatusCode.OK, analytics.StatusCode);
        }

        foreach (var route in routes)
        {
            using var request = CreateRequest(route);
            using var response = await client.SendAsync(request);
            Assert.AreEqual(HttpStatusCode.TooManyRequests, response.StatusCode, route.Path);
        }
    }

    private static HttpRequestMessage CreateRequest((HttpMethod Method, string Path, object? Body) route)
    {
        var request = new HttpRequestMessage(route.Method, route.Path);
        if (route.Body is not null)
        {
            request.Content = JsonContent.Create(route.Body);
            request.Headers.Add("Idempotency-Key", "contract-test");
        }

        return request;
    }
}
