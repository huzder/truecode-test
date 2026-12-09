using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;
using WebApi.Services;
using WebApi.Services.WaitlistCancel;
using WebApi.Services.WaitlistJoin;

namespace WebApi.Tests;

[TestClass]
internal sealed class WaitlistEndpointsTests
{
    private const string Route = "/enrollments/waitlist";
    private static readonly DateTimeOffset RequestTime = new(2026, 9, 22, 10, 0, 0, TimeSpan.Zero);
    private static WebApplicationFactory<Program> _factory = null!;
    private static HttpClient _client = null!;

    [ClassInitialize]
    public static void Initialize(TestContext _)
    {
        _factory = new ApiApplicationFactory().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(new FixedTimeProvider())));
        _client = _factory.CreateClient();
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
    public async Task EndpointsRequireAuthenticationAndValidateRoute()
    {
        using var join = await SendAsync(null, Route, """{"classId":1,"seats":1}""", "valid");
        using var cancel = await SendAsync(null, $"{Route}/1/cancel");
        Assert.AreEqual(HttpStatusCode.Unauthorized, join.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, cancel.StatusCode);

        var scenario = await CreateScenarioAsync([1]);
        using var invalid = await SendAsync(scenario.Users[0], $"{Route}/invalid/cancel");
        using var missing = await SendAsync(scenario.Users[0], $"{Route}/-1/cancel");
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [TestMethod]
    [DataRow(null, "key")]
    [DataRow("{", "key")]
    [DataRow("""{"seats":1}""", "key")]
    [DataRow("""{"classId":1}""", "key")]
    [DataRow("""{"classId":1,"seats":0}""", "key")]
    [DataRow("""{"classId":1,"seats":2147483648}""", "key")]
    [DataRow("""{"classId":1,"seats":"1"}""", "key")]
    [DataRow("""{"classId":1.3,"seats":1}""", "key")]
    [DataRow("""{"classId":"abc","seats":1}""", "key")]
    [DataRow("""{"classId":1,"seats":1}""", null)]
    [DataRow("""{"classId":1,"seats":1,"idempotencyKey":"body-key"}""", null)]
    [DataRow("""{"classId":1,"seats":1}""", "")]
    [DataRow("""{"classId":1,"seats":1}""", "  ")]
    public async Task JoinRejectsInvalidBodyOrMissingKey(string? body, string? key)
    {
        var scenario = await CreateScenarioAsync([1]);
        using var response = await SendAsync(scenario.Users[0], Route, body, key);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    [DataRow(0, false, "class-started")]
    [DataRow(180, true, "class-cancelled")]
    public async Task JoinRejectsStartedAndClubCancelledClasses(int minutesUntilStart, bool cancelled, string reason)
    {
        var scenario = await CreateScenarioAsync([1], minutesUntilStart: minutesUntilStart, cancelled: cancelled);
        using var response = await SendAsync(scenario.Users[0], Route, JoinBody(scenario.ClassId), "key");
        await AssertConflictAsync(response, reason);
    }

    [TestMethod]
    public async Task JoinAcceptsAnActiveEnrollmentButRequiresInsufficientSeats()
    {
        var scenario = await CreateScenarioAsync([5], capacity: 2, bookedSeats: 1);
        using var missing = await SendAsync(scenario.Users[0], Route, JoinBody(-1), "key");
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
        using var available = await SendAsync(scenario.Users[0], Route, JoinBody(scenario.ClassId), "key");
        await AssertConflictAsync(available, "seats-available");

        var joined = await JoinAsync(scenario.Users[0], scenario.ClassId, "key", 2);
        Assert.AreEqual(2, joined.Seats);
        Assert.AreEqual(1, joined.Position);

        using var details = await SendAsync(scenario.Users[0], $"/enrollments/{joined.Id}", method: HttpMethod.Get);
        using var cancelAsEnrollment = await SendAsync(scenario.Users[0], $"/enrollments/{joined.Id}/cancel");
        using var cancelActiveAsQueue = await SendAsync(scenario.Users[0], $"{Route}/{scenario.EnrollmentId}/cancel");
        Assert.AreEqual(HttpStatusCode.NotFound, details.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, cancelAsEnrollment.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, cancelActiveAsQueue.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var userEnrollments = await unitOfWork.Enrollment.GetByUserAsync(scenario.Users[0].Id);
        var trainingClass = await unitOfWork.Class.GetWithEnrollmentsAsync(scenario.ClassId);
        Assert.IsNotNull(trainingClass);
        Assert.AreEqual(scenario.EnrollmentId, userEnrollments.Single().Id);
        Assert.AreEqual(scenario.EnrollmentId, trainingClass.Enrollments.Single().Id);
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        Assert.AreEqual("queued", (await db.Enrollments.SingleAsync(row => row.Id == joined.Id)).Status);
        Assert.AreEqual(1, (await db.Enrollments.SingleAsync(row => row.Id == scenario.EnrollmentId)).Seats);
        Assert.AreEqual(5, (await db.Passes.SingleAsync(row => row.UserId == scenario.Users[0].Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task ReplayRetainsOriginalPositionAfterQueueChangesAndUsesTokenOwner()
    {
        var scenario = await CreateScenarioAsync([1, 1, 1, 1]);
        var first = await JoinAsync(scenario.Users[1], scenario.ClassId, "first");
        var second = await JoinAsync(scenario.Users[2], scenario.ClassId, "second");
        Assert.AreEqual(2, second.Position);
        Assert.AreEqual(first.CreatedAt, second.CreatedAt);

        using var notOwner = await SendAsync(scenario.Users[2], $"{Route}/{first.Id}/cancel");
        Assert.AreEqual(HttpStatusCode.NotFound, notOwner.StatusCode);
        using var cancel = await SendAsync(scenario.Users[1], $"{Route}/{first.Id}/cancel");
        Assert.AreEqual(HttpStatusCode.OK, cancel.StatusCode);
        Assert.AreEqual($$"""{"id":{{first.Id}},"status":"cancelled"}""", await cancel.Content.ReadAsStringAsync());

        var replay = await JoinAsync(scenario.Users[2], scenario.ClassId, "second");
        Assert.AreEqual(second, replay);
        using var conflict = await SendAsync(scenario.Users[2], Route, JoinBody(scenario.ClassId, 2), "second");
        await AssertConflictAsync(conflict, "idempotency-key-conflict");

        long impersonatedId = scenario.Users[2].Id;
        using var join = await SendAsync(scenario.Users[3], Route,
            $$"""{"classId":{{scenario.ClassId}},"seats":1,"userId":{{impersonatedId}}}""", "third");
        Assert.AreEqual(HttpStatusCode.Created, join.StatusCode);
        using var payload = JsonDocument.Parse(await join.Content.ReadAsStringAsync());
        var result = payload.RootElement;
        CollectionAssert.AreEquivalent(
            new[] { "id", "classId", "seats", "position", "createdAt" },
            result.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.AreEqual(2, result.GetProperty("position").GetInt32());
        StringAssert.EndsWith(result.GetProperty("createdAt").GetString(), "Z");
        using var cancelOwn = await SendAsync(scenario.Users[3], $"{Route}/{result.GetProperty("id").GetInt64()}/cancel");
        Assert.AreEqual(HttpStatusCode.OK, cancelOwn.StatusCode);

        var rejoined = await JoinAsync(scenario.Users[1], scenario.ClassId, "new-first");
        using var repeatedCancel = await SendAsync(scenario.Users[1], $"{Route}/{first.Id}/cancel");
        Assert.AreEqual(HttpStatusCode.OK, repeatedCancel.StatusCode);
        Assert.AreEqual(await cancel.Content.ReadAsStringAsync(), await repeatedCancel.Content.ReadAsStringAsync());
        Assert.AreNotEqual(first.Id, rejoined.Id);
        using var alreadyWaiting = await SendAsync(scenario.Users[1], Route, JoinBody(scenario.ClassId), "another");
        await AssertConflictAsync(alreadyWaiting, "already-waiting");

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var entries = await db.Enrollments.Where(entry => entry.ClassId == scenario.ClassId && entry.Status.StartsWith("queue")).ToListAsync();
        Assert.AreEqual(4, entries.Count);
        Assert.AreEqual(2, entries.Count(entry => entry.Status == "queue-cancelled"));

    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ConcurrentJoinsProduceOnlyOneEntry(bool sameKey)
    {
        var scenario = await CreateScenarioAsync([1]);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async index =>
        {
            using var response = await SendAsync(scenario.Users[0], Route,
                JoinBody(scenario.ClassId), sameKey ? "same" : $"key-{index}");
            return (response.StatusCode, Body: await response.Content.ReadAsStringAsync());
        }));

        Assert.AreEqual(sameKey ? 2 : 1, results.Count(result => result.StatusCode == HttpStatusCode.Created));
        if (sameKey)
        {
            Assert.AreEqual(results[0].Body, results[1].Body);
        }
        else
        {
            var result = results.Single(item => item.StatusCode == HttpStatusCode.Conflict);
            using var problem = JsonDocument.Parse(result.Body);
            Assert.AreEqual("already-waiting", problem.RootElement.GetProperty("reason").GetString());
        }
    }

    [TestMethod]
    public async Task CancelRetriesWhenEntryIsDeletedConcurrently()
    {
        var scenario = await CreateScenarioAsync([1, 1]);
        var customer = scenario.Users[1];
        var joined = await JoinAsync(customer, scenario.ClassId, "before-delete");
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Enrollments.Where(entry => entry.Id == joined.Id).ExecuteDeleteAsync();

        var pending = SendAsync(customer, $"{Route}/{joined.Id}/cancel");
        await PostgresConcurrency.WaitForBlockedTransactionAsync(db);
        await transaction.CommitAsync();

        using var response = await pending;
        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);

        Assert.IsFalse(await db.Enrollments.AnyAsync(entry => entry.Id == joined.Id));
    }

    [TestMethod]
    public async Task ConcurrentWithdrawalAndPromotionHaveOneConsistentOutcome()
    {
        var scenario = await CreateScenarioAsync([1, 1]);
        var owner = scenario.Users[0];
        var customer = scenario.Users[1];
        var joined = await JoinAsync(customer, scenario.ClassId, "withdraw-or-promote");

        var withdrawal = SendAsync(customer, $"{Route}/{joined.Id}/cancel");
        var cancellation = SendAsync(owner, $"/enrollments/{scenario.EnrollmentId}/cancel");
        await Task.WhenAll(withdrawal, cancellation);
        using var withdrawn = await withdrawal;
        using var cancelled = await cancellation;
        Assert.AreEqual(HttpStatusCode.OK, cancelled.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var entry = await db.Enrollments.SingleAsync(row => row.Id == joined.Id);
        var active = await db.Enrollments.SingleOrDefaultAsync(row =>
            row.ClassId == scenario.ClassId && row.Status == "active");
        var pass = await db.Passes.SingleAsync(row => row.UserId == customer.Id);
        if (withdrawn.StatusCode == HttpStatusCode.OK)
        {
            Assert.AreEqual("queue-cancelled", entry.Status);
            Assert.IsNull(active);
            Assert.AreEqual(1, pass.RemainingVisits);
        }
        else
        {
            await AssertConflictAsync(withdrawn, "waitlist-already-promoted");
            Assert.AreEqual("queue-promoted", entry.Status);
            Assert.IsNotNull(active);
            Assert.AreEqual(customer.Id, active.UserId);
            Assert.AreEqual(0, pass.RemainingVisits);
        }
    }

    [TestMethod]
    public async Task CancellationPromotesFirstEligibleEntryBeforeResponseAndDebitsOnce()
    {
        var scenario = await CreateScenarioAsync([1, 2, 0, 2, 2]);
        var withdrew = await JoinAsync(scenario.Users[1], scenario.ClassId, "withdrew");
        await JoinAsync(scenario.Users[2], scenario.ClassId, "exhausted");
        var winner = await JoinAsync(scenario.Users[3], scenario.ClassId, "winner");
        await JoinAsync(scenario.Users[4], scenario.ClassId, "later");

        using var withdraw = await SendAsync(scenario.Users[1], $"{Route}/{withdrew.Id}/cancel");
        Assert.AreEqual(HttpStatusCode.OK, withdraw.StatusCode);
        var route = $"/enrollments/{scenario.EnrollmentId}/cancel";
        using var cancel = await SendAsync(scenario.Users[0], route);
        using var repeat = await SendAsync(scenario.Users[0], route);
        Assert.AreEqual(HttpStatusCode.OK, cancel.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, repeat.StatusCode);
        Assert.AreEqual(await cancel.Content.ReadAsStringAsync(), await repeat.Content.ReadAsStringAsync());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var active = await db.Enrollments.SingleAsync(row => row.ClassId == scenario.ClassId && row.Status == "active");
        Assert.AreEqual(scenario.Users[3].Id, active.UserId);
        Assert.AreEqual(1, active.Seats);
        var userIds = scenario.Users.Select(user => user.Id).ToArray();
        var balances = await db.Passes.Where(pass => userIds.Contains(pass.UserId))
            .ToDictionaryAsync(pass => pass.UserId, pass => pass.RemainingVisits);
        CollectionAssert.AreEqual(new[] { 2, 2, 0, 1, 2 }, userIds.Select(id => balances[id]).ToArray());

        var promoted = await db.Enrollments.SingleAsync(entry => entry.Id == winner.Id);
        Assert.AreEqual("queue-promoted", promoted.Status);

        using var promotedCancel = await SendAsync(scenario.Users[3], $"{Route}/{winner.Id}/cancel");
        await AssertConflictAsync(promotedCancel, "waitlist-already-promoted");
    }

    [TestMethod]
    public async Task CancellationPromotesMultipleGroupsUpToAvailableCapacity()
    {
        var scenario = await CreateScenarioAsync([0, 1, 2, 1, 1], capacity: 4, bookedSeats: 4);
        var first = await JoinAsync(scenario.Users[1], scenario.ClassId, "first");
        var second = await JoinAsync(scenario.Users[2], scenario.ClassId, "second", 2);
        var third = await JoinAsync(scenario.Users[3], scenario.ClassId, "third");
        var remaining = await JoinAsync(scenario.Users[4], scenario.ClassId, "remaining");

        using var cancel = await SendAsync(scenario.Users[0], $"/enrollments/{scenario.EnrollmentId}/cancel");
        Assert.AreEqual(HttpStatusCode.OK, cancel.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var classRows = db.Enrollments.Where(row => row.ClassId == scenario.ClassId);
        var promotedIds = await classRows.Where(row => row.Status == "queue-promoted").Select(row => row.Id).ToArrayAsync();
        CollectionAssert.AreEquivalent(new[] { first.Id, second.Id, third.Id }, promotedIds);
        var activeBookings = await classRows.Where(row => row.Status == "active")
            .ToDictionaryAsync(row => row.UserId, row => row.Seats);
        var promotedUserIds = scenario.Users[1..4].Select(user => user.Id).ToArray();
        CollectionAssert.AreEquivalent(promotedUserIds, activeBookings.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2, 1 }, promotedUserIds.Select(id => activeBookings[id]).ToArray());
        Assert.AreEqual("queued", (await classRows.SingleAsync(row => row.Id == remaining.Id)).Status);

        var userIds = scenario.Users.Select(user => user.Id).ToArray();
        var visits = await db.Passes.Where(row => userIds.Contains(row.UserId))
            .ToDictionaryAsync(row => row.UserId, row => row.RemainingVisits);
        CollectionAssert.AreEqual(new[] { 4, 0, 0, 0, 1 }, userIds.Select(id => visits[id]).ToArray());
    }

    [TestMethod]
    public async Task FirstEligibleGroupKeepsPriorityUntilAllItsSeatsAreFree()
    {
        var scenario = await CreateScenarioAsync([2, 3, 2, 1], capacity: 2);
        await JoinAsync(scenario.Users[1], scenario.ClassId, "too-large", 3);
        await JoinAsync(scenario.Users[2], scenario.ClassId, "group", 2);
        await JoinAsync(scenario.Users[3], scenario.ClassId, "single");

        var enrollmentRoute = $"/enrollments/{scenario.EnrollmentId}";
        using var reduced = await SendAsync(scenario.Users[0], $"{enrollmentRoute}/seats", """{"seats":1}""");
        Assert.AreEqual(HttpStatusCode.OK, reduced.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var active = db.Enrollments.AsNoTracking().Where(row => row.ClassId == scenario.ClassId && row.Status == "active");
        Assert.AreEqual(scenario.EnrollmentId, (await active.SingleAsync()).Id);

        using var cancelled = await SendAsync(scenario.Users[0], $"{enrollmentRoute}/cancel");
        Assert.AreEqual(HttpStatusCode.OK, cancelled.StatusCode);
        var promoted = await active.SingleAsync();
        Assert.AreEqual(scenario.Users[2].Id, promoted.UserId);
        Assert.AreEqual(2, promoted.Seats);
    }

    [TestMethod]
    public async Task ReducingAnOverbookedClassLeavesTheQueueWaitingUntilThereIsSpace()
    {
        var scenario = await CreateScenarioAsync([1, 1], capacity: 2, bookedSeats: 4);
        var waiting = await JoinAsync(scenario.Users[1], scenario.ClassId, "waiting");
        var route = $"/enrollments/{scenario.EnrollmentId}/seats";

        using var stillOverbooked = await SendAsync(scenario.Users[0], route, """{"seats":3}""");
        Assert.AreEqual(HttpStatusCode.OK, stillOverbooked.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var entry = db.Enrollments.AsNoTracking().Where(row => row.Id == waiting.Id);
        Assert.AreEqual("queued", (await entry.SingleAsync()).Status);

        using var withSpace = await SendAsync(scenario.Users[0], route, """{"seats":1}""");
        Assert.AreEqual(HttpStatusCode.OK, withSpace.StatusCode);

        var promoted = await entry.SingleAsync();
        Assert.AreEqual("queue-promoted", promoted.Status);
        var active = await db.Enrollments.Where(row => row.ClassId == scenario.ClassId && row.Status == "active")
            .ToDictionaryAsync(row => row.UserId, row => row.Seats);
        Assert.AreEqual(1, active[scenario.Users[1].Id]);
        Assert.AreEqual(2, active.Values.Sum());
    }

    [TestMethod]
    [DataRow(false, 180, true)]
    [DataRow(true, 180, false)]
    [DataRow(false, 0, false)]
    public async Task WithdrawalReallocatesOnlyForUpcomingClasses(bool cancelled, int minutesUntilStart, bool promoted)
    {
        var scenario = await CreateScenarioAsync([0, 2, 1], capacity: 2, bookedSeats: 2);
        var head = await JoinAsync(scenario.Users[1], scenario.ClassId, "head", 2);
        var next = await JoinAsync(scenario.Users[2], scenario.ClassId, "next", 1);

        using var reduce = await SendAsync(scenario.Users[0], $"/enrollments/{scenario.EnrollmentId}/seats", """{"seats":1}""");
        Assert.AreEqual(HttpStatusCode.OK, reduce.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var startsAt = RequestTime.AddMinutes(minutesUntilStart).UtcDateTime;
        await db.Classes.Where(x => x.Id == scenario.ClassId).ExecuteUpdateAsync(update => update
            .SetProperty(x => x.IsCancelled, cancelled)
            .SetProperty(x => x.StartsAt, startsAt));

        using var response = await SendAsync(scenario.Users[1], $"{Route}/{head.Id}/cancel");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var row = await db.Enrollments.SingleAsync(x => x.Id == next.Id);
        var pass = await db.Passes.SingleAsync(x => x.UserId == scenario.Users[2].Id);
        Assert.AreEqual(promoted ? "queue-promoted" : "queued", row.Status);
        Assert.AreEqual(promoted ? 0 : 1, pass.RemainingVisits);
        Assert.AreEqual(promoted ? 1 : 0, await db.Enrollments.CountAsync(x =>
            x.ClassId == scenario.ClassId && x.UserId == scenario.Users[2].Id && x.Status == "active"));

        using var retry = await SendAsync(scenario.Users[1], $"{Route}/{head.Id}/cancel");
        Assert.AreEqual(await response.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task HandlerRejectsDirectInvocationWithoutIdentityOrHeader()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var join = scope.ServiceProvider.GetRequiredService<WaitlistJoinHandler>();
        var cancel = scope.ServiceProvider.GetRequiredService<WaitlistCancelHandler>();

        var noIdentity = await join.HandleAsync(new WaitlistJoinRequest
        {
            Body = new EnrollmentSeatsBody { ClassId = 1, Seats = 1 }, IdempotencyKey = "key"
        });
        Assert.AreEqual(400, noIdentity.Code);
        Assert.AreEqual("UserId", noIdentity.Errors.Single().Field);
        var noHeader = await join.HandleAsync(new WaitlistJoinRequest
        {
            UserId = 1, Body = new EnrollmentSeatsBody { ClassId = 1, Seats = 1 }, IdempotencyKey = " "
        });
        Assert.AreEqual(400, noHeader.Code);
        Assert.AreEqual(nameof(IdempotentEnrollmentRequest.IdempotencyKey), noHeader.Errors.Single().Field);
        Assert.AreEqual(400, (await cancel.HandleAsync(new WaitlistCancelRequest { WaitlistEntryId = 1 })).Code);
    }

    private static async Task<Scenario> CreateScenarioAsync(
        int[] remainingVisits,
        int capacity = 1,
        int? bookedSeats = null,
        int minutesUntilStart = 180,
        bool cancelled = false)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var users = remainingVisits.Select(_ => new User
        {
            Email = $"{Guid.NewGuid():N}@club.test",
            PasswordHash = "unused",
            Role = "user",
            CreatedAt = RequestTime.UtcDateTime.AddDays(-1)
        }).ToArray();
        db.Users.AddRange(users);
        var trainingClass = new Class
        {
            RoomId = await db.Rooms.OrderBy(room => room.Id).Select(room => room.Id).FirstAsync(),
            Title = "Waitlist test",
            StartsAt = RequestTime.AddMinutes(minutesUntilStart).UtcDateTime,
            DurationMinutes = 60,
            Capacity = capacity,
            IsCancelled = cancelled
        };
        db.Classes.Add(trainingClass);
        await db.SaveChangesAsync();

        db.Passes.AddRange(users.Select((user, index) => new Pass
        {
            UserId = user.Id,
            RemainingVisits = remainingVisits[index],
            ValidUntil = DateOnly.FromDateTime(RequestTime.UtcDateTime)
        }));
        var enrollment = new Enrollment
        {
            UserId = users[0].Id,
            ClassId = trainingClass.Id,
            Seats = bookedSeats ?? capacity,
            Status = "active",
            CreatedAt = RequestTime.UtcDateTime.AddHours(-1)
        };
        db.Enrollments.Add(enrollment);
        await db.SaveChangesAsync();
        return new(trainingClass.Id, enrollment.Id, users);
    }

    private static async Task<WaitlistJoinResponse> JoinAsync(User user, long classId, string key, int seats = 1)
    {
        using var response = await SendAsync(user, Route, JoinBody(classId, seats), key);
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<WaitlistJoinResponse>();
        Assert.IsNotNull(result);
        return result;
    }

    private static string JoinBody(long classId, int seats = 1) => $$"""{"classId":{{classId}},"seats":{{seats}}}""";

    private static async Task<HttpResponseMessage> SendAsync(
        User? user, string path, string? body = null, string? key = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path);
        if (user is not null)
        {
            var tokens = _factory.Services.GetRequiredService<AccessTokenService>();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Create(user).AccessToken);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        return await _client.SendAsync(request);
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response, string reason)
    {
        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.AreEqual(409, payload.RootElement.GetProperty("status").GetInt32());
        Assert.AreEqual(reason, payload.RootElement.GetProperty("reason").GetString());
    }

    private sealed record Scenario(long ClassId, long EnrollmentId, User[] Users);

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => RequestTime;
    }
}
