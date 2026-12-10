using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;
using WebApi.Auth;

namespace WebApi.Tests.AcceptanceTests;

[TestClass]
[TestCategory("Acceptance")]
internal sealed class CommonHttpAcceptanceTests : AcceptanceTest
{
    public enum Endpoint { Schedule, Analytics, Details, Create, Resize, Cancel, Join, Withdraw }

    [TestMethod]
    public async Task GEN_01_AllEightRoutesRejectMissingJwtWithoutWriting()
    {
        var fixture = await PrepareRoutes();
        var before = await Snapshot(fixture);
        foreach (var endpoint in Enum.GetValues<Endpoint>())
            await Status(Call(fixture, endpoint, null), 401);

        CollectionAssert.AreEqual(before, await Snapshot(fixture));
    }

    [TestMethod]
    public async Task GEN_02_AllEightRoutesRejectExpiredAndWronglySignedJwtWithoutWriting()
    {
        var fixture = await PrepareRoutes();
        var before = await Snapshot(fixture);
        var options = Services.GetRequiredService<JwtOptions>();
        var actual = DateTime.UtcNow;
        var expired = BuildToken(fixture.Account, options, options.Key, actual.AddMinutes(-10), actual.AddMinutes(-5));
        var invalid = BuildToken(fixture.Account, options, NewKey() + NewKey(), actual.AddMinutes(-1), actual.AddMinutes(5));
        foreach (var token in new[] { expired, invalid })
        foreach (var endpoint in Enum.GetValues<Endpoint>())
            await Status(Call(fixture, endpoint, null, token), 401);

        CollectionAssert.AreEqual(before, await Snapshot(fixture));
    }

    [TestMethod]
    public async Task GEN_03_JwtOwnerGetsTheBookingDebitAndMySeats()
    {
        var caller = await User(1);
        var other = await User();
        var room = await Room("JWT owner test");
        var training = await Class(3, room: room);
        var original = await Enrollment(other, training, 2);
        var body = JsonSerializer.Serialize(new { classId = training.Id, seats = 1, userId = other.Id });

        await Status(Send(HttpMethod.Post, "/enrollments", caller, body, NewKey()), 201);

        var bookings = await Enrollments(training, "active");
        Assert.HasCount(2, bookings);
        Assert.AreEqual(other.Id, bookings.Single(row => row.Id == original.Id).UserId);
        Assert.AreEqual(caller.Id, bookings.Single(row => row.Id != original.Id).UserId);
        Assert.AreEqual(0, await Visits(caller));
        Assert.AreEqual(4, await Visits(other));
        var page = await Read(Send(HttpMethod.Get,
            SchedulePath(Now, Now.AddDays(1), $"&roomId={room.Id}"), caller));
        Assert.AreEqual(1, page.GetProperty("items")[0].GetProperty("mySeats").GetInt32());
    }

    [TestMethod]
    [DataRow(Endpoint.Create, 201)]
    [DataRow(Endpoint.Resize, 200)]
    [DataRow(Endpoint.Join, 201)]
    public async Task GEN_04_UnknownJsonFieldIsIgnoredAndNotEchoed(Endpoint endpoint, int status)
    {
        var fixture = await PrepareRoutes();
        var request = RequestFor(fixture, endpoint);
        var body = request.Body![..^1] + ",\"unknownField\":\"ignored\"}";
        var response = await Read(Send(request.Method, request.Path, fixture.Account, body, request.Key), status);

        Assert.IsFalse(response.TryGetProperty("unknownField", out _));
        Assert.AreEqual(request.Seats, response.GetProperty("seats").GetInt32());
        var rows = await Enrollments(endpoint == Endpoint.Join ? fixture.JoinClass : fixture.Available);
        var written = rows.Single(row => row.Id == response.GetProperty("id").GetInt64());
        Assert.AreEqual(request.Seats, written.Seats);
        Assert.AreEqual(fixture.Account.Id, written.UserId);
    }

    [TestMethod]
    [DataRow(Endpoint.Create)]
    [DataRow(Endpoint.Resize)]
    [DataRow(Endpoint.Join)]
    public async Task GEN_05_MissingAndMalformedBodyDoNotWrite(Endpoint endpoint)
    {
        var fixture = await PrepareRoutes();
        var request = RequestFor(fixture, endpoint);
        var before = await Snapshot(fixture);

        foreach (var body in new string?[] { null, "{\"seats\":" })
        {
            await Status(Send(request.Method, request.Path, fixture.Account, body, request.Key), 400);
            CollectionAssert.AreEqual(before, await Snapshot(fixture));
        }
    }

    [TestMethod]
    [DataRow(Endpoint.Schedule)]
    [DataRow(Endpoint.Analytics)]
    [DataRow(Endpoint.Details)]
    [DataRow(Endpoint.Create)]
    [DataRow(Endpoint.Resize)]
    [DataRow(Endpoint.Cancel)]
    [DataRow(Endpoint.Join)]
    [DataRow(Endpoint.Withdraw)]
    public async Task GEN_06_SuccessResponsesHaveClosedContracts(Endpoint endpoint)
    {
        var fixture = await PrepareRoutes();
        var response = Call(fixture, endpoint, fixture.Account);
        switch (endpoint)
        {
            case Endpoint.Schedule:
                var page = await Read(response);
                Fields(page, "items", "continuationToken");
                Assert.IsNull(page.GetProperty("continuationToken").GetString());
                var item = page.GetProperty("items").EnumerateArray().Single();
                Fields(item, "classId", "title", "startsAt", "durationMinutes", "room", "capacity", "freeSeats", "mySeats");
                Assert.AreEqual(fixture.Available.Id, item.GetProperty("classId").GetInt64());
                Assert.AreEqual(fixture.Available.Title, item.GetProperty("title").GetString());
                Utc(item, "startsAt", fixture.Available.StartsAt);
                Assert.AreEqual(30, item.GetProperty("durationMinutes").GetInt32());
                Assert.AreEqual(5, item.GetProperty("capacity").GetInt32());
                Assert.AreEqual(4, item.GetProperty("freeSeats").GetInt32());
                Assert.AreEqual(1, item.GetProperty("mySeats").GetInt32());
                EnrollmentDetailsAcceptanceTests.AssertRoom(item.GetProperty("room"), fixture.Room);
                break;
            case Endpoint.Analytics:
                var load = await Read(response);
                Fields(load, "items");
                var group = load.GetProperty("items").EnumerateArray().Single();
                Fields(group, "date", "room", "classesCount", "totalCapacity", "bookedSeats");
                Assert.AreEqual(IsoDate(Today), group.GetProperty("date").GetString());
                Assert.AreEqual(1, group.GetProperty("classesCount").GetInt32());
                Assert.AreEqual(5, group.GetProperty("totalCapacity").GetInt32());
                Assert.AreEqual(1, group.GetProperty("bookedSeats").GetInt32());
                EnrollmentDetailsAcceptanceTests.AssertRoom(group.GetProperty("room"), fixture.Room);
                break;
            case Endpoint.Details:
            case Endpoint.Resize:
                var card = await Read(response);
                var changed = endpoint == Endpoint.Resize;
                EnrollmentDetailsAcceptanceTests.AssertCard(card, fixture.Booking, fixture.Available, fixture.Room,
                    changed ? 2 : 1, changed ? 3 : 4, Today.AddDays(30));
                break;
            case Endpoint.Create:
                var created = await Read(response, 201);
                Fields(created, "id", "classId", "seats", "createdAt", "status");
                Assert.IsTrue(created.GetProperty("id").GetInt64() > 0);
                Assert.AreEqual(fixture.Available.Id, created.GetProperty("classId").GetInt64());
                Assert.AreEqual(1, created.GetProperty("seats").GetInt32());
                Assert.AreEqual("active", created.GetProperty("status").GetString());
                Utc(created, "createdAt", Now);
                break;
            case Endpoint.Cancel:
                await EnrollmentCancelAcceptanceTests.ReadCancellation(response, fixture.Booking.Id, 1);
                break;
            case Endpoint.Join:
                Assert.IsTrue(await WaitlistJoinAcceptanceTests.ReadJoin(response, fixture.JoinClass, 1, 2, Now) > 0);
                break;
            case Endpoint.Withdraw:
                await WaitlistCancelAcceptanceTests.ReadWithdrawal(response, fixture.Waiting.Id);
                break;
        }
    }

    [TestMethod]
    public async Task GEN_07_DomainConflictHasProblemDetailsAndLeavesStateUnchanged()
    {
        var fixture = await PrepareRoutes();
        var before = await Snapshot(fixture);

        await Conflict(Create(fixture.Account, fixture.Full), "capacity-exceeded");
        CollectionAssert.AreEqual(before, await Snapshot(fixture));
    }

    [TestMethod]
    [DataRow(Endpoint.Schedule)]
    [DataRow(Endpoint.Analytics)]
    [DataRow(Endpoint.Details)]
    [DataRow(Endpoint.Create)]
    [DataRow(Endpoint.Resize)]
    [DataRow(Endpoint.Cancel)]
    [DataRow(Endpoint.Join)]
    [DataRow(Endpoint.Withdraw)]
    public async Task GEN_08_TheSixtyFirstRequestIsLimitedOnEveryRoute(Endpoint endpoint)
    {
        var fixture = await PrepareRoutes();
        var before = await Snapshot(fixture);
        await SpendLimit(fixture);

        await Status(Call(fixture, endpoint, fixture.Account), 429);
        CollectionAssert.AreEqual(before, await Snapshot(fixture));
    }

    [TestMethod]
    public async Task GEN_09_AnotherTokenSharesTheLimitButAnotherUserDoesNot()
    {
        var fixture = await PrepareRoutes();
        await SpendLimit(fixture);

        var options = Services.GetRequiredService<JwtOptions>();
        var actual = DateTime.UtcNow;
        var differentToken = BuildToken(fixture.Account, options, options.Key, actual.AddMinutes(-1), actual.AddMinutes(5));
        await Status(Call(fixture, Endpoint.Schedule, null, differentToken), 429);
        await Status(Call(fixture, Endpoint.Schedule, await User()), 200);
    }

    [TestMethod]
    public async Task GEN_10_LimitRecoversAfterItsWindow()
    {
        var fixture = await PrepareRoutes();
        await SpendLimit(fixture);
        await Status(Call(fixture, Endpoint.Schedule, fixture.Account), 429);

        // решение: моделируем минуту без запросов через отметки времени Redis, чтобы тест не ждал по часам.
        var redis = Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var key = $"fitness-club:rate-limit:{fixture.Account.Id.ToString(CultureInfo.InvariantCulture)}";
        var requests = await redis.SortedSetRangeByRankWithScoresAsync(key);
        Assert.HasCount(60, requests);
        await redis.SortedSetAddAsync(key, requests.Select(request =>
            new SortedSetEntry(request.Element, request.Score - 61_000)).ToArray());

        await Status(Call(fixture, Endpoint.Schedule, fixture.Account), 200);
    }

    [TestMethod]
    [DataRow(Endpoint.Schedule)]
    [DataRow(Endpoint.Analytics)]
    [DataRow(Endpoint.Details)]
    [DataRow(Endpoint.Create)]
    [DataRow(Endpoint.Resize)]
    [DataRow(Endpoint.Cancel)]
    [DataRow(Endpoint.Join)]
    [DataRow(Endpoint.Withdraw)]
    public async Task GEN_11_EachRouteConsumesOneRequestFromTheSharedLimit(Endpoint endpoint)
    {
        var fixture = await PrepareRoutes();
        await Status(Call(fixture, endpoint, fixture.Account), endpoint is Endpoint.Create or Endpoint.Join ? 201 : 200);
        for (var request = 0; request < 59; request++)
            await Status(Call(fixture, Endpoint.Schedule, fixture.Account), 200);

        await Status(Call(fixture, Endpoint.Schedule, fixture.Account), 429);
    }

    private async Task SpendLimit(RouteFixture fixture)
    {
        for (var request = 0; request < 30; request++)
            await Status(Call(fixture, Endpoint.Schedule, fixture.Account), 200);
        for (var request = 0; request < 30; request++)
            await Status(Call(fixture, Endpoint.Analytics, fixture.Account), 200);
    }

    private async Task<RouteFixture> PrepareRoutes()
    {
        var account = await User(role: "admin");
        var other = await User();
        var room = await Room("Common HTTP room");
        var available = await Class(room: room);
        var full = await Class(1);
        var booking = await Enrollment(account, available);
        await Enrollment(other, full);
        var waiting = await Enrollment(account, full, status: "queued");
        var joinClass = await Class(1);
        await Enrollment(other, joinClass);
        await Enrollment(other, joinClass, status: "queued");
        return new RouteFixture(account, other, room, available, full, joinClass, booking, waiting);
    }

    private Task<string[]> Snapshot(RouteFixture fixture) => Task.WhenAll(
        State(fixture.Available, fixture.Account, fixture.Other),
        State(fixture.Full, fixture.Account, fixture.Other),
        State(fixture.JoinClass, fixture.Account, fixture.Other));

    private Task<HttpResponseMessage> Call(RouteFixture fixture, Endpoint endpoint, User? user, string? token = null)
    {
        var request = RequestFor(fixture, endpoint);
        return Send(request.Method, request.Path, user, request.Body, request.Key, token);
    }

    private RouteRequest RequestFor(RouteFixture fixture, Endpoint endpoint) => endpoint switch
    {
        Endpoint.Schedule => new(HttpMethod.Get, SchedulePath(Now, Now.AddDays(1), $"&roomId={fixture.Room.Id}")),
        Endpoint.Analytics => new(HttpMethod.Get, LoadPath(Today, Today, $"&roomId={fixture.Room.Id}")),
        Endpoint.Details => new(HttpMethod.Get, $"/enrollments/{fixture.Booking.Id}"),
        Endpoint.Create => new(HttpMethod.Post, "/enrollments", SeatsBody(fixture.Available, 1), NewKey()),
        Endpoint.Resize => new(HttpMethod.Post, $"/enrollments/{fixture.Booking.Id}/seats", """{"seats":2}""", Seats: 2),
        Endpoint.Cancel => new(HttpMethod.Post, $"/enrollments/{fixture.Booking.Id}/cancel"),
        Endpoint.Join => new(HttpMethod.Post, "/enrollments/waitlist", SeatsBody(fixture.JoinClass, 1), NewKey()),
        Endpoint.Withdraw => new(HttpMethod.Post, $"/enrollments/waitlist/{fixture.Waiting.Id}/cancel"),
        _ => throw new ArgumentOutOfRangeException(nameof(endpoint))
    };

    private static string BuildToken(User user, JwtOptions options, string key, DateTime from, DateTime until)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(JwtRegisteredClaimNames.Jti, NewKey())
        };
        var signing = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            options.Issuer, options.Audience, claims, from, until, signing));
    }

    private sealed record RouteRequest(HttpMethod Method, string Path, string? Body = null, string? Key = null, int Seats = 1);

    private sealed record RouteFixture(User Account, User Other, Room Room, Class Available, Class Full,
        Class JoinClass, Enrollment Booking, Enrollment Waiting);
}
