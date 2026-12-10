using System.Text.Json;
using DataAccessLayer.Entities;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class ScheduleAcceptanceTests : AcceptanceTest
{
    [TestMethod]
    public async Task SCH_01_ExactContractAndChronologicalOrder()
    {
        var user = await User();
        var room = await Room("Schedule room");
        var late = await Class(starts: Now.AddHours(2), room: room);
        var early = await Class(starts: Now, room: room);

        var page = await Schedule(user, Now.Date, Now.Date.AddDays(1));
        Fields(page, "items", "continuationToken");
        Assert.IsNull(page.GetProperty("continuationToken").GetString());
        var items = Items(page);
        Assert.HasCount(2, items);
        AssertItem(items[0], early, room, 5, 0);
        AssertItem(items[1], late, room, 5, 0);
    }

    [TestMethod]
    public async Task SCH_02_RangeIncludesStartAndExcludesEnd()
    {
        var user = await User();
        var room = await Room("Boundaries room");
        var training = await Classes(room, [Now.AddMinutes(-1), Now, Now.AddMinutes(59), Now.AddHours(1)]);

        var page = await Schedule(user, Now, Now.AddHours(1));
        CollectionAssert.AreEqual(new[] { training[1].Id, training[2].Id }, ClassIds(page));
    }

    [TestMethod]
    public async Task SCH_03_OffsetsAndOffsetlessUtcResolveToTheSameInterval()
    {
        var user = await User();
        var room = await Room("UTC room");
        var training = await Classes(room, [Now, Now.AddHours(1)]);
        var east = new DateTimeOffset(Now).ToOffset(TimeSpan.FromHours(3));
        var west = new DateTimeOffset(Now.AddHours(1)).ToOffset(TimeSpan.FromHours(-5));
        var offset = await Read(Send(HttpMethod.Get,
            $"/schedule?from={Uri.EscapeDataString(east.ToString("O"))}&to={Uri.EscapeDataString(west.ToString("O"))}", user));
        var offsetless = await Read(Send(HttpMethod.Get,
            $"/schedule?from={Now:s}&to={Now.AddHours(1):s}", user));

        CollectionAssert.AreEqual(new[] { training[0].Id }, ClassIds(offset));
        Assert.IsTrue(JsonElement.DeepEquals(offset, offsetless));
        Utc(Items(offset)[0], "startsAt", Now);
    }

    [TestMethod]
    [DataRow("SCH-04", true)]
    [DataRow("SCH-05", false)]
    public async Task FilterSelectsOnlyRequestedRoom(string scenario, bool exists)
    {
        var user = await User();
        var wanted = await Room("Wanted room");
        var training = await Class(starts: Now, room: wanted);
        await Class(starts: Now);

        var page = await Schedule(user, Now, Now.AddHours(1), $"&roomId={(exists ? wanted.Id : MissingId)}");
        CollectionAssert.AreEqual(exists ? [training.Id] : Array.Empty<long>(), ClassIds(page), scenario);
        Assert.IsNull(page.GetProperty("continuationToken").GetString());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SCH_06_EmptyPeriodOrOnlyCancelledClasses(bool hasCancelledClass)
    {
        var user = await User();
        if (hasCancelledClass)
            await Class(starts: Now, cancelled: true);

        var page = await Schedule(user, Now, Now.AddHours(1));
        Assert.HasCount(0, Items(page));
        Assert.IsNull(page.GetProperty("continuationToken").GetString());
    }

    [TestMethod]
    public async Task SCH_07_CountsOnlyActiveSeatsAndSeparatesEachUsersSeats()
    {
        var first = await User();
        var second = await User();
        var outsider = await User();
        var training = await Class(10, Now);
        await Enrollment(first, training, 2);
        await Enrollment(first, training);
        await Enrollment(second, training, 4);
        await Enrollment(first, training, 2, "cancelled");
        await Enrollment(first, training, 4, "queued");

        foreach (var (user, seats) in new[] { (first, 3), (second, 4), (outsider, 0) })
        {
            var item = Items(await Schedule(user, Now, Now.AddHours(1))).Single();
            Assert.AreEqual(training.Id, item.GetProperty("classId").GetInt64());
            Assert.AreEqual(3, item.GetProperty("freeSeats").GetInt32());
            Assert.AreEqual(seats, item.GetProperty("mySeats").GetInt32());
        }
    }

    [TestMethod]
    [DataRow("SCH-08", 5)]
    [DataRow("SCH-09", 6)]
    public async Task FullAndHistoricallyOverbookedClassesRemainVisible(string scenario, int booked)
    {
        var user = await User();
        var training = await Class(5, Now);
        await Enrollment(user, training, booked);
        var item = Items(await Schedule(user, Now, Now.AddHours(1))).Single();

        Assert.AreEqual(training.Id, item.GetProperty("classId").GetInt64(), scenario);
        Assert.AreEqual(0, item.GetProperty("freeSeats").GetInt32());
        Assert.AreEqual(booked, item.GetProperty("mySeats").GetInt32());
    }

    [TestMethod]
    public async Task SCH_10_DefaultPageSizeAndLastPage()
    {
        var user = await User();
        var room = await Room("Default pagination room");
        var training = await Classes(room, Enumerable.Range(0, 21).Select(minutes => Now.AddMinutes(minutes)));
        var first = await Schedule(user, Now, Now.AddHours(1));
        CollectionAssert.AreEqual(training.Take(20).Select(x => x.Id).ToArray(), ClassIds(first));
        var token = first.GetProperty("continuationToken").GetString();
        Assert.IsFalse(string.IsNullOrWhiteSpace(token));

        var last = await Schedule(user, Now, Now.AddHours(1), $"&continuationToken={Uri.EscapeDataString(token)}");
        CollectionAssert.AreEqual(new[] { training[^1].Id }, ClassIds(last));
        Assert.IsNull(last.GetProperty("continuationToken").GetString());
    }

    [TestMethod]
    public async Task SCH_11_IdenticalStartsDoNotSkipOrRepeatClassesAtPageBoundaries()
    {
        var user = await User();
        var room = await Room("Tied pagination room");
        var training = await Classes(room, [Now, Now, Now, Now.AddMinutes(1)]);
        var ids = new List<long>();
        var times = new List<DateTime>();
        var query = "&limit=1";
        for (var index = 0; index < training.Length; index++)
        {
            var page = await Schedule(user, Now, Now.AddHours(1), query);
            var item = Items(page).Single();
            ids.Add(item.GetProperty("classId").GetInt64());
            times.Add(item.GetProperty("startsAt").GetDateTime());
            var token = page.GetProperty("continuationToken").GetString();
            if (index < training.Length - 1)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(token));
                query = $"&limit=1&continuationToken={Uri.EscapeDataString(token)}";
            }
            else
            {
                Assert.IsNull(token);
            }
        }
        CollectionAssert.AreEquivalent(training.Select(row => row.Id).ToArray(), ids);
        CollectionAssert.AreEqual(times.Order().ToArray(), times);
    }

    [TestMethod]
    public async Task SCH_12_AllOneHundredClassesFitOnTheLargestPage()
    {
        var user = await User();
        var room = await Room("Maximum pagination room");
        var training = await Classes(room, Enumerable.Range(0, 100).Select(minutes => Now.AddMinutes(minutes)));

        var page = await Schedule(user, Now, Now.AddHours(2), "&limit=100");
        CollectionAssert.AreEqual(training.Select(row => row.Id).ToArray(), ClassIds(page));
        Assert.IsNull(page.GetProperty("continuationToken").GetString());
    }

    [TestMethod]
    [DataRow("to=2090-01-02T10:00:00Z")]
    [DataRow("from=2090-01-02T09:00:00Z")]
    [DataRow("from=not-a-date&to=2090-01-02T10:00:00Z")]
    [DataRow("from=2090-01-02T09:00:00Z&to=not-a-date")]
    [DataRow("from=2090-01-02T09:00:00Z&to=2090-01-02T12:00:00%2B03:00")]
    [DataRow("from=2090-01-02T10:00:00Z&to=2090-01-02T09:00:00Z")]
    public async Task SCH_13_InvalidDateBounds(string query)
    {
        var user = await User();
        await Status(Send(HttpMethod.Get, "/schedule?" + query, user), 400);
    }

    [TestMethod]
    [DataRow("SCH-14", "&roomId=abc")]
    [DataRow("SCH-14", "&limit=abc")]
    [DataRow("SCH-14", "&limit=0")]
    [DataRow("SCH-14", "&limit=101")]
    [DataRow("SCH-15", "&continuationToken=%21invalid%21")]
    public async Task InvalidFilterLimitOrCursor(string scenario, string query)
    {
        var user = await User();
        var response = await Read(Send(HttpMethod.Get, SchedulePath(Now, Now.AddHours(1), query), user), 400);
        Assert.IsFalse(response.TryGetProperty("items", out _), scenario);
    }

    private Task<JsonElement> Schedule(User user, DateTime from, DateTime to, string query = "") =>
        Read(Send(HttpMethod.Get, SchedulePath(from, to, query), user));

    private static JsonElement[] Items(JsonElement page) => page.GetProperty("items").EnumerateArray().ToArray();
    private static long[] ClassIds(JsonElement page) =>
        Items(page).Select(item => item.GetProperty("classId").GetInt64()).ToArray();

    private static void AssertItem(JsonElement item, Class training, Room room, int free, int mine)
    {
        Fields(item, "classId", "title", "startsAt", "durationMinutes", "room", "capacity", "freeSeats", "mySeats");
        Assert.AreEqual(training.Id, item.GetProperty("classId").GetInt64());
        Assert.AreEqual(training.Title, item.GetProperty("title").GetString());
        Utc(item, "startsAt", training.StartsAt);
        Assert.AreEqual(training.DurationMinutes, item.GetProperty("durationMinutes").GetInt32());
        EnrollmentDetailsAcceptanceTests.AssertRoom(item.GetProperty("room"), room);
        Assert.AreEqual(training.Capacity, item.GetProperty("capacity").GetInt32());
        Assert.AreEqual(free, item.GetProperty("freeSeats").GetInt32());
        Assert.AreEqual(mine, item.GetProperty("mySeats").GetInt32());
    }
}
