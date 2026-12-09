using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WebApi.Auth;
using WebApi.Services.EnrollmentDetails;
using WebApi.Services.RoomLoad;
using WebApi.Services.Schedule;

namespace WebApi.Tests;

[TestClass]
internal sealed class ReadEndpointsTests
{
    private const string SchedulePath = "/schedule?from=2076-10-01T09:00:00&to=2076-10-01T10:00:00";
    private const string LoadPath = "/analytics/load?from=2076-10-01&to=2076-10-02";
    private static readonly DateTime Day = new(2076, 10, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Expiration = new(2080, 10, 1);
    private static WebApplicationFactory<Program> _factory = null!;
    private static HttpClient _client = null!;
    private static TestData _data = null!;

    [ClassInitialize]
    public static async Task InitializeAsync(TestContext _)
    {
        var postgres = new NpgsqlConnectionStringBuilder(TestDatabase.PostgresConnectionString)
        {
            Timezone = "Europe/Moscow"
        };
        _factory = new ApiApplicationFactory().WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(
            (_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = postgres.ConnectionString
            })));
        _client = _factory.CreateClient();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();

        var firstRoom = new Room { Name = "Read tests first room" };
        var secondRoom = new Room { Name = "Read tests second room" };
        var owner = CreateUser("user");
        var other = CreateUser("user");
        var admin = CreateUser("admin");
        var mutableOwner = CreateUser("user");
        db.AddRange(firstRoom, secondRoom, owner, other, admin, mutableOwner);
        await db.SaveChangesAsync();

        var first = CreateClass(firstRoom.Id, Day.AddHours(9), 7);
        var tied = CreateClass(firstRoom.Id, Day.AddHours(9), 5);
        var last = CreateClass(secondRoom.Id, Day.AddHours(10).AddMinutes(-1), 8);
        var lastMinute = CreateClass(secondRoom.Id, Day.AddDays(1).AddMinutes(-1), 4);
        var nextDay = CreateClass(secondRoom.Id, Day.AddDays(1), 8);
        var cancelled = CreateClass(firstRoom.Id, Day.AddHours(9).AddMinutes(30), 30, cancelled: true);
        var before = CreateClass(firstRoom.Id, Day.AddHours(9).AddMinutes(-1), 2);
        var exclusiveEnd = CreateClass(firstRoom.Id, Day.AddHours(10), 2);
        var beforeDay = CreateClass(secondRoom.Id, Day.AddMinutes(-1), 2);
        var after = CreateClass(secondRoom.Id, Day.AddDays(2), 3);
        var originalClass = CreateClass(secondRoom.Id, Day.AddDays(3), 12);
        var mutableClass = CreateClass(secondRoom.Id, Day.AddDays(4), 12);
        db.AddRange(first, tied, last, lastMinute, nextDay, cancelled, before, exclusiveEnd, beforeDay,
            after, originalClass, mutableClass);
        await db.SaveChangesAsync();

        var card = CreateEnrollment(owner.Id, cancelled.Id, 3, cancelled: true);
        var mutableCard = CreateEnrollment(mutableOwner.Id, originalClass.Id, 1);
        db.AddRange(
            card,
            mutableCard,
            CreateEnrollment(owner.Id, first.Id, 2),
            CreateEnrollment(owner.Id, first.Id, 1),
            CreateEnrollment(other.Id, first.Id, 4),
            CreateEnrollment(owner.Id, first.Id, 8, cancelled: true),
            CreateEnrollment(owner.Id, tied.Id, 6),
            CreateEnrollment(other.Id, last.Id, 2, cancelled: true),
            CreateEnrollment(owner.Id, nextDay.Id, 1),
            CreateEnrollment(other.Id, cancelled.Id, 4),
            new Pass { UserId = owner.Id, RemainingVisits = 7, ValidUntil = Expiration },
            new Pass { UserId = mutableOwner.Id, RemainingVisits = 7, ValidUntil = Expiration });
        await db.SaveChangesAsync();

        _data = new(owner, other, admin, mutableOwner, firstRoom, secondRoom, first, tied, last, card, mutableCard,
            mutableClass);
    }

    [ClassCleanup]
    public static async Task CleanupAsync()
    {
        _client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task SchedulePagesOverIdenticalStartTimesAndCountsActiveSeats()
    {
        const string offsetQuery = "/schedule?from=2076-10-01T12:00:00%2B03:00&to=2076-10-01T05:00:00-05:00";
        var observed = new List<long>();
        string? token = null;
        do
        {
            var path = offsetQuery + "&limit=1&userId=invalid";
            if (token is not null)
            {
                path += "&continuationToken=" + Uri.EscapeDataString(token);
            }

            var result = await GetJsonAsync(path, _data.Owner);
            AssertFields(result, "items", "continuationToken");
            var item = result.GetProperty("items").EnumerateArray().Single();
            AssertFields(item, "classId", "title", "startsAt", "durationMinutes", "room", "capacity", "freeSeats", "mySeats");
            AssertFields(item.GetProperty("room"), "id", "name");
            var id = item.GetProperty("classId").GetInt64();
            observed.Add(id);
            Assert.IsTrue(item.GetProperty("startsAt").GetString()!.EndsWith('Z'));
            var (freeSeats, mySeats) = id == _data.First.Id ? (0, 3) : id == _data.Tied.Id ? (0, 6) : (8, 0);
            Assert.AreEqual(freeSeats, item.GetProperty("freeSeats").GetInt32());
            Assert.AreEqual(mySeats, item.GetProperty("mySeats").GetInt32());
            token = result.GetProperty("continuationToken").GetString();
            Assert.IsTrue(observed.Count <= 3);
        } while (token is not null);

        CollectionAssert.AreEqual(new[] { _data.First.Id, _data.Tied.Id }.Order().Append(_data.Last.Id).ToArray(), observed);

        var secondRoom = await GetJsonAsync(SchedulePath + $"&roomId={_data.SecondRoom.Id}", _data.Other);
        Assert.AreEqual(_data.Last.Id, secondRoom.GetProperty("items")[0].GetProperty("classId").GetInt64());
        Assert.IsNull(secondRoom.GetProperty("continuationToken").GetString());

        var unknownRoom = await GetJsonAsync(SchedulePath + "&roomId=0&limit=100", _data.Other);
        Assert.AreEqual(0, unknownRoom.GetProperty("items").GetArrayLength());
    }

    [TestMethod]
    public async Task ScheduleAppliesTheExactBoundariesAtSubMicrosecondPrecision()
    {
        var included = await GetJsonAsync(
            "/schedule?from=2076-10-01T09:00:00&to=2076-10-01T09:00:00.0000001", _data.Owner);
        Assert.AreEqual(2, included.GetProperty("items").GetArrayLength());

        var excluded = await GetJsonAsync(
            "/schedule?from=2076-10-01T09:00:00.0000001&to=2076-10-01T10:00:00", _data.Owner);
        Assert.AreEqual(_data.Last.Id,
            excluded.GetProperty("items").EnumerateArray().Single().GetProperty("classId").GetInt64());
    }

    [TestMethod]
    [DataRow("/schedule?to=2076-10-01T10:00:00")]
    [DataRow("/schedule?from=2076-10-01T09:00:00")]
    [DataRow("/schedule?from=invalid&to=2076-10-01T10:00:00")]
    [DataRow("/schedule?from=2076-10-01T12:00:00%2B03:00&to=2076-10-01T09:00:00Z")]
    [DataRow("/schedule?from=2076-10-01T11:00:00&to=2076-10-01T10:00:00")]
    [DataRow(SchedulePath + "&roomId=invalid")]
    [DataRow(SchedulePath + "&limit=0")]
    [DataRow(SchedulePath + "&limit=101")]
    [DataRow(SchedulePath + "&continuationToken=")]
    [DataRow(SchedulePath + "&continuationToken=%25%25%25")]
    [DataRow(SchedulePath + "&continuationToken=aGVsbG8")]
    [DataRow(SchedulePath + "&continuationToken=bnVsbA")]
    [DataRow(SchedulePath + "&continuationToken=e30")]
    public async Task ScheduleRejectsInvalidParameters(string path)
    {
        using var result = await SendAsync(HttpMethod.Get, path, _data.Owner);
        Assert.AreEqual(HttpStatusCode.BadRequest, result.StatusCode);
    }

    [TestMethod]
    public async Task ScheduleRejectsCursorsForDifferentFiltersAndInvalidPositions()
    {
        var page = await GetJsonAsync(SchedulePath + "&limit=1", _data.Owner);
        var token = page.GetProperty("continuationToken").GetString();
        Assert.IsNotNull(token);

        using var changedRoom =
            await SendAsync(HttpMethod.Get, $"{SchedulePath}&roomId={_data.FirstRoom.Id}&continuationToken={token}", _data.Owner);
        Assert.AreEqual(HttpStatusCode.BadRequest, changedRoom.StatusCode);

        using var changedFrom = await SendAsync(HttpMethod.Get,
            $"/schedule?from=2076-10-01T08:00:00&to=2076-10-01T10:00:00&continuationToken={token}", _data.Owner);
        Assert.AreEqual(HttpStatusCode.BadRequest, changedFrom.StatusCode);

        using var changedTo = await SendAsync(HttpMethod.Get,
            $"/schedule?from=2076-10-01T09:00:00&to=2076-10-01T11:00:00&continuationToken={token}", _data.Owner);
        Assert.AreEqual(HttpStatusCode.BadRequest, changedTo.StatusCode);

        var from = Day.AddHours(9).Ticks;
        var to = Day.AddHours(10).Ticks;
        foreach (var (startsAt, id) in new[] { (from - 1, _data.First.Id), (to, _data.First.Id), (from, 0L) })
        {
            var invalidToken = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = 1, FromTicks = from, ToTicks = to, StartsAtTicks = startsAt, ClassId = id
            }));
            using var invalid = await SendAsync(
                HttpMethod.Get, $"{SchedulePath}&continuationToken={invalidToken}", _data.Owner);
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
    }

    [TestMethod]
    public async Task RoomLoadGroupsByUtcDayAndRoomWithoutInflatingCapacity()
    {
        var result = await GetJsonAsync(LoadPath, _data.Admin);
        AssertFields(result, "items");
        var items = result.GetProperty("items").EnumerateArray().ToArray();
        Assert.HasCount(3, items);
        foreach (var item in items)
        {
            AssertFields(item, "date", "room", "classesCount", "totalCapacity", "bookedSeats");
            AssertFields(item.GetProperty("room"), "id", "name");
        }

        AssertLoad(items[0], "2076-10-01", _data.FirstRoom.Id, 4, 16, 13);
        AssertLoad(items[1], "2076-10-01", _data.SecondRoom.Id, 2, 12, 0);
        AssertLoad(items[2], "2076-10-02", _data.SecondRoom.Id, 1, 8, 1);

        var singleDay = await GetJsonAsync("/analytics/load?from=2076-10-01&to=2076-10-01" +
            $"&roomId={_data.SecondRoom.Id}", _data.Admin);
        AssertLoad(singleDay.GetProperty("items").EnumerateArray().Single(), "2076-10-01", _data.SecondRoom.Id, 2, 12, 0);

        var missingRoom = await GetJsonAsync(LoadPath + "&roomId=0", _data.Admin);
        Assert.AreEqual(0, missingRoom.GetProperty("items").GetArrayLength());
        var maximumDate = await GetJsonAsync("/analytics/load?from=9999-12-31&to=9999-12-31", _data.Admin);
        Assert.AreEqual(0, maximumDate.GetProperty("items").GetArrayLength());
    }

    [TestMethod]
    [DataRow("/analytics/load?to=2076-10-02")]
    [DataRow("/analytics/load?from=2076-10-01")]
    [DataRow("/analytics/load?from=2076-10-01T09:00:00Z&to=2076-10-02")]
    [DataRow("/analytics/load?from=2076-10-01&to=2076-10-02T00:00:00")]
    [DataRow("/analytics/load?from=2076-02-30&to=2076-10-02")]
    [DataRow("/analytics/load?from=2076-10-03&to=2076-10-02")]
    [DataRow(LoadPath + "&roomId=invalid")]
    public async Task RoomLoadRejectsInvalidParameters(string path)
    {
        using var result = await SendAsync(HttpMethod.Get, path, _data.Admin);
        Assert.AreEqual(HttpStatusCode.BadRequest, result.StatusCode);
    }

    [TestMethod]
    public async Task EnrollmentDetailsReturnsCancelledHistoryOnlyToTheOwner()
    {
        var path = $"/enrollments/{_data.Card.Id}";
        var result = await GetJsonAsync(path + $"?userId={_data.Other.Id}", _data.Owner);
        AssertFields(result, "id", "status", "seats", "createdAt", "class", "pass");
        Assert.AreEqual(_data.Card.Id, result.GetProperty("id").GetInt64());
        Assert.AreEqual("cancelled", result.GetProperty("status").GetString());
        Assert.AreEqual(3, result.GetProperty("seats").GetInt32());
        Assert.IsTrue(result.GetProperty("createdAt").GetString()!.EndsWith('Z'));
        var trainingClass = result.GetProperty("class");
        AssertFields(trainingClass, "id", "title", "startsAt", "durationMinutes", "isCancelled", "room");
        Assert.IsTrue(trainingClass.GetProperty("isCancelled").GetBoolean());
        var room = trainingClass.GetProperty("room");
        AssertFields(room, "id", "name");
        Assert.AreEqual(_data.FirstRoom.Id, room.GetProperty("id").GetInt64());
        var pass = result.GetProperty("pass");
        AssertFields(pass, "remainingVisits", "validUntil");
        Assert.AreEqual(7, pass.GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual("2080-10-01", pass.GetProperty("validUntil").GetString());

        using var other = await SendAsync(HttpMethod.Get, path + $"?userId={_data.Owner.Id}", _data.Other);
        using var admin = await SendAsync(HttpMethod.Get, path, _data.Admin);
        using var missing = await SendAsync(HttpMethod.Get, "/enrollments/0", _data.Owner);
        using var invalid = await SendAsync(HttpMethod.Get, "/enrollments/invalid", _data.Owner);
        Assert.AreEqual(HttpStatusCode.NotFound, other.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, admin.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [TestMethod]
    public async Task CardPassAndRoomLoadReflectChangesImmediatelyAfterWriteResponses()
    {
        var cardPath = $"/enrollments/{_data.MutableCard.Id}";
        var analyticsPath = "/analytics/load?from=2076-10-05&to=2076-10-05" + $"&roomId={_data.SecondRoom.Id}";
        await AssertVisitsAndBookedSeatsAsync(7, 0);

        using var create = await SendAsync(HttpMethod.Post, "/enrollments", _data.MutableOwner,
            new { classId = _data.MutableClass.Id, seats = 2 }, Guid.NewGuid().ToString("N"));
        Assert.AreEqual(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        await AssertVisitsAndBookedSeatsAsync(5, 2);

        using var cancel = await SendAsync(
            HttpMethod.Post, $"/enrollments/{created.GetProperty("id").GetInt64()}/cancel", _data.MutableOwner);
        Assert.AreEqual(HttpStatusCode.OK, cancel.StatusCode);
        await AssertVisitsAndBookedSeatsAsync(7, 0);

        async Task AssertVisitsAndBookedSeatsAsync(int visits, int booked)
        {
            var card = await GetJsonAsync(cardPath, _data.MutableOwner);
            Assert.AreEqual(visits, card.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
            var load = await GetJsonAsync(analyticsPath, _data.Admin);
            AssertLoad(load.GetProperty("items").EnumerateArray().Single(), "2076-10-05", _data.SecondRoom.Id, 1, 12, booked);
        }
    }

    [TestMethod]
    public async Task ReadsRequireJwtAndAnalyticsRequiresAdminRole()
    {
        using var schedule = await SendAsync(HttpMethod.Get, SchedulePath);
        using var load = await SendAsync(HttpMethod.Get, LoadPath);
        using var details = await SendAsync(HttpMethod.Get, $"/enrollments/{_data.Card.Id}");
        using var customer = await SendAsync(HttpMethod.Get, LoadPath, _data.Other);
        Assert.AreEqual(HttpStatusCode.Unauthorized, schedule.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, load.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, details.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, customer.StatusCode);
    }

    [TestMethod]
    public async Task SwaggerPublishesOnlyClientInputsAndSuccessFieldsForReads()
    {
        using var response = await SendAsync(HttpMethod.Get, "/swagger/v1/swagger.json");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var swagger = await response.Content.ReadFromJsonAsync<JsonElement>();
        var paths = swagger.GetProperty("paths");
        var schemas = swagger.GetProperty("components").GetProperty("schemas");
        AssertContract("/schedule", ["from", "to", "roomId", "limit", "continuationToken"],
            ["items", "continuationToken"]);
        AssertContract("/analytics/load", ["from", "to", "roomId"], ["items"]);
        AssertContract("/enrollments/{id}", ["id"], ["id", "status", "seats", "createdAt", "class", "pass"]);

        void AssertContract(string path, string[] input, string[] output)
        {
            var get = paths.GetProperty(path).GetProperty("get");
            var parameters = get.GetProperty("parameters").EnumerateArray()
                .Select(x => x.GetProperty("name").GetString()!)
                .ToArray();
            CollectionAssert.AreEquivalent(input, parameters, $"Client parameters for {path}: {string.Join(", ", parameters)}");
            var schemaPath = get.GetProperty("responses").GetProperty("200").GetProperty("content")
                .GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString()!;
            var properties = schemas.GetProperty(schemaPath[(schemaPath.LastIndexOf('/') + 1)..]).GetProperty("properties");
            AssertFields(properties, output);
        }
    }

    [TestMethod]
    public async Task ReadHandlersRetainValidationErrorsAndRequireServerAuthorization()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var enrollmentHandler = scope.ServiceProvider.GetRequiredService<EnrollmentDetailsHandler>();
        var scheduleHandler = scope.ServiceProvider.GetRequiredService<ScheduleHandler>();
        var roomLoadHandler = scope.ServiceProvider.GetRequiredService<RoomLoadHandler>();

        var enrollment = await enrollmentHandler.HandleAsync(new EnrollmentDetailsRequest { EnrollmentId = _data.Card.Id });
        var schedule = await scheduleHandler.HandleAsync(new ScheduleRequest { From = Day, To = Day });
        var today = DateOnly.FromDateTime(Day);
        var load = await roomLoadHandler.HandleAsync(new RoomLoadRequest { From = today, To = today.AddDays(-1) });
        var forbidden = await roomLoadHandler.HandleAsync(new RoomLoadRequest { From = today, To = today });

        Assert.AreEqual(400, enrollment.Code);
        Assert.AreEqual("UserId", enrollment.Errors.Single().Field);
        Assert.AreEqual(400, schedule.Code);
        Assert.AreEqual("To", schedule.Errors.Single().Field);
        Assert.AreEqual(400, load.Code);
        Assert.AreEqual("To", load.Errors.Single().Field);
        Assert.AreEqual(403, forbidden.Code);
    }

    private static async Task<JsonElement> GetJsonAsync(string path, User user)
    {
        using var response = await SendAsync(HttpMethod.Get, path, user);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, User? user = null, object? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (user is not null)
        {
            var token = _factory.Services.GetRequiredService<AccessTokenService>().Create(user).AccessToken;
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await _client.SendAsync(request);
    }

    private static void AssertFields(JsonElement element, params string[] fields) =>
        CollectionAssert.AreEquivalent(fields, element.EnumerateObject().Select(x => x.Name).ToArray());

    private static void AssertLoad(
        JsonElement result, string date, long roomId, int classes, int capacity, int bookedSeats)
    {
        Assert.AreEqual(date, result.GetProperty("date").GetString());
        Assert.AreEqual(roomId, result.GetProperty("room").GetProperty("id").GetInt64());
        Assert.AreEqual(classes, result.GetProperty("classesCount").GetInt32());
        Assert.AreEqual(capacity, result.GetProperty("totalCapacity").GetInt32());
        Assert.AreEqual(bookedSeats, result.GetProperty("bookedSeats").GetInt32());
    }

    private static User CreateUser(string role) =>
        new()
        {
            Email = $"{Guid.NewGuid():N}@club.test", PasswordHash = "unused", Role = role, CreatedAt = Day
        };

    private static Class CreateClass(long roomId, DateTime startsAt, int capacity, bool cancelled = false) =>
        new()
        {
            RoomId = roomId, Title = "Read tests class", StartsAt = startsAt,
            Capacity = capacity, DurationMinutes = 60, IsCancelled = cancelled
        };

    private static Enrollment CreateEnrollment(long userId, long classId, int seats, bool cancelled = false) =>
        new()
        {
            UserId = userId, ClassId = classId, Seats = seats, Status = cancelled ? "cancelled" : "active",
            CreatedAt = Day.AddDays(-1), CancelledAt = cancelled ? Day : null
        };

    private sealed record TestData(
        User Owner,
        User Other,
        User Admin,
        User MutableOwner,
        Room FirstRoom,
        Room SecondRoom,
        Class First,
        Class Tied,
        Class Last,
        Enrollment Card,
        Enrollment MutableCard,
        Class MutableClass);
}
