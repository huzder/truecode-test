using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WebApi.Tests.Features;

public sealed partial class BookingTests
{
    [TestMethod]
    public async Task RepeatedWithdrawalPreventsLaterPromotion()
    {
        var booking = await Submit(3);
        var ticket = await Submit(2, "/enrollments/waitlist");
        string path = $"/enrollments/waitlist/{ticket.GetProperty("id")}/cancel";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var response = await client.PostAsync(path, null);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual("cancelled", body.GetProperty("status").GetString());
        }
        using var released = await client.PostAsync($"/enrollments/{booking.GetProperty("id")}/cancel", null);
        released.EnsureSuccessStatusCode();
        Assert.AreEqual(5, await Visits());
        await Submit(3);
    }

    [TestMethod]
    public async Task WithdrawalCannotUndoAnExistingPromotion()
    {
        var booking = await Submit(3);
        var ticket = await Submit(1, "/enrollments/waitlist");
        using var released = await client.PostAsync($"/enrollments/{booking.GetProperty("id")}/cancel", null);
        released.EnsureSuccessStatusCode();
        using var response = await client.PostAsync($"/enrollments/waitlist/{ticket.GetProperty("id")}/cancel", null);
        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual("waitlist-already-promoted", body.GetProperty("reason").GetString());
        Assert.AreEqual(4, await Visits());
    }
}
