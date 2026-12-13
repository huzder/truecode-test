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
    public async Task JoiningChargesOnlyOnPromotion()
    {
        var id = await Add(4);
        var ticket = await Add(2, "/enrollments/waitlist");
        Assert.AreEqual(2, await Balance());
        using var hidden = await client.GetAsync($"/enrollments/{ticket}");
        Assert.AreEqual(HttpStatusCode.NotFound, hidden.StatusCode);
        using var response = await client.PostAsync($"/enrollments/{id}/cancel", null);
        response.EnsureSuccessStatusCode();
        Assert.AreEqual(4, await Balance());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var promoted = await db.Enrollments.SingleAsync(e => e.ClassId == lesson && e.Status == "active");
        Assert.AreEqual(2, promoted.Seats);
    }
}
