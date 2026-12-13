using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.RateLimiting;
using WebApi;
using WebApi.Auth;
using WebApi.Controllers;
using WebApi.Features.Enrollments;
using WebApi.Features.Schedule;
using WebApi.Features.Analytics;
using DataAccessLayer.Entities;
using DataAccessLayer;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using System.Reflection;
using Moq;

namespace WebApi.Tests;

[TestClass]
public class SharedInfrastructureTests
{
    [TestMethod]
    public async Task CreateEnrollmentHandler_RejectsInvalidSeatCountBeforeDatabaseAccess()
    {
        var handler = new CreateEnrollmentHandler(
            Mock.Of<DataAccessLayer.UnitOfWork.IUnitOfWork>(),
            TimeProvider.System);

        var exception = await Assert.ThrowsExceptionAsync<ApiProblemException>(() =>
            handler.Handle(new CreateEnrollmentCommand(1, 42, 0, "key"), CancellationToken.None));

        Assert.AreEqual(400, exception.StatusCode);
    }

    [TestMethod]
    public async Task JoinWaitlistHandler_RejectsInvalidRequestBeforeDatabaseAccess()
    {
        var handler = new JoinWaitlistHandler(Mock.Of<DataAccessLayer.UnitOfWork.IUnitOfWork>(), TimeProvider.System);
        var exception = await Assert.ThrowsExceptionAsync<ApiProblemException>(() =>
            handler.Handle(new JoinWaitlistCommand(1, 42, 0, "key"), CancellationToken.None));

        Assert.AreEqual(400, exception.StatusCode);
    }

    [TestMethod]
    public async Task CancelWaitlistHandler_IsOwnedIdempotentAndDoesNotChangeOtherEntries()
    {
        var options = new DbContextOptionsBuilder<ClubDbContext>()
            .UseNpgsql(TestDatabase.PostgresConnectionString)
            .Options;
        long entryId;
        long userId;
        long otherUserId;

        await using (var setup = new ClubDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var room = new Room { Name = $"Cancel test {Guid.NewGuid():N}" };
            var user = new User { Email = $"cancel-{Guid.NewGuid():N}@test", PasswordHash = "hash", Role = "user", CreatedAt = DateTime.UtcNow };
            var otherUser = new User { Email = $"cancel-{Guid.NewGuid():N}@test", PasswordHash = "hash", Role = "user", CreatedAt = DateTime.UtcNow };
            setup.AddRange(room, user, otherUser);
            await setup.SaveChangesAsync();

            var scheduledClass = new DataAccessLayer.Entities.Class
            {
                RoomId = room.Id,
                Title = "Waitlist cancellation test",
                StartsAt = DateTime.UtcNow.AddDays(1),
                DurationMinutes = 60,
                Capacity = 1
            };
            setup.Classes.Add(scheduledClass);
            await setup.SaveChangesAsync();

            var entry = new WaitlistEntry
            {
                UserId = user.Id,
                ClassId = scheduledClass.Id,
                Seats = 1,
                CreatedAt = DateTime.UtcNow,
                Status = "waiting",
                IdempotencyKey = $"cancel-{Guid.NewGuid():N}"
            };
            setup.WaitlistEntries.Add(entry);
            await setup.SaveChangesAsync();
            entryId = entry.Id;
            userId = user.Id;
            otherUserId = otherUser.Id;
        }

        await using (var db = new ClubDbContext(options))
        {
            var unitOfWork = new UnitOfWork(db);
            var handler = new CancelWaitlistHandler(unitOfWork);
            var command = new CancelWaitlistCommand(userId, entryId);

            var first = await handler.Handle(command, CancellationToken.None);
            var repeated = await handler.Handle(command, CancellationToken.None);

            Assert.AreEqual(entryId, first.Id);
            Assert.AreEqual("cancelled", first.Status);
            Assert.AreEqual(first, repeated);

            var exception = await Assert.ThrowsExceptionAsync<ApiProblemException>(() =>
                handler.Handle(new CancelWaitlistCommand(otherUserId, entryId), CancellationToken.None));
            Assert.AreEqual(StatusCodes.Status404NotFound, exception.StatusCode);
        }

        await using var verification = new ClubDbContext(options);
        var savedEntry = await verification.WaitlistEntries.SingleAsync(x => x.Id == entryId);
        Assert.AreEqual("cancelled", savedEntry.Status);
    }

    [TestMethod]
    public void CancelWaitlistControllerAction_UsesContractRouteAndResponseShape()
    {
        var action = typeof(EnrollmentsController).GetMethod(nameof(EnrollmentsController.CancelWaitlist))!;
        var route = action.GetCustomAttributes(typeof(HttpPostAttribute), true).Cast<HttpPostAttribute>().Single();

        Assert.AreEqual("waitlist/{id}/cancel", route.Template);
        Assert.AreEqual(2, action.GetParameters().Length);
        AssertProperties<CancelWaitlistResponse>("Id", "Status");
    }

    [TestMethod]
    public void JoinWaitlistResponse_ContainsOnlyContractFields()
    {
        AssertProperties<JoinWaitlistResponse>("ClassId", "CreatedAt", "Id", "Position", "Seats");
    }

    [TestMethod]
    public void WaitlistControllerAction_UsesExactRouteAndIdempotencyHeader()
    {
        var action = typeof(EnrollmentsController).GetMethod(nameof(EnrollmentsController.JoinWaitlist))!;
        var route = action.GetCustomAttributes(typeof(HttpPostAttribute), true).Cast<HttpPostAttribute>().Single();
        Assert.AreEqual("waitlist", route.Template);
        var keyParameter = action.GetParameters().Single(parameter => parameter.Name == "idempotencyKey");
        Assert.AreEqual("Idempotency-Key", keyParameter.GetCustomAttributes(typeof(FromHeaderAttribute), true)
            .Cast<FromHeaderAttribute>().Single().Name);
    }

    [TestMethod]
    public void CreateEnrollmentResponse_ContainsOnlyContractFields()
    {
        var properties = typeof(CreateEnrollmentResponse).GetProperties().Select(x => x.Name).Order().ToArray();

        CollectionAssert.AreEqual(new[] { "ClassId", "CreatedAt", "Id", "Seats", "Status" }, properties);
    }

    [TestMethod]
    public void CancelEnrollmentResponse_ContainsOnlyContractFields()
    {
        var properties = typeof(CancelEnrollmentResponse).GetProperties().Select(x => x.Name).Order().ToArray();

        CollectionAssert.AreEqual(new[] { "Id", "RefundedVisits", "Status" }, properties);
    }

    [TestMethod]
    public async Task GetEnrollmentCardHandler_ReturnsCurrentStateForCancelledEnrollmentAndClass()
    {
        var enrollment = new Enrollment
        {
            Id = 42,
            UserId = 17,
            Seats = 2,
            Status = "cancelled",
            CreatedAt = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc),
            Class = new DataAccessLayer.Entities.Class
            {
                Id = 9,
                Title = "Yoga",
                StartsAt = new DateTime(2026, 10, 5, 9, 0, 0, DateTimeKind.Utc),
                DurationMinutes = 60,
                IsCancelled = true,
                Room = new Room { Id = 3, Name = "Studio" }
            }
        };
        var unitOfWork = new Mock<DataAccessLayer.UnitOfWork.IUnitOfWork>();
        var enrollmentRepository = new Mock<DataAccessLayer.Repositories.IEnrollmentRepository>();
        var passRepository = new Mock<DataAccessLayer.Repositories.IPassRepository>();
        enrollmentRepository.Setup(x => x.GetCardAsync(42, 17, It.IsAny<CancellationToken>()))
            .ReturnsAsync(enrollment);
        passRepository.Setup(x => x.GetByUserAsync(17, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Pass { Id = 1, UserId = 17, RemainingVisits = 4, ValidUntil = new DateOnly(2026, 12, 31) });
        unitOfWork.SetupGet(x => x.Enrollment).Returns(enrollmentRepository.Object);
        unitOfWork.SetupGet(x => x.Pass).Returns(passRepository.Object);

        var response = await new GetEnrollmentCardHandler(unitOfWork.Object)
            .Handle(new GetEnrollmentCardQuery(17, 42), CancellationToken.None);

        Assert.AreEqual("cancelled", response.Status);
        Assert.AreEqual(2, response.Seats);
        Assert.IsTrue(response.Class.IsCancelled);
        Assert.AreEqual("Studio", response.Class.Room.Name);
        Assert.AreEqual(4, response.Pass.RemainingVisits);
    }

    [TestMethod]
    public void EnrollmentCardResponse_ContainsOnlyContractFields()
    {
        AssertProperties<EnrollmentCardDetailsResponse>("Class", "CreatedAt", "Id", "Pass", "Seats", "Status");
        AssertProperties<EnrollmentCardClassResponse>("DurationMinutes", "Id", "IsCancelled", "Room", "StartsAt", "Title");
        AssertProperties<EnrollmentCardRoomResponse>("Id", "Name");
        AssertProperties<EnrollmentCardPassResponse>("RemainingVisits", "ValidUntil");
    }

    [TestMethod]
    public void ScheduleResponse_ContainsOnlyContractFields()
    {
        AssertProperties<ScheduleResponse>("ContinuationToken", "Items");
        AssertProperties<ScheduleItemResponse>("Capacity", "ClassId", "DurationMinutes", "FreeSeats", "MySeats", "Room", "StartsAt", "Title");
        AssertProperties<ScheduleRoomResponse>("Id", "Name");
    }

    [TestMethod]
    public void RoomLoadResponse_ContainsOnlyContractFields()
    {
        AssertProperties<RoomLoadResponse>("Items");
        AssertProperties<RoomLoadItemResponse>("BookedSeats", "ClassesCount", "Date", "Room", "TotalCapacity");
        AssertProperties<RoomLoadRoomResponse>("Id", "Name");
    }

    [TestMethod]
    public async Task GetRoomLoadHandler_GroupsByUtcDateAndRoomAndExcludesCancelledEnrollments()
    {
        var firstDay = new DateTime(2026, 10, 1, 23, 30, 0, DateTimeKind.Utc);
        var classes = new List<DataAccessLayer.Entities.Class>
        {
            new() { Id = 1, RoomId = 2, StartsAt = firstDay, Capacity = 8, Room = new Room { Id = 2, Name = "Studio B" }, Enrollments = new List<Enrollment> { new() { Seats = 2, Status = "active" }, new() { Seats = 3, Status = "cancelled" } } },
            new() { Id = 2, RoomId = 1, StartsAt = firstDay, Capacity = 5, Room = new Room { Id = 1, Name = "Studio A" }, Enrollments = new List<Enrollment> { new() { Seats = 1, Status = "active" } } },
            new() { Id = 3, RoomId = 2, StartsAt = firstDay.AddMinutes(40), Capacity = 6, Room = new Room { Id = 2, Name = "Studio B" }, Enrollments = new List<Enrollment>() }
        };
        var repository = new Mock<DataAccessLayer.Repositories.IClassRepository>();
        repository.Setup(x => x.GetLoadClassesAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(classes);
        var unitOfWork = new Mock<DataAccessLayer.UnitOfWork.IUnitOfWork>();
        unitOfWork.SetupGet(x => x.Class).Returns(repository.Object);

        var response = await new GetRoomLoadHandler(unitOfWork.Object).Handle(
            new GetRoomLoadQuery(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 2), null), CancellationToken.None);

        Assert.AreEqual(3, response.Items.Count);
        Assert.AreEqual(1, response.Items[0].Room.Id);
        Assert.AreEqual(1, response.Items[0].BookedSeats);
        Assert.AreEqual(new DateOnly(2026, 10, 1), response.Items[1].Date);
        Assert.AreEqual(2, response.Items[1].BookedSeats);
        Assert.AreEqual(new DateOnly(2026, 10, 2), response.Items[2].Date);
        Assert.AreEqual(6, response.Items[2].TotalCapacity);
        repository.Verify(x => x.GetLoadClassesAsync(
            new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 10, 3, 0, 0, 0, DateTimeKind.Utc), null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task GetRoomLoadHandler_RejectsMissingOrInvalidRangeBeforeDatabaseAccess()
    {
        var handler = new GetRoomLoadHandler(Mock.Of<DataAccessLayer.UnitOfWork.IUnitOfWork>());
        await Assert.ThrowsExceptionAsync<ApiProblemException>(() => handler.Handle(new GetRoomLoadQuery(null, new DateOnly(2026, 10, 1), null), CancellationToken.None));
        await Assert.ThrowsExceptionAsync<ApiProblemException>(() => handler.Handle(new GetRoomLoadQuery(new DateOnly(2026, 10, 2), new DateOnly(2026, 10, 1), null), CancellationToken.None));
        await Assert.ThrowsExceptionAsync<ApiProblemException>(() => handler.Handle(new GetRoomLoadQuery(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 1), 0), CancellationToken.None));
    }

    [TestMethod]
    public void AnalyticsLoadController_UsesExactRouteAndAdminRole()
    {
        var type = typeof(WebApi.Controllers.AnalyticsController);
        Assert.AreEqual("analytics", type.GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>().Single().Template);
        Assert.IsTrue(type.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Any(attribute => attribute.Roles == "admin"));
        Assert.AreEqual("load", type.GetMethod("GetLoad")!.GetCustomAttributes(typeof(HttpGetAttribute), true).Cast<HttpGetAttribute>().Single().Template);
    }

    [TestMethod]
    public async Task GetScheduleHandler_PaginatesAndAggregatesActiveSeats()
    {
        var start = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        var first = new DataAccessLayer.Entities.Class
        {
            Id = 2, Title = "Yoga", StartsAt = start, DurationMinutes = 60, Capacity = 5,
            Room = new Room { Id = 3, Name = "Studio" },
            Enrollments = new List<Enrollment>
            {
                new() { UserId = 17, Seats = 2, Status = "active" },
                new() { UserId = 18, Seats = 1, Status = "active" }
            }
        };
        var second = new DataAccessLayer.Entities.Class
        {
            Id = 4, Title = "Pilates", StartsAt = start.AddHours(1), DurationMinutes = 45, Capacity = 8,
            Room = new Room { Id = 3, Name = "Studio" }, Enrollments = new List<Enrollment>()
        };
        var classRepository = new Mock<DataAccessLayer.Repositories.IClassRepository>();
        classRepository.Setup(x => x.GetSchedulePageAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, null, null, 2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DataAccessLayer.Entities.Class> { first, second });
        var unitOfWork = new Mock<DataAccessLayer.UnitOfWork.IUnitOfWork>();
        unitOfWork.SetupGet(x => x.Class).Returns(classRepository.Object);

        var response = await new GetScheduleHandler(unitOfWork.Object).Handle(new GetScheduleQuery(
            17, start, start.AddDays(1), null, 1, null), CancellationToken.None);

        Assert.AreEqual(1, response.Items.Count);
        Assert.AreEqual(2, response.Items[0].MySeats);
        Assert.AreEqual(2, response.Items[0].FreeSeats);
        Assert.IsNotNull(response.ContinuationToken);
    }

    [TestMethod]
    public async Task GetScheduleHandler_RejectsInvalidRangeAndCursor()
    {
        var unitOfWork = Mock.Of<DataAccessLayer.UnitOfWork.IUnitOfWork>();
        var handler = new GetScheduleHandler(unitOfWork);
        var start = DateTimeOffset.Parse("2026-10-01T10:00:00Z");
        await Assert.ThrowsExceptionAsync<ApiProblemException>(() => handler.Handle(
            new GetScheduleQuery(1, start, start, null, null, null), CancellationToken.None));
        await Assert.ThrowsExceptionAsync<ApiProblemException>(() => handler.Handle(
            new GetScheduleQuery(1, start, start.AddDays(1), null, null, "bad"), CancellationToken.None));
    }

    [TestMethod]
    public void ScheduleController_UsesExactRouteAndGetVerb()
    {
        var type = typeof(WebApi.Controllers.ScheduleController);
        Assert.AreEqual("schedule", type.GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>().Single().Template);
        Assert.IsTrue(type.GetMethods().Any(method => method.GetCustomAttributes(typeof(HttpGetAttribute), true).Length == 1));
    }

    [TestMethod]
    public async Task GetEnrollmentCardHandler_ReturnsNotFoundWhenEnrollmentIsNotOwned()
    {
        var unitOfWork = new Mock<DataAccessLayer.UnitOfWork.IUnitOfWork>();
        var enrollmentRepository = new Mock<DataAccessLayer.Repositories.IEnrollmentRepository>();
        unitOfWork.SetupGet(x => x.Enrollment).Returns(enrollmentRepository.Object);
        enrollmentRepository.Setup(x => x.GetCardAsync(42, 17, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Enrollment?)null);

        var exception = await Assert.ThrowsExceptionAsync<ApiProblemException>(() =>
            new GetEnrollmentCardHandler(unitOfWork.Object).Handle(new GetEnrollmentCardQuery(17, 42), CancellationToken.None));

        Assert.AreEqual(404, exception.StatusCode);
    }

    private static void AssertProperties<T>(params string[] names)
    {
        var properties = typeof(T).GetProperties().Select(x => x.Name).Order().ToArray();
        CollectionAssert.AreEqual(names.Order().ToArray(), properties);
    }

    [TestMethod]
    public void CancelEnrollmentCommand_CarriesAuthenticatedUserAndEnrollmentIds()
    {
        var command = new CancelEnrollmentCommand(17, 42);

        Assert.AreEqual(17, command.UserId);
        Assert.AreEqual(42, command.EnrollmentId);
    }

    [TestMethod]
    public void BookingApiAttribute_RequiresAuthenticationAndSharedRateLimit()
    {
        var attribute = new BookingApiAttribute();

        Assert.IsInstanceOfType(attribute, typeof(IAuthorizeData));
        Assert.AreEqual(string.Empty, attribute.Policy);

        var controllerType = typeof(ProtectedController);
        var controller = new ControllerModel(
            controllerType.GetTypeInfo(),
            controllerType.GetCustomAttributes(inherit: true).Cast<object>().ToArray());
        var actionMethod = controllerType.GetMethod(nameof(ProtectedController.Action))!;
        var action = new ActionModel(
            actionMethod,
            actionMethod.GetCustomAttributes(inherit: true).Cast<object>().ToArray());
        action.Selectors.Add(new SelectorModel());
        controller.Actions.Add(action);
        var application = new ApplicationModel();
        application.Controllers.Add(controller);

        new BookingApiConvention().Apply(application);

        var rateLimit = action.Selectors.Single().EndpointMetadata.OfType<EnableRateLimitingAttribute>().Single();
        Assert.AreEqual("booking-api", rateLimit.PolicyName);

        var actionController = new ControllerModel(typeof(ActionProtectedController).GetTypeInfo(), Array.Empty<object>());
        var protectedMethod = typeof(ActionProtectedController).GetMethod(nameof(ActionProtectedController.Action))!;
        var protectedAction = new ActionModel(
            protectedMethod,
            protectedMethod.GetCustomAttributes(inherit: true).Cast<object>().ToArray());
        protectedAction.Selectors.Add(new SelectorModel());
        actionController.Actions.Add(protectedAction);
        var actionApplication = new ApplicationModel();
        actionApplication.Controllers.Add(actionController);

        new BookingApiConvention().Apply(actionApplication);

        Assert.AreEqual(
            "booking-api",
            protectedAction.Selectors.Single().EndpointMetadata.OfType<EnableRateLimitingAttribute>().Single().PolicyName);
    }

    [TestMethod]
    public void ApiProblemException_PreservesStatusTitleAndReason()
    {
        var exception = new ApiProblemException(409, "Conflict", "capacity-exceeded");

        Assert.AreEqual(409, exception.StatusCode);
        Assert.AreEqual("Conflict", exception.Title);
        Assert.AreEqual("capacity-exceeded", exception.Reason);
    }

    [TestMethod]
    public void AccessTokenService_UsesInjectedUtcClock()
    {
        var now = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        var options = new JwtOptions
        {
            Issuer = "issuer",
            Audience = "audience",
            Key = "0123456789abcdef0123456789abcdef",
            LifetimeMinutes = 30
        };
        var user = new User { Id = 42, Email = "user@example.test", Role = "user" };

        var response = new AccessTokenService(options, new FixedTimeProvider(now)).Create(user);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);

        Assert.AreEqual(now.UtcDateTime, token.ValidFrom);
        Assert.AreEqual(now.AddMinutes(30).UtcDateTime, token.ValidTo);
        Assert.AreEqual(now.AddMinutes(30).UtcDateTime, response.ExpiresAt);
    }

    private sealed class FixedTimeProvider(DateTimeOffset currentTime) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => currentTime;
    }

    [BookingApi]
    private sealed class ProtectedController
    {
        public void Action() { }
    }

    private sealed class ActionProtectedController
    {
        [BookingApi]
        public void Action() { }
    }
}
