using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WebApi.Tests.Features;

public sealed partial class BookingTests
{
    [TestMethod]
    public async Task WaitingCostsNothingUntilCancellationPromotesTheEntry()
    {
        var reservation = await Submit(3);
        const string path = "/enrollments/waitlist";
        var ticket = await Submit(2, path, "group");
        Assert.AreEqual(1, ticket.GetProperty("position").GetInt32());
        Assert.AreEqual(2, await Visits());

        using var cancellation = await client.PostAsync($"/enrollments/{reservation.GetProperty("id")}/cancel", null);
        cancellation.EnsureSuccessStatusCode();
        Assert.AreEqual(3, await Visits());
        var replay = await Submit(2, path, "group");
        Assert.IsTrue(JsonElement.DeepEquals(ticket, replay));
        Assert.AreEqual(3, await Visits());
    }
}
