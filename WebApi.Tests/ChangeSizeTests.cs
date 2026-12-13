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
    public async Task SizeIsAbsoluteAndExcessLeavesBalanceUntouched()
    {
        var id = await Add(3);
        var path = $"/enrollments/{id}/seats";
        using var tooMany = await client.PostAsJsonAsync(path, new { seats = 5 });
        Assert.AreEqual(HttpStatusCode.Conflict, tooMany.StatusCode);
        Assert.AreEqual(3, await Balance());
        using var smaller = await client.PostAsJsonAsync(path, new { seats = 2 });
        var card = await smaller.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(4, card.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(4, await Balance());
    }
}
