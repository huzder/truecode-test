using System.Text.Json;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class EnrollmentCancelAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    public async Task ECA_01_EarlyCancellationPreservesTheOtherBookingAndTheCard()
    {
        var user = await User();
        var training = await Class();
        var booking = await Enrollment(user, training, 2);
        var other = await Enrollment(user, training);
        var before = await FreeSeats(training);

        await ReadCancellation(Cancel(user, booking.Id), booking.Id, 2);
        var card = await Read(Details(user, booking.Id));
        Assert.AreEqual("cancelled", card.GetProperty("status").GetString());
        Assert.AreEqual(2, card.GetProperty("seats").GetInt32());
        Assert.AreEqual(other.Id, (await Enrollments(training, "active")).Single().Id);
        Assert.AreEqual(before + 2, await FreeSeats(training));
        Assert.AreEqual(6, await Visits(user));
    }

    [TestMethod]
    [DataRow("ECA-02", 7200, false, 30, 4, 2)]
    [DataRow("ECA-03", 7199, false, 30, 4, 0)]
    [DataRow("ECA-05", 3600, true, 30, 4, 2)]
    [DataRow("ECA-05", -3600, true, 30, 4, 2)]
    [DataRow("ECA-06", 10800, false, -1, 0, 2)]
    public async Task RefundRulesPreserveThePassValidity(string scenario, int seconds, bool clubCancelled,
        int validity, int visits, int refund)
    {
        var validUntil = Today.AddDays(validity);
        var user = await User(visits, validUntil);
        var training = await Class(2, Now.AddSeconds(seconds), clubCancelled);
        var booking = await Enrollment(user, training, 2);
        Assert.AreEqual(visits, await Visits(user), scenario);

        await ReadCancellation(Cancel(user, booking.Id), booking.Id, refund);

        Assert.AreEqual("cancelled", (await Enrollments(training)).Single().Status);
        Assert.AreEqual(2, await FreeSeats(training));
        var pass = await Pass(user);
        Assert.AreEqual(visits + refund, pass.RemainingVisits);
        Assert.AreEqual(validUntil, pass.ValidUntil);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    public async Task ECA_04_StartedClassRejectsCancellation(int seconds)
    {
        var user = await User();
        var training = await Class(starts: Now.AddSeconds(seconds));
        var booking = await Enrollment(user, training, 2);
        var before = await State(training, user);
        await Conflict(Cancel(user, booking.Id), "class-started");
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    [DataRow("ECA-07", 3, 2, true)]
    [DataRow("ECA-08", 1, 0, false)]
    public async Task RepeatingCancellationReplaysTheRefund(string scenario, int hours, int refund, bool afterStart)
    {
        var user = await User();
        var training = await Class(starts: Now.AddHours(hours));
        var booking = await Enrollment(user, training, 2);
        var first = await ReadCancellation(Cancel(user, booking.Id), booking.Id, refund);
        var before = await State(training, user);
        if (afterStart)
            Now = training.StartsAt;

        var repeat = await ReadCancellation(Cancel(user, booking.Id), booking.Id, refund);
        Assert.IsTrue(JsonElement.DeepEquals(first, repeat), scenario);
        Assert.AreEqual(before, await State(training, user));
        Assert.AreEqual(4 + refund, await Visits(user));
    }

    [TestMethod]
    public async Task ECA_09_MissingOrForeignBooking()
    {
        var owner = await User();
        var caller = await User();
        var training = await Class();
        var booking = await Enrollment(owner, training);
        var before = await State(training, owner, caller);

        await Status(Cancel(caller, booking.Id), 404);
        await Status(Cancel(caller, MissingId), 404);
        Assert.AreEqual(before, await State(training, owner, caller));
    }

    [TestMethod]
    public async Task ECA_10_InvalidId()
    {
        var user = await User();
        await Status(Send(HttpMethod.Post, "/enrollments/abc/cancel", user), 400);
    }

    [TestMethod]
    [DataRow("ECA-11", 1, 1, 1, false, false)]
    [DataRow("ECA-12", 3, 3, 2, false, false)]
    [DataRow("ECA-13", 1, 1, 1, true, false)]
    [DataRow("ECA-14", 1, 3, 1, false, true)]
    public async Task CancellationDistributesSeatsOnlyOnce(string scenario, int seats, int hours, int firstSeats,
        bool firstWithdrew, bool concurrent)
    {
        var owner = await User();
        var first = await User();
        var second = await User();
        var training = await Class(seats, Now.AddHours(hours));
        var booked = await Enrollment(owner, training, seats);
        var firstEntry = await Enrollment(first, training, firstSeats, "queued", Now.AddMinutes(-2));
        var secondEntry = await Enrollment(second, training, 1, "queued", Now.AddMinutes(-1));
        if (firstWithdrew)
            await Status(Withdraw(first, firstEntry.Id), 200);

        var refund = hours >= 2 ? seats : 0;
        var cancellation = ReadCancellation(Cancel(owner, booked.Id), booked.Id, refund);
        if (concurrent)
        {
            var repeat = ReadCancellation(Cancel(owner, booked.Id), booked.Id, refund);
            Assert.IsTrue(JsonElement.DeepEquals(await cancellation, await repeat));
        }
        await cancellation;

        var promoted = await Enrollments(training, "active");
        var expectedOwners = seats == 3 ? new[] { first.Id, second.Id } : [firstWithdrew ? second.Id : first.Id];
        CollectionAssert.AreEquivalent(expectedOwners, promoted.Select(row => row.UserId).ToArray(), scenario);
        Assert.AreEqual(seats, promoted.Sum(row => row.Seats));
        Assert.AreEqual(4 + refund, await Visits(owner));
        Assert.AreEqual(firstWithdrew ? 4 : 4 - firstSeats, await Visits(first));
        Assert.AreEqual(firstWithdrew || seats == 3 ? 3 : 4, await Visits(second));
        CollectionAssert.AreEqual(seats == 3 || firstWithdrew ? Array.Empty<long>() : [secondEntry.Id],
            (await Enrollments(training, "queued")).Select(row => row.Id).ToArray());
    }

    internal static async Task<JsonElement> ReadCancellation(Task<HttpResponseMessage> response, long id, int refund)
    {
        var json = await Read(response);
        Fields(json, "id", "status", "refundedVisits");
        Assert.AreEqual(id, json.GetProperty("id").GetInt64());
        Assert.AreEqual("cancelled", json.GetProperty("status").GetString());
        Assert.AreEqual(refund, json.GetProperty("refundedVisits").GetInt32());
        return json;
    }
}
