using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;

namespace WebApi.Tests;


public sealed partial class ReservationTests
{
    [TestMethod]
    public async Task ScheduleBreaksTiesAndAggregatesAllBookings()
    {
        await Add(1);
        await Add(2);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var other = new Class { RoomId = room, StartsAt = start, Title = "Run", Capacity = 2, DurationMinutes = 30 };
        db.Classes.Add(other);
        await db.SaveChangesAsync();
        var url = $"/schedule?from={start:O}&to={start.AddHours(1):O}&roomId={room}&limit=1";
        var first = await client.GetFromJsonAsync<JsonElement>(url);
        var row = first.GetProperty("items")[0];
        Assert.AreEqual(lesson, row.GetProperty("classId").GetInt64());
        Assert.AreEqual(3, row.GetProperty("mySeats").GetInt32());
        Assert.AreEqual(1, row.GetProperty("freeSeats").GetInt32());
        var next = first.GetProperty("continuationToken").GetString();
        var second = await client.GetFromJsonAsync<JsonElement>(url + "&continuationToken=" + next);
        Assert.AreEqual(other.Id, second.GetProperty("items")[0].GetProperty("classId").GetInt64());
        Assert.AreEqual(JsonValueKind.Null, second.GetProperty("continuationToken").ValueKind);
    }
}
