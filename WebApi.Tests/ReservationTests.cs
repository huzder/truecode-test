using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;

namespace WebApi.Tests;

[TestClass]
public sealed partial class ReservationTests
{
    private readonly ApiApplicationFactory factory = new();
    private HttpClient client = null!;
    private long lesson;
    private long user;
    private long room;
    private DateTime start;

    [TestInitialize]
    public async Task Prepare()
    {
        client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var member = new User
        {
            Email = $"{Guid.NewGuid():N}@club.test", Role = "admin", PasswordHash = "unused",
            CreatedAt = DateTime.UtcNow
        };
        start = DateTime.UtcNow.Date.AddDays(3).AddHours(12);
        var training = new Class
        {
            StartsAt = start, Room = new Room { Name = "A" }, Title = "Dance", Capacity = 4, DurationMinutes = 45
        };
        db.AddRange(member, training);
        await db.SaveChangesAsync();
        user = member.Id;
        room = training.RoomId;
        lesson = training.Id;
        db.Passes.Add(new Pass { UserId = user, ValidUntil = DateOnly.FromDateTime(start), RemainingVisits = 6 });
        await db.SaveChangesAsync();
        client.DefaultRequestHeaders.Authorization = new("Bearer",
            scope.ServiceProvider.GetRequiredService<AccessTokenService>().Create(member).AccessToken);
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        client.Dispose();
        await factory.DisposeAsync();
    }

    private async Task<int> Balance()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        return await db.Passes.Where(p => p.UserId == user).Select(p => p.RemainingVisits).SingleAsync();
    }

    private async Task<long> Add(int seats, string path = "/enrollments")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new { classId = lesson, seats })
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    [TestMethod]
    public async Task DistinctBookingsDeductTheirCombinedSize()
    {
        Assert.AreNotEqual(await Add(1), await Add(3));
        Assert.AreEqual(2, await Balance());
    }
}
