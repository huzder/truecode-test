using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WebApi.Tests.Features;

public sealed partial class BookingTests
{
    [TestMethod]
    public async Task SimultaneousCancellationsReturnOneRefund()
    {
        var booking = await Submit(3);
        string path = $"/enrollments/{booking.GetProperty("id")}/cancel";
        var results = await Task.WhenAll(client.PostAsync(path, null), client.PostAsync(path, null));
        foreach (var response in results)
        {
            using (response)
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                var body = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.AreEqual(3, body.GetProperty("refundedVisits").GetInt32());
            }
        }
        Assert.AreEqual(5, await Visits());
    }
}
