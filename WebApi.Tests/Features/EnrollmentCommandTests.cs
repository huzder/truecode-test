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
using WebApi.Services.Booking;
using WebApi.Services.EnrollmentCancel;
using WebApi.Services.EnrollmentCreate;
using WebApi.Services.EnrollmentUpdateSeats;
using static WebApi.Tests.PostgresConcurrency;

namespace WebApi.Tests;

[TestClass]
internal sealed class EnrollmentCommandTests
{
    private static readonly DateTimeOffset RequestTime = new DateTimeOffset(2030, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(120);
    private static readonly DateOnly Today = DateOnly.FromDateTime(RequestTime.UtcDateTime);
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
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [TestMethod]
    public async Task ConcurrentCreateReplaysExactResponseAfterSeatsChanged()
    {
        var user = await AddUserAsync(5);
        var trainingClass = await AddClassAsync(4, 180);
        var key = new string('k', 600);
        var body = new { classId = trainingClass.Id, seats = 2, userId = "ignored", requestDateTime = "ignored" };

        var results = await Task.WhenAll(
            PostAsync(user, "/enrollments", body, key),
            PostAsync(user, "/enrollments", body, key));
        using var first = results[0];
        using var concurrent = results[1];
        var original = await ReadSuccessAsync(first, HttpStatusCode.Created);
        var enrollmentId = original.GetProperty("id").GetInt64();
        Assert.AreEqual(RequestTime.UtcDateTime, original.GetProperty("createdAt").GetDateTime());
        Assert.AreEqual(original.GetRawText(), (await ReadSuccessAsync(concurrent, HttpStatusCode.Created)).GetRawText());
        Assert.AreEqual(5, original.EnumerateObject().Count());
        Assert.AreEqual(3, await RemainingVisitsAsync(user));

        using var resized = await PostAsync(user, $"/enrollments/{enrollmentId}/seats", new { seats = 1 });
        var card = await ReadSuccessAsync(resized, HttpStatusCode.OK);
        Assert.AreEqual(1, card.GetProperty("seats").GetInt32());
        Assert.AreEqual(4, card.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(original.GetProperty("createdAt").GetString(), card.GetProperty("createdAt").GetString());

        using var replay = await PostAsync(user, "/enrollments", body, key);
        using var keyConflict = await PostAsync(user, "/enrollments", new { classId = trainingClass.Id, seats = 1 }, key);
        using var distinct = await PostAsync(user, "/enrollments", body, key + "x");
        Assert.AreEqual(original.GetRawText(), (await ReadSuccessAsync(replay, HttpStatusCode.Created)).GetRawText());
        await AssertConflictAsync(keyConflict, "idempotency-key-conflict");
        var secondEnrollment = await ReadSuccessAsync(distinct, HttpStatusCode.Created);
        Assert.AreNotEqual(enrollmentId, secondEnrollment.GetProperty("id").GetInt64());
        Assert.AreEqual(2, await RemainingVisitsAsync(user));
    }

    [TestMethod]
    public async Task ConcurrentRequestsCannotSpendOneVisitOnDifferentClasses()
    {
        var user = await AddUserAsync(1);
        var earlier = await AddClassAsync(3, 180);
        var later = await AddClassAsync(3, 240);

        var results = await Task.WhenAll(
            PostAsync(user, "/enrollments", new { classId = earlier.Id, seats = 1 }, "first"),
            PostAsync(user, "/enrollments", new { classId = later.Id, seats = 1 }, "second"));
        using var first = results[0];
        using var second = results[1];
        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
            results.Select(response => response.StatusCode).ToArray());
        await AssertConflictAsync(results.Single(response => response.StatusCode == HttpStatusCode.Conflict), "pass-exhausted");
        Assert.AreEqual(0, await RemainingVisitsAsync(user));
    }

    [TestMethod]
    public async Task RejectedCreateLeavesKeyAvailableAndSuccessReturnsPersistedSnapshot()
    {
        var user = await AddUserAsync(2, Today);
        var trainingClass = await AddClassAsync(2, 180);
        var otherClass = await AddClassAsync(2, 180);
        const string key = "retry-with-available-capacity";

        using var rejected = await PostAsync(user, "/enrollments", new { classId = trainingClass.Id, seats = 3 }, key);
        await AssertConflictAsync(rejected, "capacity-exceeded");
        Assert.AreEqual(2, await RemainingVisitsAsync(user));

        using var created = await PostAsync(user, "/enrollments", new { classId = trainingClass.Id, seats = 2 }, key);
        var body = await ReadSuccessAsync(created, HttpStatusCode.Created);
        using var other = await PostAsync(user, "/enrollments", new { classId = otherClass.Id, seats = 2 }, key);
        await AssertConflictAsync(other, "idempotency-key-conflict");

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var enrollment = await db.Enrollments.SingleAsync(row => row.UserId == user.Id);
        Assert.AreEqual(0, await RemainingVisitsAsync(user));
        Assert.AreEqual(enrollment.Id, body.GetProperty("id").GetInt64());
        Assert.AreEqual(enrollment.ClassId, body.GetProperty("classId").GetInt64());
        Assert.AreEqual(enrollment.Seats, body.GetProperty("seats").GetInt32());
        Assert.AreEqual(enrollment.CreatedAt, body.GetProperty("createdAt").GetDateTime());
    }

    [TestMethod]
    public async Task ConcurrentClientsCannotBookTheSameLastSeat()
    {
        var firstUser = await AddUserAsync(1);
        var secondUser = await AddUserAsync(1);
        var trainingClass = await AddClassAsync(1, 180);
        var body = new { classId = trainingClass.Id, seats = 1 };

        var results = await Task.WhenAll(
            PostAsync(firstUser, "/enrollments", body, "create"),
            PostAsync(secondUser, "/enrollments", body, "create"));
        using var first = results[0];
        using var second = results[1];
        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
            results.Select(response => response.StatusCode).ToArray());
        await AssertConflictAsync(results.Single(response => response.StatusCode == HttpStatusCode.Conflict), "capacity-exceeded");
        Assert.AreEqual(1, await RemainingVisitsAsync(firstUser) + await RemainingVisitsAsync(secondUser));
    }

    [TestMethod]
    public async Task CreateAndResizeCompeteForTheSameLastSeat()
    {
        var owner = await AddUserAsync(1);
        var other = await AddUserAsync(1);
        var trainingClass = await AddClassAsync(2, 180);
        var enrollmentId = await AddEnrollmentAsync(owner, trainingClass.Id, 1);

        var results = await Task.WhenAll(
            PostAsync(other, "/enrollments", new { classId = trainingClass.Id, seats = 1 }, "last-seat"),
            PostAsync(owner, $"/enrollments/{enrollmentId}/seats", new { seats = 2 }));
        using var create = results[0];
        using var resize = results[1];
        Assert.AreEqual(1, results.Count(response => response.IsSuccessStatusCode));
        await AssertConflictAsync(results.Single(response => !response.IsSuccessStatusCode), "capacity-exceeded");
        Assert.AreEqual(1, await RemainingVisitsAsync(owner) + await RemainingVisitsAsync(other));
    }

    [TestMethod]
    [DataRow(120, false, 2)]
    [DataRow(119, false, 0)]
    [DataRow(-10, true, 2)]
    public async Task CancelUsesRefundRulesAndReplaysWithoutRefundingAgain(int minutes, bool classCancelled, int refund)
    {
        var user = await AddUserAsync(0, Today.AddDays(-1));
        var trainingClass = await AddClassAsync(3, minutes, classCancelled);
        var enrollmentId = await AddEnrollmentAsync(user, trainingClass.Id, 2);

        var results = await Task.WhenAll(
            PostAsync(user, $"/enrollments/{enrollmentId}/cancel"),
            PostAsync(user, $"/enrollments/{enrollmentId}/cancel"));
        using var first = results[0];
        using var second = results[1];
        var cancelled = await ReadSuccessAsync(first, HttpStatusCode.OK);
        var replay = await ReadSuccessAsync(second, HttpStatusCode.OK);
        Assert.AreEqual(cancelled.GetRawText(), replay.GetRawText());
        Assert.AreEqual("cancelled", cancelled.GetProperty("status").GetString());
        Assert.AreEqual(refund, cancelled.GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(3, cancelled.EnumerateObject().Count());
        Assert.AreEqual(refund, await RemainingVisitsAsync(user));

        using var details = await SendAsync(HttpMethod.Get, user, $"/enrollments/{enrollmentId}");
        var card = await ReadSuccessAsync(details, HttpStatusCode.OK);
        Assert.AreEqual("cancelled", card.GetProperty("status").GetString());
        Assert.AreEqual(2, card.GetProperty("seats").GetInt32());
        Assert.AreEqual(classCancelled, card.GetProperty("class").GetProperty("isCancelled").GetBoolean());
    }

    [TestMethod]
    public async Task ResizeDebitsOnlyIncreaseAndNoOpAllowsExpiredPass()
    {
        var validUser = await AddUserAsync(2, Today);
        var expiredUser = await AddUserAsync(0, Today.AddDays(-1));
        var trainingClass = await AddClassAsync(5, 180);
        var validEnrollmentId = await AddEnrollmentAsync(validUser, trainingClass.Id, 1);
        var expiredEnrollmentId = await AddEnrollmentAsync(expiredUser, trainingClass.Id, 2);

        using var noChange = await PostAsync(expiredUser, $"/enrollments/{expiredEnrollmentId}/seats", new { seats = 2 });
        using var conflict = await PostAsync(expiredUser, $"/enrollments/{expiredEnrollmentId}/seats", new { seats = 3 });
        using var increase = await PostAsync(validUser, $"/enrollments/{validEnrollmentId}/seats", new { seats = 3 });
        var unchanged = await ReadSuccessAsync(noChange, HttpStatusCode.OK);
        Assert.AreEqual(2, unchanged.GetProperty("seats").GetInt32());
        await AssertConflictAsync(conflict, "pass-expired");
        var increased = await ReadSuccessAsync(increase, HttpStatusCode.OK);
        Assert.AreEqual(3, increased.GetProperty("seats").GetInt32());
        Assert.AreEqual(0, increased.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
    }

    [TestMethod]
    public async Task DecreaseThenCancelPromoteWaitingGroupsInTheSameOperation()
    {
        var owner = await AddUserAsync(0, Today.AddDays(-1));
        var firstUser = await AddUserAsync(3);
        var secondUser = await AddUserAsync(3);
        var trainingClass = await AddClassAsync(3, 180);
        var enrollmentId = await AddEnrollmentAsync(owner, trainingClass.Id, 3);
        var body = new { classId = trainingClass.Id, seats = 1 };
        using var first = await PostAsync(firstUser, "/enrollments/waitlist", body, "first");
        using var second = await PostAsync(secondUser, "/enrollments/waitlist", body, "second");
        await ReadSuccessAsync(first, HttpStatusCode.Created);
        await ReadSuccessAsync(second, HttpStatusCode.Created);

        using var decrease = await PostAsync(owner, $"/enrollments/{enrollmentId}/seats", new { seats = 2 });
        var decreased = await ReadSuccessAsync(decrease, HttpStatusCode.OK);
        Assert.AreEqual(1, decreased.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(2, await RemainingVisitsAsync(firstUser));
        Assert.AreEqual(3, await RemainingVisitsAsync(secondUser));

        using var cancel = await PostAsync(owner, $"/enrollments/{enrollmentId}/cancel");
        var cancelled = await ReadSuccessAsync(cancel, HttpStatusCode.OK);
        Assert.AreEqual(2, cancelled.GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(2, await RemainingVisitsAsync(firstUser));
        Assert.AreEqual(2, await RemainingVisitsAsync(secondUser));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var promoted = await db.Enrollments.Where(x => x.ClassId == trainingClass.Id && x.Status == "active")
            .OrderBy(x => x.Id).Select(x => x.UserId).ToListAsync();
        CollectionAssert.AreEqual(new[] { firstUser.Id, secondUser.Id }, promoted);
    }

    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(2, 0)]
    public async Task ResizeReturnsFinalBalanceWhenOwnerAlsoReceivesPromotion(int queuedSeats, int remainingVisits)
    {
        var owner = await AddUserAsync(0);
        var trainingClass = await AddClassAsync(3, 180);
        var enrollmentId = await AddEnrollmentAsync(owner, trainingClass.Id, 3);
        using var queued = await PostAsync(owner, "/enrollments/waitlist",
            new { classId = trainingClass.Id, seats = queuedSeats }, "extra-seats");
        await ReadSuccessAsync(queued, HttpStatusCode.Created);

        using var resized = await PostAsync(owner, $"/enrollments/{enrollmentId}/seats", new { seats = 1 });
        var card = await ReadSuccessAsync(resized, HttpStatusCode.OK);
        Assert.AreEqual(1, card.GetProperty("seats").GetInt32());
        Assert.AreEqual(remainingVisits, card.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(remainingVisits, await RemainingVisitsAsync(owner));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        Assert.AreEqual(queuedSeats + 1, await db.Enrollments
            .Where(row => row.ClassId == trainingClass.Id && row.Status == "active").SumAsync(row => row.Seats));
    }

    [TestMethod]
    public async Task RefundWithoutPassDoesNotCancelEnrollment()
    {
        var user = await AddUserAsync(1);
        var trainingClass = await AddClassAsync(2, 180);
        var enrollmentId = await AddEnrollmentAsync(user, trainingClass.Id, 1);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        await db.Passes.Where(pass => pass.UserId == user.Id).ExecuteDeleteAsync();

        using var response = await PostAsync(user, $"/enrollments/{enrollmentId}/cancel");
        Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        var enrollment = await db.Enrollments.SingleAsync(row => row.Id == enrollmentId);
        Assert.AreEqual("active", enrollment.Status);
        Assert.AreEqual(0, enrollment.RefundedVisits);
    }

    [TestMethod]
    [DataRow(null, "key")]
    [DataRow("{", "key")]
    [DataRow("{\"seats\":1}", "key")]
    [DataRow("{\"classId\":1}", "key")]
    [DataRow("{\"classId\":\"1\",\"seats\":1}", "key")]
    [DataRow("{\"classId\":1,\"seats\":0}", "key")]
    [DataRow("{\"classId\":1,\"seats\":1}", null)]
    [DataRow("{\"classId\":1,\"seats\":1,\"idempotencyKey\":\"body-key\"}", null)]
    [DataRow("{\"classId\":1,\"seats\":1}", "   ")]
    public async Task RejectsMalformedCreateRequest(string? body, string? key)
    {
        var user = await AddUserAsync(1);
        using var response = await SendAsync(HttpMethod.Post, user, "/enrollments",
            body is null ? null : new StringContent(body, Encoding.UTF8, "application/json"), key);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual(1, await RemainingVisitsAsync(user));
    }

    [TestMethod]
    public async Task RouteIdsAndOwnershipAreVerifiedBeforeMutation()
    {
        var owner = await AddUserAsync(2);
        var stranger = await AddUserAsync(2);
        var trainingClass = await AddClassAsync(3, 180);
        var enrollmentId = await AddEnrollmentAsync(owner, trainingClass.Id, 1);

        using var badCancel = await PostAsync(owner, "/enrollments/invalid/cancel");
        using var badResize = await PostAsync(owner, "/enrollments/invalid/seats", new { seats = 2 });
        using var foreignCancel = await PostAsync(stranger, $"/enrollments/{enrollmentId}/cancel");
        using var foreignResize = await PostAsync(stranger, $"/enrollments/{enrollmentId}/seats", new { seats = 2 });
        using var noResizeBody = await PostAsync(owner, $"/enrollments/{enrollmentId}/seats");
        Assert.AreEqual(HttpStatusCode.BadRequest, badCancel.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, badResize.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, foreignCancel.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, foreignResize.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, noResizeBody.StatusCode);
        Assert.AreEqual(2, await RemainingVisitsAsync(owner));
    }

    [TestMethod]
    [DataRow(0, false, false, "class-started")]
    [DataRow(180, true, false, "class-cancelled")]
    [DataRow(180, false, true, "pass-expired")]
    public async Task CreateRejectsUnavailableClassOrExpiredPass(int minutes, bool cancelled, bool expired, string reason)
    {
        var user = await AddUserAsync(2, expired ? Today.AddDays(-1) : Today);
        var trainingClass = await AddClassAsync(3, minutes, cancelled);

        using var response = await PostAsync(user, "/enrollments", new { classId = trainingClass.Id, seats = 1 }, "create");

        await AssertConflictAsync(response, reason);
        Assert.AreEqual(2, await RemainingVisitsAsync(user));
    }

    [TestMethod]
    public async Task CommandsReturnNotFoundForMissingResource()
    {
        var user = await AddUserAsync(2);
        const long missingId = -1;

        using var create = await PostAsync(user, "/enrollments", new { classId = missingId, seats = 1 }, "create");
        using var resize = await PostAsync(user, $"/enrollments/{missingId}/seats", new { seats = 1 });
        using var cancel = await PostAsync(user, $"/enrollments/{missingId}/cancel");

        Assert.AreEqual(HttpStatusCode.NotFound, create.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, resize.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, cancel.StatusCode);
        Assert.AreEqual(2, await RemainingVisitsAsync(user));
    }

    [TestMethod]
    public async Task ResizeRequiresPassToReturnEnrollmentCard()
    {
        var user = await AddUserAsync(2);
        var trainingClass = await AddClassAsync(3, 180);
        var enrollmentId = await AddEnrollmentAsync(user, trainingClass.Id, 1);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        await db.Passes.Where(pass => pass.UserId == user.Id).ExecuteDeleteAsync();

        using var response = await PostAsync(user, $"/enrollments/{enrollmentId}/seats", new { seats = 1 });

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("seats")]
    public async Task CommandRetriesWhenConcurrentTransactionDeletesEnrollment(string action)
    {
        var user = await AddUserAsync(2);
        var trainingClass = await AddClassAsync(3, 180);
        var enrollmentId = await AddEnrollmentAsync(user, trainingClass.Id, 1);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Enrollments.Where(enrollment => enrollment.Id == enrollmentId).ExecuteDeleteAsync();

        var pending = PostAsync(user, $"/enrollments/{enrollmentId}/{action}", action == "seats" ? new { seats = 2 } : null);
        await WaitForBlockedTransactionAsync(db);
        await transaction.CommitAsync();

        using var response = await pending;
        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual(2, await RemainingVisitsAsync(user));
    }

    [TestMethod]
    public async Task CancelRejectsActiveEnrollmentAtExactStart()
    {
        var user = await AddUserAsync(2);
        var trainingClass = await AddClassAsync(3, 0);
        var enrollmentId = await AddEnrollmentAsync(user, trainingClass.Id, 1);

        using var response = await PostAsync(user, $"/enrollments/{enrollmentId}/cancel");

        await AssertConflictAsync(response, "class-started");
        Assert.AreEqual(2, await RemainingVisitsAsync(user));
    }

    [TestMethod]
    [DataRow(180, false, true, 2, 1, "enrollment-cancelled")]
    [DataRow(180, true, false, 2, 1, "class-cancelled")]
    [DataRow(0, false, false, 2, 1, "class-started")]
    [DataRow(180, false, false, 2, 3, "capacity-exceeded")]
    [DataRow(180, false, false, 0, 2, "pass-exhausted")]
    public async Task ResizeRejectsInvalidStateWithoutChangingPass(int minutes, bool classCancelled,
        bool enrollmentCancelled, int visits, int seats, string reason)
    {
        var user = await AddUserAsync(visits);
        var trainingClass = await AddClassAsync(2, minutes, classCancelled);
        var enrollmentId = await AddEnrollmentAsync(user, trainingClass.Id, 1, enrollmentCancelled);

        using var response = await PostAsync(user, $"/enrollments/{enrollmentId}/seats", new { seats });

        await AssertConflictAsync(response, reason);
        Assert.AreEqual(visits, await RemainingVisitsAsync(user));
    }

    [TestMethod]
    public async Task DirectHandlersValidateTrustedUserHeaderAndAnnotatedSeats()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var create = scope.ServiceProvider.GetRequiredService<EnrollmentCreateHandler>();
        var update = scope.ServiceProvider.GetRequiredService<EnrollmentUpdateSeatsHandler>();
        var cancel = scope.ServiceProvider.GetRequiredService<EnrollmentCancelHandler>();

        var createWithoutUser = await create.HandleAsync(new EnrollmentCreateRequest
        {
            Body = new EnrollmentSeatsBody { Seats = 1 },
            IdempotencyKey = "key"
        });
        var createWithoutKey = await create.HandleAsync(new EnrollmentCreateRequest
        {
            UserId = 1, Body = new EnrollmentSeatsBody { Seats = 1 }
        });
        var createWithZeroSeats = await create.HandleAsync(new EnrollmentCreateRequest
        {
            UserId = 1, Body = new EnrollmentSeatsBody { Seats = 0 }, IdempotencyKey = "key"
        });
        var updateWithoutUser = await update.HandleAsync(new EnrollmentUpdateSeatsRequest { Seats = 1 });
        var updateWithZeroSeats = await update.HandleAsync(new EnrollmentUpdateSeatsRequest { UserId = 1, Seats = 0 });
        var cancelWithoutUser = await cancel.HandleAsync(new EnrollmentCancelRequest());

        Assert.AreEqual(400, createWithoutUser.Code);
        Assert.AreEqual("UserId", createWithoutUser.Errors.Single().Field);
        Assert.AreEqual(400, createWithoutKey.Code);
        Assert.AreEqual(nameof(IdempotentEnrollmentRequest.IdempotencyKey), createWithoutKey.Errors.Single().Field);
        Assert.AreEqual(400, createWithZeroSeats.Code);
        Assert.AreEqual("Seats", createWithZeroSeats.Errors.Single().Field);
        Assert.AreEqual(400, updateWithoutUser.Code);
        Assert.AreEqual("UserId", updateWithoutUser.Errors.Single().Field);
        Assert.AreEqual(400, updateWithZeroSeats.Code);
        Assert.AreEqual("Seats", updateWithZeroSeats.Errors.Single().Field);
        Assert.AreEqual(400, cancelWithoutUser.Code);
        Assert.AreEqual("UserId", cancelWithoutUser.Errors.Single().Field);
    }

    [TestMethod]
    public void PersistedTimestampTruncatesSubMicrosecondTicks()
    {
        var now = RequestTime.UtcDateTime.AddTicks(3);

        Assert.AreEqual(RequestTime.UtcDateTime, BookingRules.ToPostgresTimestamp(now));
    }

    private static async Task<User> AddUserAsync(int visits, DateOnly? validUntil = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var user = new User
        {
            Email = $"{Guid.NewGuid():N}@club.test",
            PasswordHash = "unused",
            Role = "user",
            CreatedAt = RequestTime.UtcDateTime
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.Passes.Add(new Pass { UserId = user.Id, RemainingVisits = visits, ValidUntil = validUntil ?? Today.AddDays(14) });
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<Class> AddClassAsync(int capacity, int minutesUntilStart, bool cancelled = false)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var trainingClass = new Class
        {
            Room = new Room { Name = $"{Guid.NewGuid():N}" },
            Title = "Enrollment test class",
            StartsAt = RequestTime.UtcDateTime.AddMinutes(minutesUntilStart),
            DurationMinutes = 30,
            Capacity = capacity,
            IsCancelled = cancelled
        };
        db.Classes.Add(trainingClass);
        await db.SaveChangesAsync();
        return trainingClass;
    }

    private static async Task<long> AddEnrollmentAsync(User user, long classId, int seats, bool cancelled = false)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var enrollment = await unitOfWork.Enrollment.CreateAsync(new Enrollment
        {
            UserId = user.Id,
            ClassId = classId,
            Seats = seats,
            Status = cancelled ? "cancelled" : "active",
            CreatedAt = RequestTime.UtcDateTime.AddDays(-1),
            CancelledAt = cancelled ? RequestTime.UtcDateTime : null
        });
        await unitOfWork.SaveChangesAsync();
        return enrollment.Id;
    }

    private static async Task<int> RemainingVisitsAsync(User user)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        return await db.Passes.Where(x => x.UserId == user.Id).Select(x => x.RemainingVisits).SingleAsync();
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response, string reason)
    {
        var problem = await ReadSuccessAsync(response, HttpStatusCode.Conflict);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.AreEqual(reason, problem.GetProperty("reason").GetString());
    }

    private static async Task<JsonElement> ReadSuccessAsync(HttpResponseMessage response, HttpStatusCode statusCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(statusCode, response.StatusCode, body);
        using var parsed = JsonDocument.Parse(body);
        return parsed.RootElement.Clone();
    }

    private static Task<HttpResponseMessage> PostAsync(User user, string route, object? body = null, string? key = null) =>
        SendAsync(HttpMethod.Post, user, route, body is null ? null : JsonContent.Create(body), key);

    private static async Task<HttpResponseMessage> SendAsync(HttpMethod method, User user, string route,
        HttpContent? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, route) { Content = body };
        var token = _factory.Services.GetRequiredService<AccessTokenService>().Create(user).AccessToken;
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (key is not null)
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        return await _client.SendAsync(request);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => RequestTime;
    }
}
