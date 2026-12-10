using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class BookingPolicyAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RejectedIdempotencyKeyCanBeUsedForTheNextRequest(bool waitlist)
    {
        var user = await User();
        var owner = await User();
        var training = await Class(2);
        var occupied = await Enrollment(owner, training);
        var key = NewKey();

        if (waitlist)
        {
            await Conflict(Join(user, training, key: key), "seats-available");
            await Status(Resize(owner, occupied, 2), 200);
            await WaitlistJoinAcceptanceTests.ReadJoin(Join(user, training, key: key), training, 1, 1, Now);
            Assert.HasCount(1, await Enrollments(training, "queued"));
            Assert.AreEqual(4, await Visits(user));
        }
        else
        {
            await Conflict(Create(user, training, 2, key), "capacity-exceeded");
            await Status(Cancel(owner, occupied.Id), 200);
            var created = await Read(Create(user, training, 2, key), 201);
            var booking = (await Enrollments(training, "active")).Single();
            Assert.AreEqual(booking.Id, created.GetProperty("id").GetInt64());
            Assert.AreEqual(booking.Seats, created.GetProperty("seats").GetInt32());
            Assert.AreEqual(user.Id, booking.UserId);
            Assert.AreEqual(2, await Visits(user));
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task IdempotencyReplaysTheOriginalReplyAndRejectsChangedRequests(bool waitlist)
    {
        var user = await User();
        var owner = await User();
        var training = await Class(1);
        var key = NewKey();
        var position = 1;
        if (waitlist)
        {
            await Enrollment(owner, training);
            await WaitlistJoinAcceptanceTests.ReadJoin(Join(owner, training), training, 1, 1, Now);
            position = 2;
        }

        var first = await Read(waitlist ? Join(user, training, key: key) : Create(user, training, key: key), 201);
        if (waitlist)
        {
            var head = (await Enrollments(training, "queued")).First();
            await Status(Withdraw(owner, head.Id), 200);
            Assert.AreEqual(position, first.GetProperty("position").GetInt32());
        }
        Now = Now.AddMinutes(1);
        var before = await State(training, user, owner);
        var replay = await Read(waitlist ? Join(user, training, key: key) : Create(user, training, key: key), 201);
        Assert.IsTrue(JsonElement.DeepEquals(first, replay));

        await Conflict(waitlist ? Join(user, training, 2, key) : Create(user, training, 2, key), "idempotency-key-conflict");
        Assert.AreEqual(before, await State(training, user, owner));

        var redis = Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var operation = waitlist ? "waitlist-join" : "enrollment-create";
        var redisKey = $"fitness-club:idempotency:{operation}:{user.Id}:{key}";
        Assert.IsTrue(await redis.KeyExistsAsync(redisKey));
        Assert.IsNull(await redis.KeyTimeToLiveAsync(redisKey));
    }

    [TestMethod]
    public async Task ReducingSeatsSkipsIneligibleEntriesAndKeepsTheFirstEligibleGroupsPriority()
    {
        var owner = await User();
        var expired = await User(validUntil: Today.AddDays(-1));
        var exhausted = await User(0);
        var oversized = await User(5);
        var first = await User(3);
        var following = await User(1);
        var training = await Class(4);
        var booking = await Enrollment(owner, training, 2);
        var expectedQueue = new[]
        {
            await Enrollment(expired, training, status: "queued", created: Now.AddMinutes(-5)),
            await Enrollment(exhausted, training, status: "queued", created: Now.AddMinutes(-4)),
            await Enrollment(oversized, training, 5, "queued", Now.AddMinutes(-3)),
            await Enrollment(first, training, 3, "queued", Now.AddMinutes(-2)),
            await Enrollment(following, training, status: "queued", created: Now.AddMinutes(-1))
        };

        var resized = await Read(Resize(owner, booking, 1));
        Assert.AreEqual(1, resized.GetProperty("seats").GetInt32());
        Assert.AreEqual(5, Remaining(resized));
        var active = await Enrollments(training, "active");
        Assert.HasCount(2, active);
        Assert.AreEqual(3, active.Single(row => row.UserId == first.Id).Seats);
        Assert.AreEqual(0, await Visits(first));
        Assert.AreEqual(1, await Visits(following));
        Assert.AreEqual(0, await FreeSeats(training));
        CollectionAssert.AreEqual(expectedQueue.Where(row => row.UserId != first.Id).Select(row => row.Id).ToArray(),
            (await Enrollments(training, "queued")).Select(row => row.Id).ToArray());
    }

    [TestMethod]
    public async Task TiedQueueTimestampsUseTheEarlierIdAndDoNotLetAnEligibleFollowerSkipTheHead()
    {
        var owner = await User();
        var head = await User();
        var next = await User();
        var training = await Class(3);
        var booking = await Enrollment(owner, training, 3);
        var first = await Enrollment(head, training, 2, "queued", Now.AddMinutes(-1));
        var second = await Enrollment(next, training, 1, "queued", Now.AddMinutes(-1));

        await Status(Resize(owner, booking, 2), 200);
        Assert.AreEqual(owner.Id, (await Enrollments(training, "active")).Single().UserId);
        CollectionAssert.AreEqual(new[] { first.Id, second.Id }, (await Enrollments(training, "queued")).Select(x => x.Id).ToArray());

        await Status(Resize(owner, booking, 1), 200);
        Assert.AreEqual(2, (await Enrollments(training, "active")).Single(row => row.UserId == head.Id).Seats);
        Assert.AreEqual(second.Id, (await Enrollments(training, "queued")).Single().Id);
    }

    [TestMethod]
    [DataRow(180, false, true)]
    [DataRow(180, true, false)]
    [DataRow(0, false, false)]
    public async Task WithdrawalRedistributesExistingFreeSeatsOnlyForUpcomingNonCancelledClasses(
        int minutes, bool cancelled, bool promotes)
    {
        var owner = await User();
        var head = await User();
        var next = await User();
        var training = await Class(2, Now.AddMinutes(minutes), cancelled);
        await Enrollment(owner, training);
        var withdrawn = await Enrollment(head, training, 2, "queued", Now.AddMinutes(-2));
        var remaining = await Enrollment(next, training, status: "queued", created: Now.AddMinutes(-1));

        await WaitlistCancelAcceptanceTests.ReadWithdrawal(Withdraw(head, withdrawn.Id), withdrawn.Id);

        var bookings = await Enrollments(training, "active");
        var rows = await Enrollments(training);
        Assert.AreEqual("queue-cancelled", rows.Single(row => row.Id == withdrawn.Id).Status);
        Assert.AreEqual(promotes ? "queue-promoted" : "queued", rows.Single(row => row.Id == remaining.Id).Status);
        Assert.AreEqual(promotes, bookings.Any(row => row.UserId == next.Id));
        Assert.AreEqual(promotes ? 3 : 4, await Visits(next));
        Assert.AreEqual(4, await Visits(head));
    }

    [TestMethod]
    [DataRow("resize", "cancelled", true, 0, "enrollment-cancelled")]
    [DataRow("resize", "active", true, 0, "class-cancelled")]
    [DataRow("resize", "active", false, 180, "capacity-exceeded")]
    [DataRow("create", "active", false, 180, "capacity-exceeded")]
    [DataRow("create", "active", false, 180, "pass-expired")]
    [DataRow("join", "active", false, 180, "already-waiting")]
    public async Task MultipleRejectionReasonsFollowTheSpecifiedPriority(string operation, string bookingStatus,
        bool cancelled, int minutes, string reason)
    {
        var user = await User(0, Today.AddDays(-1));
        var capacity = reason is "pass-expired" or "already-waiting" ? 2 : 1;
        var training = await Class(capacity, Now.AddMinutes(minutes), cancelled);
        var booking = await Enrollment(user, training, status: bookingStatus);
        if (operation == "join")
            await Enrollment(user, training, status: "queued");
        var before = await State(training, user);

        var response = operation switch
        {
            "create" => Create(user, training),
            "join" => Join(user, training),
            _ => Resize(user, booking, 2)
        };
        await Conflict(response, reason);
        Assert.AreEqual(before, await State(training, user));
    }
}
