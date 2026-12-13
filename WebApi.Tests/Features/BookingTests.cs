using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;

namespace WebApi.Tests.Features;

[TestClass]
public sealed partial class BookingTests
{
    private readonly ApiApplicationFactory app = new();
    private HttpClient client = null!;
    private long classId;
    private long userId;

    [TestInitialize]
    public async Task Start()
    {
        client = app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var user = new User
        {
            Email = $"{Guid.NewGuid():N}@example.test", PasswordHash = "unused", Role = "user", CreatedAt = DateTime.UtcNow
        };
        var training = new Class
        {
            Room = new Room { Name = "Studio" }, Title = "Group", Capacity = 3,
            StartsAt = DateTime.UtcNow.AddDays(1), DurationMinutes = 30
        };
        db.AddRange(user, training);
        await db.SaveChangesAsync();
        userId = user.Id;
        classId = training.Id;
        db.Passes.Add(new Pass
        {
            UserId = userId, RemainingVisits = 5, ValidUntil = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)
        });
        await db.SaveChangesAsync();
        var token = scope.ServiceProvider.GetRequiredService<AccessTokenService>().Create(user);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
    }

    [TestCleanup]
    public async Task Stop()
    {
        client.Dispose();
        await app.DisposeAsync();
    }

    private async Task<int> Visits()
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        return await db.Passes.Where(p => p.UserId == userId).Select(p => p.RemainingVisits).SingleAsync();
    }

    private async Task<JsonElement> Submit(int seats, string path = "/enrollments", string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new { classId, seats })
        };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [TestMethod]
    public async Task ConcurrentReplaysOnlyChargeOnce()
    {
        var replies = await Task.WhenAll(Submit(2, key: "twice"), Submit(2, key: "twice"));
        Assert.IsTrue(JsonElement.DeepEquals(replies[0], replies[1]));
        Assert.AreEqual(3, await Visits());
    }
}
