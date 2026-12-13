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
public sealed class RoomLoadTests
{
    [TestMethod]
    public async Task ReportIncludesEntireUtcDateAndCountsEachClassOnceRegardlessOfBookings()
    {
        await using var factory = new ApiApplicationFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var admin = await db.Users.FirstAsync(u => u.Role == "admin");
        var user = await db.Users.FirstAsync(u => u.Role == "user");
        var room = new Room { Name = "Room load test" };
        var start = new DateTime(2032, 4, 5, 0, 0, 0, DateTimeKind.Utc);
        Class Lesson(DateTime time) => new()
        {
            Room = room, Title = "Dance", StartsAt = time, DurationMinutes = 45, Capacity = 8
        };
        var first = Lesson(start);
        var cancelled = Lesson(start.AddHours(1));
        cancelled.IsCancelled = true;
        db.Classes.AddRange(first, cancelled, Lesson(start.AddDays(1).AddSeconds(-1)), Lesson(start.AddDays(1)));
        foreach (var seats in new[] { 2, 3 })
        {
            db.Enrollments.Add(new Enrollment
            {
                UserId = user.Id, Class = first, Seats = seats, CreatedAt = start.AddHours(-2), Status = "active"
            });
        }
        await db.SaveChangesAsync();

        using var client = factory.CreateClient();
        var tokens = factory.Services.GetRequiredService<AccessTokenService>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Create(user).AccessToken);
        var url = $"/analytics/load?from=2032-04-05&to=2032-04-05&roomId={room.Id}";
        using var forbidden = await client.GetAsync(url);
        Assert.AreEqual(HttpStatusCode.Forbidden, forbidden.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Create(admin).AccessToken);
        var report = await client.GetFromJsonAsync<JsonElement>(url);
        var item = report.GetProperty("items").EnumerateArray().Single();
        Assert.AreEqual("2032-04-05", item.GetProperty("date").GetString());
        Assert.AreEqual(2, item.GetProperty("classesCount").GetInt32());
        Assert.AreEqual(16, item.GetProperty("totalCapacity").GetInt32());
        Assert.AreEqual(5, item.GetProperty("bookedSeats").GetInt32());
        using var invalid = await client.GetAsync(url.Replace("from=2032-04-05", "from=2032-04-05T00:00:00Z"));
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
    }
}
