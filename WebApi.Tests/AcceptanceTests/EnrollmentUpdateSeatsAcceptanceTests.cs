using System.Text.Json;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class EnrollmentUpdateSeatsAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    public async Task EUS_01_IncreaseReturnsTheCurrentFullCard()
    {
        var user = await User(2);
        var room = await Room("Resize room");
        var training = await Class(4, room: room);
        var booking = await Enrollment(user, training, 2);
        var before = await Read(Details(user, booking.Id));

        var after = await Read(Resize(user, booking, 4));

        EnrollmentDetailsAcceptanceTests.AssertCard(after, booking, training, room, 4, 0, Today.AddDays(30));
        Assert.AreEqual(before.GetProperty("createdAt").GetString(), after.GetProperty("createdAt").GetString());
        Assert.IsTrue(JsonElement.DeepEquals(after, await Read(Details(user, booking.Id))));
        Assert.AreEqual(0, await FreeSeats(training));
        Assert.AreEqual(0, await Visits(user));
    }

    [TestMethod]
    [DataRow("EUS-02", 3, 4, 30, 6)]
    [DataRow("EUS-03", 2, 4, -1, 5)]
    [DataRow("EUS-03", 2, 0, 30, 1)]
    [DataRow("EUS-03", 2, 0, -1, 1)]
    public async Task ReducingSeatsRefundsTheDifference(string scenario, int originalSeats, int visits,
        int validity, int expectedVisits)
    {
        var user = await User(visits, Today.AddDays(validity));
        var training = await Class(originalSeats);
        var booking = await Enrollment(user, training, originalSeats);
        var card = await Read(Resize(user, booking, 1));

        Assert.AreEqual(1, card.GetProperty("seats").GetInt32(), scenario);
        Assert.AreEqual(originalSeats - 1, await FreeSeats(training));
        Assert.AreEqual(expectedVisits, Remaining(card));
        Assert.AreEqual(expectedVisits, await Visits(user));
    }

    [TestMethod]
    public async Task EUS_04_SameSeatsWithExpiredEmptyPassReturnsUnchangedCard()
    {
        var user = await User(0, Today.AddDays(-1));
        var training = await Class(2);
        var booking = await Enrollment(user, training, 2);
        var state = await State(training, user);
        var card = await Read(Details(user, booking.Id));

        Assert.IsTrue(JsonElement.DeepEquals(card, await Read(Resize(user, booking, 2))));
        Assert.AreEqual(state, await State(training, user));
    }

    [TestMethod]
    [DataRow("EUS-05", 3, 2, 30, 180, false, "active", 4, "capacity-exceeded")]
    [DataRow("EUS-06", 4, 1, 30, 180, false, "active", 4, "pass-exhausted")]
    [DataRow("EUS-08", 4, 4, -1, 180, false, "active", 3, "pass-expired")]
    [DataRow("EUS-09", 4, 4, 30, 0, false, "active", 1, "class-started")]
    [DataRow("EUS-09", 4, 4, 30, 0, false, "active", 2, "class-started")]
    [DataRow("EUS-09", 4, 4, 30, 0, false, "active", 3, "class-started")]
    [DataRow("EUS-10", 4, 4, 30, 180, true, "active", 1, "class-cancelled")]
    [DataRow("EUS-10", 4, 4, 30, 180, true, "active", 2, "class-cancelled")]
    [DataRow("EUS-10", 4, 4, 30, 180, true, "active", 3, "class-cancelled")]
    [DataRow("EUS-11", 4, 4, 30, 180, false, "cancelled", 1, "enrollment-cancelled")]
    [DataRow("EUS-11", 4, 4, 30, 180, false, "cancelled", 2, "enrollment-cancelled")]
    [DataRow("EUS-11", 4, 4, 30, 180, false, "cancelled", 3, "enrollment-cancelled")]
    public async Task InvalidResizeLeavesTheBookingAndPassUnchanged(string scenario, int capacity, int visits,
        int validity, int minutes, bool cancelled, string bookingStatus, int seats, string reason)
    {
        var user = await User(visits, Today.AddDays(validity));
        var training = await Class(capacity, Now.AddMinutes(minutes), cancelled);
        var booking = await Enrollment(user, training, 2, bookingStatus);
        var before = await State(training, user);

        await Conflict(Resize(user, booking, seats), reason);
        Assert.AreEqual(before, await State(training, user), scenario);
    }

    [TestMethod]
    public async Task EUS_07_IncreaseOnTheLastUtcDayOfThePass()
    {
        var user = await User(1, Today);
        var training = await Class(2, Now.AddDays(3));
        var booking = await Enrollment(user, training);
        var result = await Read(Resize(user, booking, 2));

        Assert.AreEqual(2, result.GetProperty("seats").GetInt32());
        Assert.AreEqual(0, Remaining(result));
        Assert.AreEqual(0, await Visits(user));
    }

    [TestMethod]
    public async Task EUS_12_MissingAndForeignBookingsReturnNotFound()
    {
        var owner = await User();
        var caller = await User();
        var training = await Class();
        var booking = await Enrollment(owner, training);
        var before = await State(training, owner, caller);

        await Status(Resize(caller, booking, 2), 404);
        await Status(Send(HttpMethod.Post, $"/enrollments/{MissingId}/seats", caller, """{"seats":2}"""), 404);
        Assert.AreEqual(before, await State(training, owner, caller));
    }

    [TestMethod]
    [DataRow("{}", false)]
    [DataRow("{\"seats\":0}", false)]
    [DataRow("{\"seats\":-1}", false)]
    [DataRow("{\"seats\":1.5}", false)]
    [DataRow("{\"seats\":2147483648}", false)]
    [DataRow("{\"seats\":2}", true)]
    public async Task EUS_13_InvalidSeatsOrRouteId(string json, bool invalidId)
    {
        var user = await User();
        var training = await Class();
        var booking = await Enrollment(user, training);
        var before = await State(training, user);
        var id = invalidId ? "abc" : booking.Id.ToString();

        await Status(Send(HttpMethod.Post, $"/enrollments/{id}/seats", user, json), 400);
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    public async Task EUS_14_RepeatingIncreaseDoesNotDebitAgain()
    {
        var user = await User(4);
        var training = await Class();
        var booking = await Enrollment(user, training, 2);
        var first = await Read(Resize(user, booking, 3));
        var before = await State(training, user);

        Assert.IsTrue(JsonElement.DeepEquals(first, await Read(Resize(user, booking, 3))));
        Assert.AreEqual(3, first.GetProperty("seats").GetInt32());
        Assert.AreEqual(3, await Visits(user));
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    public async Task EUS_15_ConcurrentIncreasesCompeteForTheLastSeat()
    {
        var first = await User();
        var second = await User();
        var training = await Class(3);
        var firstBooking = await Enrollment(first, training);
        var secondBooking = await Enrollment(second, training);
        var responses = await Task.WhenAll(Resize(first, firstBooking, 2), Resize(second, secondBooking, 2));

        var winner = Array.FindIndex(responses, response => (int)response.StatusCode == 200);
        Assert.IsTrue(winner >= 0);
        Assert.AreEqual(2, (await Read(Task.FromResult(responses[winner]))).GetProperty("seats").GetInt32());
        await Conflict(Task.FromResult(responses[1 - winner]), "capacity-exceeded");
        Assert.AreEqual(0, await FreeSeats(training));
        Assert.AreEqual(winner == 0 ? 3 : 4, await Visits(first));
        Assert.AreEqual(winner == 1 ? 3 : 4, await Visits(second));
    }
}
