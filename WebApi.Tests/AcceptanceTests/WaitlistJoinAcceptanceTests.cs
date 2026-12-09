using System.Text.Json;
using DataAccessLayer.Entities;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class WaitlistJoinAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    [DataRow("WJO-01", 6, 1, false)]
    [DataRow("WJO-02", 5, 3, false)]
    [DataRow("WJO-04", 6, 1, true)]
    public async Task JoinPersistsTheRequestedSeatsWithoutChangingBookingsOrVisits(string scenario,
        int occupied, int seats, bool hasOwnBooking)
    {
        var user = await User();
        var owner = await User();
        var training = await Class(6);
        var booked = await Enrollment(hasOwnBooking ? user : owner, training, occupied);

        var id = await ReadJoin(Join(user, training, seats), training, seats, 1, Now);
        var entry = (await Enrollments(training, "queued")).Single();
        Assert.AreEqual(id, entry.Id, scenario);
        Assert.AreEqual(user.Id, entry.UserId);
        Assert.AreEqual(seats, entry.Seats);
        var active = (await Enrollments(training, "active")).Single();
        Assert.AreEqual(booked.Id, active.Id);
        Assert.AreEqual(occupied, active.Seats);
        Assert.AreEqual(6 - occupied, await FreeSeats(training));
        Assert.AreEqual(4, await Visits(user));
        Assert.AreEqual(4, await Visits(owner));
    }

    [TestMethod]
    public async Task WJO_03_ExactAvailableCapacityRejectsWaiting()
    {
        var user = await User();
        var training = await Class(2);
        var before = await State(training, user);

        await Conflict(Join(user, training, 2), "seats-available");
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    public async Task WJO_05_CancelledEntriesDoNotCountTowardsPosition()
    {
        var user = await User();
        var other = await User();
        var owner = await User();
        var training = await Class(1);
        await Enrollment(owner, training);
        await Enrollment(other, training, status: "queue-cancelled", created: Now.AddMinutes(-2));
        var first = await Enrollment(other, training, status: "queued", created: Now.AddMinutes(-1));

        var id = await ReadJoin(Join(user, training), training, 1, 2, Now);
        CollectionAssert.AreEqual(new[] { first.Id, id }, (await Enrollments(training, "queued")).Select(x => x.Id).ToArray());
    }

    [TestMethod]
    public async Task WJO_06_NewKeyCannotReplaceAnExistingEntry()
    {
        var user = await User();
        var owner = await User();
        var training = await Class(1);
        await Enrollment(owner, training);
        await ReadJoin(Join(user, training), training, 1, 1, Now);
        var before = await State(training, owner, user);

        await Conflict(Join(user, training, 2), "already-waiting");
        Assert.AreEqual(before, await State(training, owner, user));
    }

    [TestMethod]
    public async Task WJO_07_SameUserCanWaitForIndependentClasses()
    {
        var user = await User();
        var owner = await User();
        var first = await Class(1);
        var second = await Class(1);
        await Enrollment(owner, first);
        await Enrollment(owner, second);
        var firstEntry = await Enrollment(user, first, status: "queued", created: Now.AddMinutes(-1));

        var secondId = await ReadJoin(Join(user, second), second, 1, 1, Now);
        Assert.AreEqual(firstEntry.Id, (await Enrollments(first, "queued")).Single().Id);
        Assert.AreEqual(secondId, (await Enrollments(second, "queued")).Single().Id);
    }

    [TestMethod]
    public async Task WJO_08_JoiningAgainAfterWithdrawalGoesToTheEnd()
    {
        var user = await User();
        var first = await User();
        var second = await User();
        var owner = await User();
        var training = await Class(1);
        await Enrollment(owner, training);
        var prior = await Enrollment(user, training, status: "queued", created: Now.AddMinutes(-3));
        var firstEntry = await Enrollment(first, training, status: "queued", created: Now.AddMinutes(-2));
        var secondEntry = await Enrollment(second, training, status: "queued", created: Now.AddMinutes(-1));
        await Status(Withdraw(user, prior.Id), 200);

        var newId = await ReadJoin(Join(user, training), training, 1, 3, Now);
        CollectionAssert.AreEqual(new[] { firstEntry.Id, secondEntry.Id, newId },
            (await Enrollments(training, "queued")).Select(x => x.Id).ToArray());
    }

    [TestMethod]
    [DataRow("WJO-09", 0, false, "class-started")]
    [DataRow("WJO-09", -1, false, "class-started")]
    [DataRow("WJO-10", 180, true, "class-cancelled")]
    public async Task StartedOrCancelledClassRejectsWaiting(string scenario, int minutes, bool cancelled, string reason)
    {
        var user = await User();
        var training = await Class(1, Now.AddMinutes(minutes), cancelled);
        await Enrollment(await User(), training);
        var before = await State(training, user);

        await Conflict(Join(user, training), reason);
        Assert.AreEqual(before, await State(training, user), scenario);
    }

    [TestMethod]
    public async Task WJO_11_MissingClassDoesNotCreateAnEntry()
    {
        var user = await User();
        var training = await Class();
        var before = await State(training, user);

        await Status(Join(user, new Class { Id = MissingId }), 404);
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    [DataRow("WJO-12", "{\"classId\":CLASS,\"seats\":0}")]
    [DataRow("WJO-12", "{\"classId\":CLASS,\"seats\":-1}")]
    [DataRow("WJO-12", "{\"classId\":CLASS,\"seats\":1.5}")]
    [DataRow("WJO-12", "{\"classId\":CLASS,\"seats\":2147483648}")]
    [DataRow("WJO-12", "{\"classId\":CLASS,\"seats\":null}")]
    [DataRow("WJO-12", "{\"classId\":CLASS,\"seats\":\"abc\"}")]
    [DataRow("WJO-13", null)]
    [DataRow("WJO-13", "{")]
    [DataRow("WJO-13", "{\"seats\":1}")]
    [DataRow("WJO-13", "{\"classId\":CLASS}")]
    [DataRow("WJO-13", "{\"classId\":\"abc\",\"seats\":1}")]
    [DataRow("WJO-13", "{\"classId\":1.5,\"seats\":1}")]
    public async Task InvalidSeatsClassOrBody(string scenario, string? json)
    {
        var user = await User();
        var training = await Class(1);
        await Enrollment(await User(), training);
        var before = await State(training, user);

        await Status(Send(HttpMethod.Post, "/enrollments/waitlist", user, json?.Replace("CLASS", training.Id.ToString()), NewKey()), 400);
        Assert.AreEqual(before, await State(training, user), scenario);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  ")]
    public async Task WJO_14_KeyIsRequired(string? key)
    {
        var user = await User();
        var training = await Class(1);
        await Enrollment(await User(), training);
        var before = await State(training, user);

        await Status(Send(HttpMethod.Post, "/enrollments/waitlist", user, SeatsBody(training, 1), key), 400);
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    public async Task WJO_15_ExtraFieldsCannotOverrideTokenOwner()
    {
        var user = await User();
        var other = await User();
        var training = await Class(1);
        await Enrollment(await User(), training);
        var first = await Enrollment(other, training, status: "queued", created: Now.AddMinutes(-1));
        var json = JsonSerializer.Serialize(new { classId = training.Id, seats = 1, userId = other.Id });

        var id = await ReadJoin(Send(HttpMethod.Post, "/enrollments/waitlist", user, json, NewKey()), training, 1, 2, Now);
        var entries = await Enrollments(training, "queued");
        CollectionAssert.AreEqual(new[] { first.Id, id }, entries.Select(x => x.Id).ToArray());
        CollectionAssert.AreEqual(new[] { other.Id, user.Id }, entries.Select(x => x.UserId).ToArray());
        Assert.AreEqual(first.Seats, entries[0].Seats);
    }

    [TestMethod]
    public async Task WJO_16_ConcurrentJoinsWithDifferentKeysLeaveOneEntry()
    {
        var user = await User();
        var owner = await User();
        var training = await Class(1);
        var active = await Enrollment(owner, training);
        var replies = await Task.WhenAll(Join(user, training), Join(user, training));

        var winner = Array.FindIndex(replies, response => (int)response.StatusCode == 201);
        Assert.IsTrue(winner >= 0);
        var id = await ReadJoin(Task.FromResult(replies[winner]), training, 1, 1, Now);
        await Conflict(Task.FromResult(replies[1 - winner]), "already-waiting");
        Assert.AreEqual(id, (await Enrollments(training, "queued")).Single().Id);
        Assert.AreEqual(active.Id, (await Enrollments(training, "active")).Single().Id);
        Assert.AreEqual(4, await Visits(user));
        Assert.AreEqual(4, await Visits(owner));
    }

    [TestMethod]
    public async Task WJO_17_FirstCustomerGetsTheFreedSeatBeforeCancellationReturns()
    {
        var owner = await User();
        var first = await User();
        var second = await User();
        var training = await Class(1);
        var booking = await Enrollment(owner, training);
        await ReadJoin(Join(first, training), training, 1, 1, Now);
        Now = Now.AddMinutes(1);
        var secondId = await ReadJoin(Join(second, training), training, 1, 2, Now);

        await Status(Cancel(owner, booking.Id), 200);
        var promotion = (await Enrollments(training, "active")).Single();
        Assert.AreEqual(first.Id, promotion.UserId);
        Assert.AreEqual(1, promotion.Seats);
        Assert.AreEqual(secondId, (await Enrollments(training, "queued")).Single().Id);
        Assert.AreEqual(3, await Visits(first));
        Assert.AreEqual(4, await Visits(second));
        Assert.AreEqual(0, await FreeSeats(training));
    }

    internal static async Task<long> ReadJoin(Task<HttpResponseMessage> response, Class training, int seats, int position, DateTime now)
    {
        var json = await Read(response, 201);
        Fields(json, "id", "classId", "seats", "position", "createdAt");
        Assert.AreEqual(training.Id, json.GetProperty("classId").GetInt64());
        Assert.AreEqual(seats, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(position, json.GetProperty("position").GetInt32());
        Utc(json, "createdAt", now);
        return json.GetProperty("id").GetInt64();
    }
}
