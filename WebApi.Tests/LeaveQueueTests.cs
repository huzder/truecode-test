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
    public async Task RepeatedDeparturePreventsSubsequentPromotion()
    {
        var id = await Add(4);
        var ticket = await Add(2, "/enrollments/waitlist");
        for (int i = 0; i < 2; i++)
        {
            using var response = await client.PostAsync($"/enrollments/waitlist/{ticket}/cancel", null);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual("cancelled", json.GetProperty("status").GetString());
        }
        using var cancel = await client.PostAsync($"/enrollments/{id}/cancel", null);
        cancel.EnsureSuccessStatusCode();
        Assert.AreEqual(6, await Balance());
    }
}
