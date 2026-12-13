using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WebApi.Tests.Features;

public sealed partial class BookingTests
{
    [TestMethod]
    public async Task ResizeUsesFinalSeatCountAndRollsBackRefusals()
    {
        var booking = await Submit(2);
        string path = $"/enrollments/{booking.GetProperty("id")}/seats";
        using var invalid = await client.PostAsJsonAsync(path, new { seats = 4 });
        Assert.AreEqual(HttpStatusCode.Conflict, invalid.StatusCode);
        Assert.AreEqual(3, await Visits());
        using var reduced = await client.PostAsJsonAsync(path, new { seats = 1 });
        reduced.EnsureSuccessStatusCode();
        var card = await reduced.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(1, card.GetProperty("seats").GetInt32());
        Assert.AreEqual(4, card.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(4, await Visits());
    }
}
