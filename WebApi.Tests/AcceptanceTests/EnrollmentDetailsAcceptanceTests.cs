using System.Text.Json;
using DataAccessLayer.Entities;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class EnrollmentDetailsAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    [DataRow("EDE-01", "active", 2, false, 180, 7, 30)]
    [DataRow("EDE-02", "cancelled", 3, false, 180, 7, 30)]
    [DataRow("EDE-03", "active", 2, true, 180, 7, 30)]
    [DataRow("EDE-04", "active", 2, false, -180, 0, -1)]
    public async Task CardReturnsPersistedBookingClassRoomAndPass(string scenario, string status,
        int seats, bool cancelled, int minutes, int visits, int validity)
    {
        var validUntil = Today.AddDays(validity);
        var user = await User(visits, validUntil);
        var room = await Room("Details room");
        var training = await Class(starts: Now.AddMinutes(minutes), cancelled: cancelled, room: room);
        var booking = await Enrollment(user, training, seats, status);

        var card = await Read(Details(user, booking.Id));
        Assert.AreEqual(status, card.GetProperty("status").GetString(), scenario);
        AssertCard(card, booking, training, room, seats, visits, validUntil);
    }

    [TestMethod]
    public async Task EDE_05_MissingBookingExposesNoCard()
    {
        var user = await User();
        var problem = await Read(Details(user, MissingId), 404);
        Assert.IsFalse(problem.TryGetProperty("class", out _));
        Assert.IsFalse(problem.TryGetProperty("pass", out _));
    }

    [TestMethod]
    [DataRow("user")]
    [DataRow("admin")]
    public async Task EDE_06_ForeignCardIsHiddenAfterOwnerReadsIt(string role)
    {
        var owner = await User(7);
        var caller = await User(role: role);
        var training = await Class();
        var booking = await Enrollment(owner, training);
        await Status(Details(owner, booking.Id), 200);

        var problem = await Read(Details(caller, booking.Id), 404);
        Assert.IsFalse(problem.TryGetProperty("class", out _));
        Assert.IsFalse(problem.TryGetProperty("pass", out _));
    }

    [TestMethod]
    public async Task EDE_07_NonNumericId()
    {
        var user = await User();
        await Status(Send(HttpMethod.Get, "/enrollments/abc", user), 400);
    }

    [TestMethod]
    [DataRow("EDE-08", false, 3, 6, "active")]
    [DataRow("EDE-09", true, 2, 9, "cancelled")]
    public async Task CardImmediatelyReflectsItsOwnMutation(string scenario, bool cancel, int seats, int visits, string status)
    {
        var user = await User(7);
        var training = await Class();
        var booking = await Enrollment(user, training, 2);
        var before = await Read(Details(user, booking.Id));
        Assert.AreEqual(7, Remaining(before));

        await Status(cancel ? Cancel(user, booking.Id) : Resize(user, booking, 3), 200);

        var card = await Read(Details(user, booking.Id));
        Assert.AreEqual(status, card.GetProperty("status").GetString(), scenario);
        Assert.AreEqual(seats, card.GetProperty("seats").GetInt32());
        Assert.AreEqual(visits, Remaining(card));
        Assert.AreEqual(booking.Id, card.GetProperty("id").GetInt64());
        Utc(card, "createdAt", booking.CreatedAt);
    }

    [TestMethod]
    [DataRow("EDE-10", "create", 5)]
    [DataRow("EDE-11", "cancel", 9)]
    [DataRow("EDE-12", "promote", 6)]
    [DataRow("EDE-13", "resize", 6)]
    public async Task CardImmediatelyReflectsMutationsToTheSharedPass(string scenario, string operation, int remaining)
    {
        var user = await User(7);
        var training = await Class();
        var first = await Enrollment(user, training, 2);
        var otherClass = await Class(operation == "promote" ? 1 : 5);
        var before = await Read(Details(user, first.Id));
        Assert.AreEqual(7, Remaining(before), scenario);

        switch (operation)
        {
            case "create":
                await Status(Create(user, otherClass, 2), 201);
                break;
            case "cancel":
                var cancelled = await Enrollment(user, otherClass, 2);
                await Status(Cancel(user, cancelled.Id), 200);
                break;
            case "resize":
                var resized = await Enrollment(user, otherClass, 2);
                await Status(Resize(user, resized, 3), 200);
                break;
            case "promote":
                var other = await User();
                var vacancy = await Enrollment(other, otherClass);
                await Status(Join(user, otherClass), 201);
                await Status(Cancel(other, vacancy.Id), 200);
                Assert.AreEqual(user.Id, (await Enrollments(otherClass, "active")).Single().UserId);
                break;
            default:
                Assert.Fail($"Unknown operation {operation}.");
                break;
        }

        var after = await Read(Details(user, first.Id));
        Assert.AreEqual(remaining, Remaining(after));
        foreach (var field in new[] { "id", "status", "seats", "createdAt", "class" })
            Assert.IsTrue(JsonElement.DeepEquals(before.GetProperty(field), after.GetProperty(field)), field);
    }

    internal static void AssertCard(JsonElement card, Enrollment booking, Class training, Room room,
        int seats, int visits, DateOnly validUntil)
    {
        Fields(card, "id", "status", "seats", "createdAt", "class", "pass");
        Assert.AreEqual(booking.Id, card.GetProperty("id").GetInt64());
        Assert.AreEqual(booking.Status, card.GetProperty("status").GetString());
        Assert.AreEqual(seats, card.GetProperty("seats").GetInt32());
        Utc(card, "createdAt", booking.CreatedAt);

        var course = card.GetProperty("class");
        Fields(course, "id", "title", "startsAt", "durationMinutes", "isCancelled", "room");
        Assert.AreEqual(training.Id, course.GetProperty("id").GetInt64());
        Assert.AreEqual(training.Title, course.GetProperty("title").GetString());
        Utc(course, "startsAt", training.StartsAt);
        Assert.AreEqual(training.DurationMinutes, course.GetProperty("durationMinutes").GetInt32());
        Assert.AreEqual(training.IsCancelled, course.GetProperty("isCancelled").GetBoolean());
        AssertRoom(course.GetProperty("room"), room);

        var pass = card.GetProperty("pass");
        Fields(pass, "remainingVisits", "validUntil");
        Assert.AreEqual(visits, Remaining(card));
        Assert.AreEqual(IsoDate(validUntil), pass.GetProperty("validUntil").GetString());
    }

    internal static void AssertRoom(JsonElement json, Room room)
    {
        Fields(json, "id", "name");
        Assert.AreEqual(room.Id, json.GetProperty("id").GetInt64());
        Assert.AreEqual(room.Name, json.GetProperty("name").GetString());
    }
}
