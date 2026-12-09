using System.Text.Json;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class WaitlistCancelAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    public async Task WCA_01_WithdrawChangesOnlyTheQueue()
    {
        var user = await User();
        var owner = await User();
        var training = await Class(1);
        var booking = await Enrollment(owner, training);
        var entry = await Enrollment(user, training, 2, "queued");

        await ReadWithdrawal(Withdraw(user, entry.Id), entry.Id);

        Assert.HasCount(0, await Enrollments(training, "queued"));
        Assert.AreEqual("queue-cancelled", (await Enrollments(training)).Single(row => row.Id == entry.Id).Status);
        Assert.AreEqual(booking.Id, (await Enrollments(training, "active")).Single().Id);
        Assert.AreEqual(0, await FreeSeats(training));
        Assert.AreEqual(4, await Visits(user));
        Assert.AreEqual(4, await Visits(owner));
    }

    [TestMethod]
    public async Task WCA_02_RemovingTheMiddleEntryPreservesOrderAndTheOtherClass()
    {
        var owner = await User();
        var users = new[] { await User(), await User(), await User(), await User() };
        var training = await Class(1);
        var other = await Class(1);
        await Enrollment(owner, training);
        await Enrollment(owner, other);
        var entries = new long[users.Length];
        for (var index = 0; index < users.Length; index++)
            entries[index] = (await Enrollment(users[index], training, status: "queued", created: Now.AddMinutes(index - 4))).Id;
        await Enrollment(users[1], other, status: "queued");
        var otherBefore = await State(other, users[1]);

        await ReadWithdrawal(Withdraw(users[1], entries[1]), entries[1]);

        CollectionAssert.AreEqual(new[] { entries[0], entries[2], entries[3] },
            (await Enrollments(training, "queued")).Select(row => row.Id).ToArray());
        Assert.AreEqual(otherBefore, await State(other, users[1]));
    }

    [TestMethod]
    public async Task WCA_03_WithdrawnEntryCannotClaimASeatFreedLater()
    {
        var owner = await User();
        var first = await User();
        var second = await User();
        var training = await Class(1);
        var booking = await Enrollment(owner, training);
        var withdrawn = await Enrollment(first, training, status: "queued", created: Now.AddMinutes(-2));
        var remaining = await Enrollment(second, training, status: "queued", created: Now.AddMinutes(-1));
        await ReadWithdrawal(Withdraw(first, withdrawn.Id), withdrawn.Id);

        await Status(Cancel(owner, booking.Id), 200);

        Assert.AreEqual(second.Id, (await Enrollments(training, "active")).Single().UserId);
        Assert.AreEqual("queue-promoted", (await Enrollments(training)).Single(row => row.Id == remaining.Id).Status);
        Assert.AreEqual(4, await Visits(first));
        Assert.AreEqual(3, await Visits(second));
    }

    [TestMethod]
    public async Task WCA_04_WithdrawLeavesTheUsersOwnBookingIntact()
    {
        var user = await User();
        var training = await Class(1);
        var booking = await Enrollment(user, training);
        var entry = await Enrollment(user, training, 2, "queued");
        var before = await Read(Details(user, booking.Id));

        await ReadWithdrawal(Withdraw(user, entry.Id), entry.Id);

        Assert.IsTrue(JsonElement.DeepEquals(before, await Read(Details(user, booking.Id))));
        Assert.AreEqual(4, await Visits(user));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task WCA_05_WithdrawalReplaysBeforeAndAfterClassStart(bool afterStart)
    {
        var user = await User();
        var owner = await User();
        var training = await Class(1);
        await Enrollment(owner, training);
        var entry = await Enrollment(user, training, status: "queued");
        var first = await ReadWithdrawal(Withdraw(user, entry.Id), entry.Id);
        var before = await State(training, owner, user);
        if (afterStart)
            Now = training.StartsAt.AddMinutes(1);

        Assert.IsTrue(JsonElement.DeepEquals(first, await ReadWithdrawal(Withdraw(user, entry.Id), entry.Id)));
        Assert.AreEqual(before, await State(training, owner, user));
    }

    [TestMethod]
    public async Task WCA_06_RepeatingWithdrawalDoesNotCancelNewEntry()
    {
        var user = await User();
        var training = await Class(1);
        await Enrollment(await User(), training);
        var old = await Enrollment(user, training, status: "queued");
        var first = await ReadWithdrawal(Withdraw(user, old.Id), old.Id);
        var current = await WaitlistJoinAcceptanceTests.ReadJoin(Join(user, training), training, 1, 1, Now);

        Assert.IsTrue(JsonElement.DeepEquals(first, await ReadWithdrawal(Withdraw(user, old.Id), old.Id)));
        Assert.AreEqual(current, (await Enrollments(training, "queued")).Single().Id);
    }

    [TestMethod]
    [DataRow("queued")]
    [DataRow("queue-cancelled")]
    public async Task WCA_07_ForeignEntriesAppearMissing(string status)
    {
        var owner = await User();
        var caller = await User();
        var training = await Class();
        var entry = await Enrollment(owner, training, status: status);
        var before = await State(training, owner, caller);

        await Status(Withdraw(caller, entry.Id), 404);
        Assert.AreEqual(before, await State(training, owner, caller));
    }

    [TestMethod]
    public async Task WCA_08_MissingNumericIdPreservesQueue()
    {
        var user = await User();
        var training = await Class();
        await Enrollment(user, training, status: "queued");
        var before = await State(training, user);

        await Status(Withdraw(user, MissingId), 404);
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    [DataRow("abc")]
    [DataRow("1.5")]
    [DataRow("9223372036854775808")]
    public async Task WCA_09_InvalidIdPreservesQueue(string id)
    {
        var user = await User();
        var training = await Class();
        await Enrollment(user, training, status: "queued");
        var before = await State(training, user);

        await Status(Send(HttpMethod.Post, $"/enrollments/waitlist/{id}/cancel", user), 400);
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    public async Task WCA_10_ConcurrentWithdrawalsOnlyRemoveOneQueueEntry()
    {
        var owner = await User();
        var user = await User();
        var second = await User();
        var third = await User();
        var training = await Class(1);
        var booked = await Enrollment(owner, training);
        var first = await Enrollment(user, training, status: "queued", created: Now.AddMinutes(-3));
        var secondEntry = await Enrollment(second, training, status: "queued", created: Now.AddMinutes(-2));
        var thirdEntry = await Enrollment(third, training, status: "queued", created: Now.AddMinutes(-1));

        var replies = await Task.WhenAll(
            ReadWithdrawal(Withdraw(user, first.Id), first.Id), ReadWithdrawal(Withdraw(user, first.Id), first.Id));
        Assert.IsTrue(JsonElement.DeepEquals(replies[0], replies[1]));
        CollectionAssert.AreEqual(new[] { secondEntry.Id, thirdEntry.Id },
            (await Enrollments(training, "queued")).Select(row => row.Id).ToArray());
        Assert.AreEqual(booked.Id, (await Enrollments(training, "active")).Single().Id);
        foreach (var customer in new[] { owner, user, second, third })
            Assert.AreEqual(4, await Visits(customer));
    }

    [TestMethod]
    public async Task WCA_11_ConcurrentWithdrawalAndFreedSeatHaveAConsistentOutcome()
    {
        var owner = await User(0);
        var user = await User(1);
        var training = await Class(1);
        var booked = await Enrollment(owner, training);
        var entry = await Enrollment(user, training, status: "queued");

        var withdrawal = Withdraw(user, entry.Id);
        var cancellation = EnrollmentCancelAcceptanceTests.ReadCancellation(Cancel(owner, booked.Id), booked.Id, 1);
        using var result = await withdrawal;
        await cancellation;

        var active = await Enrollments(training, "active");
        var queue = (await Enrollments(training)).Single(row => row.Id == entry.Id);
        if ((int)result.StatusCode == 200)
        {
            await ReadWithdrawal(Task.FromResult(result), entry.Id);
            Assert.AreEqual("queue-cancelled", queue.Status);
            Assert.HasCount(0, active);
            Assert.AreEqual(1, await Visits(user));
        }
        else
        {
            await Conflict(Task.FromResult(result), "waitlist-already-promoted");
            Assert.AreEqual("queue-promoted", queue.Status);
            Assert.AreEqual(user.Id, active.Single().UserId);
            Assert.AreEqual(0, await Visits(user));
        }
        Assert.IsTrue(await FreeSeats(training) >= 0);
        Assert.AreEqual(1, await Visits(owner));
    }

    internal static async Task<JsonElement> ReadWithdrawal(Task<HttpResponseMessage> response, long id)
    {
        var json = await Read(response);
        Fields(json, "id", "status");
        Assert.AreEqual(id, json.GetProperty("id").GetInt64());
        Assert.AreEqual("cancelled", json.GetProperty("status").GetString());
        return json;
    }
}
