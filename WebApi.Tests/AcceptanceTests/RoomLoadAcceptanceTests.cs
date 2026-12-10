using System.Text.Json;
using DataAccessLayer.Entities;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class RoomLoadAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    public async Task RLD_01_SumsCapacityAndOnlyActiveSeatsPerRoomAndDay()
    {
        var admin = await User(role: "admin");
        var room = await Room("Load room");
        var first = await Class(10, room: room);
        var second = await Class(12, room: room);
        await Enrollment(admin, first, 2);
        await Enrollment(admin, first);
        await Enrollment(admin, first, 4, "cancelled");
        await Enrollment(admin, first, 8, "queued");
        await Enrollment(admin, second, 5);

        var page = await Load(admin, Today, Today);
        Fields(page, "items");
        AssertGroup(Groups(page).Single(), Today, room, 2, 22, 8);
    }

    [TestMethod]
    public async Task RLD_02_SortsByDateThenRoomAndOmitsEmptyGroups()
    {
        var admin = await User(role: "admin");
        var earlyRoom = await Room("Earlier room ID");
        var lateRoom = await Room("Later room ID");
        await Room("Empty room");
        await Class(room: lateRoom);
        await Class(room: earlyRoom);
        await Class(starts: Now.AddDays(2), room: earlyRoom);

        var groups = Groups(await Load(admin, Today, Today.AddDays(2)));
        Assert.HasCount(3, groups);
        AssertGroup(groups[0], Today, earlyRoom, 1, 5, 0);
        AssertGroup(groups[1], Today, lateRoom, 1, 5, 0);
        AssertGroup(groups[2], Today.AddDays(2), earlyRoom, 1, 5, 0);
    }

    [TestMethod]
    public async Task RLD_03_BothCalendarDatesAreInclusiveAndUseUtc()
    {
        var admin = await User(role: "admin");
        var room = await Room("UTC load room");
        await Classes(room, [Now.Date.AddMinutes(-1), Now.Date, Now.Date.AddDays(1).AddHours(13), Now.Date.AddDays(2)]);

        var groups = Groups(await Load(admin, Today, Today.AddDays(1)));
        Assert.HasCount(2, groups);
        AssertGroup(groups[0], Today, room, 1, 5, 0);
        AssertGroup(groups[1], Today.AddDays(1), room, 1, 5, 0);
    }

    [TestMethod]
    public async Task RLD_04_CancelledClassesDoNotContributeCapacityOrBookings()
    {
        var admin = await User(role: "admin");
        var room = await Room("Mixed room");
        var active = await Class(9, room: room);
        var cancelled = await Class(30, cancelled: true, room: room);
        await Class(cancelled: true);
        await Enrollment(admin, active, 2);
        await Enrollment(admin, cancelled, 4);

        AssertGroup(Groups(await Load(admin, Today, Today)).Single(), Today, room, 1, 9, 2);
    }

    [TestMethod]
    public async Task RLD_05_ClassWithoutActiveBookingsStillHasCapacity()
    {
        var admin = await User(role: "admin");
        var room = await Room("Empty class room");
        var training = await Class(8, room: room);
        await Enrollment(admin, training, 2, "cancelled");

        AssertGroup(Groups(await Load(admin, Today, Today)).Single(), Today, room, 1, 8, 0);
    }

    [TestMethod]
    public async Task RLD_06_KnownRoomFiltersTheGroups()
    {
        var admin = await User(role: "admin");
        var room = await Room("Requested room");
        await Class(8, room: room);
        await Class(10);

        AssertGroup(Groups(await Load(admin, Today, Today, $"&roomId={room.Id}")).Single(), Today, room, 1, 8, 0);
    }

    [TestMethod]
    public async Task RLD_07_UnknownRoomAndEmptyPeriodReturnEmptyItems()
    {
        var admin = await User(role: "admin");
        await Class();
        Assert.HasCount(0, Groups(await Load(admin, Today, Today, $"&roomId={MissingId}")));
        Assert.HasCount(0, Groups(await Load(admin, Today.AddDays(1), Today.AddDays(2))));
    }

    [TestMethod]
    public async Task RLD_08_UserRoleCannotReadAnalytics()
    {
        var user = await User();
        using var rejected = await Send(HttpMethod.Get, LoadPath(Today, Today), user);
        Assert.AreEqual(403, (int)rejected.StatusCode);
        Assert.IsFalse((await rejected.Content.ReadAsStringAsync()).Contains("\"items\"", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("RLD-09", "to=2090-01-02")]
    [DataRow("RLD-09", "from=2090-01-01")]
    [DataRow("RLD-09", "from=2090-01-02&to=2090-01-01")]
    [DataRow("RLD-10", "from=2090-01-01T00:00:00Z&to=2090-01-01")]
    [DataRow("RLD-10", "from=2090-01-01&to=2090-01-01T00:00:00")]
    [DataRow("RLD-10", "from=2090-02-30&to=2090-03-01")]
    [DataRow("RLD-10", "from=2090-01-01&to=2090-01-01&roomId=abc")]
    public async Task InvalidDatesAndRoomId(string scenario, string query)
    {
        var admin = await User(role: "admin");
        var response = await Read(Send(HttpMethod.Get, "/analytics/load?" + query, admin), 400);
        Assert.IsFalse(response.TryGetProperty("items", out _), scenario);
    }

    [TestMethod]
    public async Task RLD_11_LoadImmediatelyReflectsBookingAndCancellation()
    {
        var admin = await User(role: "admin");
        var user = await User();
        var room = await Room("Warm analytics room");
        var training = await Class(8, room: room);
        await Enrollment(admin, training, 3);
        AssertGroup(Groups(await Load(admin, Today, Today)).Single(), Today, room, 1, 8, 3);

        var booking = await Read(Create(user, training, 2), 201);
        AssertGroup(Groups(await Load(admin, Today, Today)).Single(), Today, room, 1, 8, 5);

        await Status(Cancel(user, booking.GetProperty("id").GetInt64()), 200);
        AssertGroup(Groups(await Load(admin, Today, Today)).Single(), Today, room, 1, 8, 3);
    }

    private Task<JsonElement> Load(User admin, DateOnly from, DateOnly to, string query = "") =>
        Read(Send(HttpMethod.Get, LoadPath(from, to, query), admin));

    private static JsonElement[] Groups(JsonElement page) => page.GetProperty("items").EnumerateArray().ToArray();

    private static void AssertGroup(JsonElement group, DateOnly date, Room room, int count, int capacity, int booked)
    {
        Fields(group, "date", "room", "classesCount", "totalCapacity", "bookedSeats");
        Assert.AreEqual(IsoDate(date), group.GetProperty("date").GetString());
        EnrollmentDetailsAcceptanceTests.AssertRoom(group.GetProperty("room"), room);
        Assert.AreEqual(count, group.GetProperty("classesCount").GetInt32());
        Assert.AreEqual(capacity, group.GetProperty("totalCapacity").GetInt32());
        Assert.AreEqual(booked, group.GetProperty("bookedSeats").GetInt32());
    }
}
