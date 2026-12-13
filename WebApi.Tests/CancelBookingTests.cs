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
    public async Task CancellationReplaysTheSameCreditExactlyOnce()
    {
        var id = await Add(4);
        var replies = await Task.WhenAll(client.PostAsync($"/enrollments/{id}/cancel", null),
            client.PostAsync($"/enrollments/{id}/cancel", null));
        foreach (var response in replies)
        {
            using (response)
            {
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.AreEqual(4, json.GetProperty("refundedVisits").GetInt32());
            }
        }
        Assert.AreEqual(6, await Balance());
    }
}
