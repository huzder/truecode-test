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
    public async Task ReadShowsCurrentPassAndKeepsCancelledSeats()
    {
        var first = await Add(1);
        await Add(2);
        var path = $"/enrollments/{first}";
        var card = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.AreEqual(3, card.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(room, card.GetProperty("class").GetProperty("room").GetProperty("id").GetInt64());
        using var cancellation = await client.PostAsync(path + "/cancel", null);
        cancellation.EnsureSuccessStatusCode();
        card = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.AreEqual("cancelled", card.GetProperty("status").GetString());
        Assert.AreEqual(1, card.GetProperty("seats").GetInt32());
        Assert.AreEqual(4, card.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
    }
}
