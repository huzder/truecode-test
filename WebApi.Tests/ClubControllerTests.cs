using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using WebApi.ClubEndpoints;
using WebApi.Controllers;

namespace WebApi.Tests;

[TestClass]
public class ClubControllerTests
{
    private readonly Mock<ISender> _sender = new(MockBehavior.Strict);

    private ClubController Controller() => new(_sender.Object)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")]))
            }
        }
    };

    [TestMethod]
    public async Task ScheduleDispatchesUtcPeriodAndAuthenticatedUser()
    {
        var start = new DateTime(2026, 9, 22, 10, 30, 0, DateTimeKind.Utc);
        var request = new ReadSchedule(42, start, start.AddHours(1), 7, 20, "cursor");
        var response = new OkResult();
        _sender.Setup(sender => sender.Send(request, CancellationToken.None)).ReturnsAsync(response);

        var actual = await Controller().Schedule("2026-09-22T13:30:00+03:00", "2026-09-22T11:30:00",
            7, continuationToken: "cursor");

        Assert.AreSame(response, actual);
    }

    [TestMethod]
    public async Task WaitlistDispatchesWithAuthenticatedUserAndUnchangedKey()
    {
        var request = new JoinWaitlist(42, new string('a', 2048), 17, 2);
        var response = new StatusCodeResult(201);
        _sender.Setup(sender => sender.Send(request, CancellationToken.None)).ReturnsAsync(response);

        Assert.AreSame(response, await Controller().Waitlist(new SeatsBody(17, 2), request.Key, default));
    }

    [DataTestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t ")]
    public async Task CreationRejectsBlankKeysBeforeDispatch(string? key)
    {
        var controller = Controller();
        AssertBadRequest(await controller.Create(new SeatsBody(17, 2), key, default));
        AssertBadRequest(await controller.Waitlist(new SeatsBody(17, 2), key, default));
    }

    [TestMethod]
    public async Task InvalidPeriodsAreRejectedBeforeDispatch()
    {
        var controller = Controller();
        AssertBadRequest(await controller.Schedule("2026-09-22T10:30Z", "2026-09-22T11:30+01:00", null));
        AssertBadRequest(await controller.RoomLoad("2026-09-22T10:30Z", "2026-09-23", null, default));
        AssertBadRequest(await controller.RoomLoad("2026-09-23", "2026-09-22", null, default));
    }

    private static void AssertBadRequest(IActionResult result)
    {
        Assert.IsInstanceOfType<ObjectResult>(result);
        var problem = ((ObjectResult)result).Value as ProblemDetails;
        Assert.IsNotNull(problem);
        Assert.AreEqual(400, problem.Status);
        Assert.IsFalse(string.IsNullOrEmpty(problem.Title));
    }
}
