using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WebApi.Tests.Features;

public sealed partial class BookingTests
{
    [TestMethod]
    [DataRow("/enrollments")]
    [DataRow("/enrollments/waitlist")]
    [DataRow("/enrollments/1/seats")]
    public async Task MissingBodyReturnsBadRequestBeforeMediaTypeSelection(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(400, problem.GetProperty("status").GetInt32());
        Assert.AreEqual(5, await Visits());
    }
}
