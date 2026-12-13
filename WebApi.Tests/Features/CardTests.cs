using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WebApi.Tests.Features;

public sealed partial class BookingTests
{
    [TestMethod]
    public async Task EarlierCardShowsCurrentBalanceAndCancellation()
    {
        var first = await Submit(1);
        string path = $"/enrollments/{first.GetProperty("id")}";
        await Submit(2);
        var card = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.AreEqual(2, card.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        using var cancelled = await client.PostAsync(path + "/cancel", null);
        cancelled.EnsureSuccessStatusCode();
        var after = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.AreEqual("cancelled", after.GetProperty("status").GetString());
        Assert.AreEqual(3, after.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(classId, after.GetProperty("class").GetProperty("id").GetInt64());
    }
}
