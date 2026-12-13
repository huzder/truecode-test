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
    public async Task DailyLoadCountsOnlyActiveSeatsInTheRequestedRoom()
    {
        var id = await Add(1);
        await Add(2);
        using var response = await client.PostAsync($"/enrollments/{id}/cancel", null);
        response.EnsureSuccessStatusCode();
        var page = await client.GetFromJsonAsync<JsonElement>(
            $"/analytics/load?from={start:yyyy-MM-dd}&to={start:yyyy-MM-dd}&roomId={room}");
        var row = page.GetProperty("items").EnumerateArray().Single();
        Assert.AreEqual(1, row.GetProperty("classesCount").GetInt32());
        Assert.AreEqual(4, row.GetProperty("totalCapacity").GetInt32());
        Assert.AreEqual(2, row.GetProperty("bookedSeats").GetInt32());
    }
}
