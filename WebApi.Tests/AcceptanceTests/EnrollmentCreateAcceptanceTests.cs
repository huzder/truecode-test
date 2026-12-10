using DataAccessLayer.Entities;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class EnrollmentCreateAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    public async Task ECR_01_OneSeat()
    {
        var user = await User();
        var training = await Class();
        var response = await Read(Create(user, training), 201);

        Fields(response, "id", "classId", "seats", "createdAt", "status");
        Assert.AreEqual(training.Id, response.GetProperty("classId").GetInt64());
        Assert.AreEqual(1, response.GetProperty("seats").GetInt32());
        Assert.AreEqual("active", response.GetProperty("status").GetString());
        Utc(response, "createdAt", Now);
        var booking = (await Enrollments(training, "active")).Single();
        Assert.AreEqual(response.GetProperty("id").GetInt64(), booking.Id);
        Assert.AreEqual(user.Id, booking.UserId);
        Assert.AreEqual(1, booking.Seats);
        Assert.AreEqual(4, await FreeSeats(training));
        Assert.AreEqual(3, await Visits(user));
    }

    [TestMethod]
    public async Task ECR_02_GuestsUseExactlyTheAvailableSeatsAndVisits()
    {
        var user = await User(3);
        var other = await User();
        var training = await Class();
        await Enrollment(other, training, 2);
        await Enrollment(other, training, 2, "cancelled");

        var created = await Read(Create(user, training, 3), 201);
        Assert.AreEqual(3, created.GetProperty("seats").GetInt32());
        Assert.AreEqual(0, await FreeSeats(training));
        Assert.AreEqual(0, await Visits(user));
    }

    [TestMethod]
    public async Task ECR_03_SameUserCanCreateAnotherBooking()
    {
        var user = await User(2);
        var training = await Class(3);
        var first = await Enrollment(user, training);
        var second = await Read(Create(user, training, 2), 201);

        Assert.AreNotEqual(first.Id, second.GetProperty("id").GetInt64());
        CollectionAssert.AreEqual(new[] { 1, 2 }, (await Enrollments(training, "active")).Select(row => row.Seats).ToArray());
        Assert.AreEqual(0, await Visits(user));
    }

    [TestMethod]
    [DataRow("ECR-04", 2, 4, 0, 180, false, 3, "capacity-exceeded")]
    [DataRow("ECR-05", 5, 2, 0, 180, false, 3, "pass-exhausted")]
    [DataRow("ECR-07", 5, 4, -1, 180, false, 1, "pass-expired")]
    [DataRow("ECR-08", 5, 4, 0, 0, false, 1, "class-started")]
    [DataRow("ECR-09", 5, 4, 0, 180, true, 1, "class-cancelled")]
    public async Task CreateRejectsWithoutWrites(string scenario, int capacity, int visits, int validity,
        int minutes, bool cancelled, int seats, string reason)
    {
        Now = Now.Date;
        var user = await User(visits, Today.AddDays(validity));
        var training = await Class(capacity, Now.AddMinutes(minutes), cancelled);
        var before = await State(training, user);

        await Conflict(Create(user, training, seats), reason);
        Assert.AreEqual(before, await State(training, user), scenario);
    }

    [TestMethod]
    public async Task ECR_06_PassIsValidOnTheLastUtcDay()
    {
        var user = await User(2, Today);
        var training = await Class(starts: Now.AddMonths(1));

        await Status(Create(user, training), 201);
        Assert.AreEqual(1, await Visits(user));
    }

    [TestMethod]
    public async Task ECR_10_MissingClass()
    {
        var user = await User();
        var training = await Class();
        var before = await State(training, user);
        await Status(Create(user, new Class { Id = MissingId }), 404);
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    [DataRow("{\"seats\":1}")]
    [DataRow("{\"classId\":CLASS}")]
    [DataRow("{\"classId\":\"abc\",\"seats\":1}")]
    [DataRow("{\"classId\":CLASS,\"seats\":0}")]
    [DataRow("{\"classId\":CLASS,\"seats\":-1}")]
    [DataRow("{\"classId\":CLASS,\"seats\":1.5}")]
    [DataRow("{\"classId\":CLASS,\"seats\":2147483648}")]
    public async Task ECR_11_RequiredFieldsAndTypes(string json)
    {
        var user = await User();
        var training = await Class();
        var before = await State(training, user);

        await Status(Send(HttpMethod.Post, "/enrollments", user, json.Replace("CLASS", training.Id.ToString()), NewKey()), 400);
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  ")]
    public async Task ECR_12_KeyIsRequired(string? key)
    {
        var user = await User();
        var training = await Class();
        var before = await State(training, user);
        await Status(Send(HttpMethod.Post, "/enrollments", user, SeatsBody(training, 1), key), 400);
        Assert.AreEqual(before, await State(training, user));
    }

    [TestMethod]
    public async Task ECR_13_LongKeysWithTheSamePrefixAreDistinct()
    {
        var user = await User(2);
        var training = await Class(2);
        var prefix = new string('a', 512);
        var first = await Read(Create(user, training, key: prefix + "1"), 201);
        var second = await Read(Create(user, training, key: prefix + "2"), 201);

        Assert.AreNotEqual(first.GetProperty("id").GetInt64(), second.GetProperty("id").GetInt64());
        Assert.HasCount(2, await Enrollments(training, "active"));
        Assert.AreEqual(0, await Visits(user));
    }

    [TestMethod]
    [DataRow("ECR-14", false)]
    [DataRow("ECR-15", true)]
    public async Task ReplayReturnsTheOriginalBooking(string scenario, bool concurrent)
    {
        var user = await User(1);
        var training = await Class(1);
        var key = NewKey();
        var first = Read(Create(user, training, key: key), 201);
        if (!concurrent)
            await first;
        var second = Read(Create(user, training, key: key), 201);

        var results = await Task.WhenAll(first, second);
        Assert.IsTrue(System.Text.Json.JsonElement.DeepEquals(results[0], results[1]), scenario);
        Assert.HasCount(1, await Enrollments(training, "active"));
        Assert.AreEqual(0, await Visits(user));
    }

    [TestMethod]
    public async Task ECR_16_TwoCustomersCompeteForTheLastSeat()
    {
        var first = await User(1);
        var second = await User(1);
        var training = await Class(1);
        var responses = await Task.WhenAll(Create(first, training), Create(second, training));

        var winner = Array.FindIndex(responses, response => (int)response.StatusCode == 201);
        Assert.IsTrue(winner >= 0);
        await Read(Task.FromResult(responses[winner]), 201);
        await Conflict(Task.FromResult(responses[1 - winner]), "capacity-exceeded");
        Assert.AreEqual(new[] { first, second }[winner].Id, (await Enrollments(training, "active")).Single().UserId);
        Assert.AreEqual(winner == 0 ? 0 : 1, await Visits(first));
        Assert.AreEqual(winner == 1 ? 0 : 1, await Visits(second));
    }

    [TestMethod]
    public async Task ECR_17_TwoClassesCompeteForTheLastVisit()
    {
        var user = await User(1);
        var classes = new[] { await Class(), await Class() };
        var responses = await Task.WhenAll(classes.Select(training => Create(user, training)));

        var winner = Array.FindIndex(responses, response => (int)response.StatusCode == 201);
        Assert.IsTrue(winner >= 0);
        await Read(Task.FromResult(responses[winner]), 201);
        await Conflict(Task.FromResult(responses[1 - winner]), "pass-exhausted");
        Assert.HasCount(1, await Enrollments(classes[winner], "active"));
        Assert.HasCount(0, await Enrollments(classes[1 - winner]));
        Assert.AreEqual(0, await Visits(user));
    }
}
