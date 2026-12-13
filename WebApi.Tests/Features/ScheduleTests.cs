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
public sealed class ScheduleTests
{
    [TestMethod]
    public async Task TiedStartsArePagedOnceAndActiveSeatsAreCountedAcrossBookings()
    {
        await using var factory = new ApiApplicationFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var user = await db.Users.FirstAsync(u => u.Role == "user");
        var room = new Room { Name = "Schedule test" };
        var start = new DateTime(2032, 4, 5, 9, 0, 0, DateTimeKind.Utc);
        Class Lesson(DateTime time) => new()
        {
            Room = room, Title = "Yoga", StartsAt = time, DurationMinutes = 30, Capacity = 5
        };
        var first = Lesson(start);
        var second = Lesson(start);
        var cancelled = Lesson(start.AddMinutes(30));
        cancelled.IsCancelled = true;
        db.Classes.AddRange(first, second, cancelled, Lesson(start.AddHours(1)));
        await db.SaveChangesAsync();
        var ordered = new[] { first.Id, second.Id }.Order().ToArray();
        foreach (var seats in new[] { 1, 2 })
        {
            db.Enrollments.Add(new Enrollment
            {
                UserId = user.Id, ClassId = ordered[0], Seats = seats, CreatedAt = start.AddHours(-2),
                Status = "active"
            });
        }
        await db.SaveChangesAsync();

        using var client = factory.CreateClient();
        var jwt = factory.Services.GetRequiredService<AccessTokenService>().Create(user);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.AccessToken);
        var url = $"/schedule?from=2032-04-05T12:00:00%2B03:00&to=2032-04-05T10:00:00&limit=1&roomId={room.Id}";
        var page = await client.GetFromJsonAsync<JsonElement>(url);
        var item = page.GetProperty("items").EnumerateArray().Single();
        Assert.AreEqual(ordered[0], item.GetProperty("classId").GetInt64());
        Assert.AreEqual(3, item.GetProperty("mySeats").GetInt32());
        Assert.AreEqual(2, item.GetProperty("freeSeats").GetInt32());

        var token = page.GetProperty("continuationToken").GetString();
        var next = await client.GetFromJsonAsync<JsonElement>($"{url}&continuationToken={token}");
        Assert.AreEqual(ordered[1], next.GetProperty("items").EnumerateArray().Single().GetProperty("classId").GetInt64());
        Assert.AreEqual(JsonValueKind.Null, next.GetProperty("continuationToken").ValueKind);
        using var invalid = await client.GetAsync($"{url}&continuationToken=broken{token}");
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
    }
}
