using Common.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Moq;

namespace WebApi.Tests;

[TestClass]
internal sealed class DomainResponseCoverageTests
{
    [TestMethod]
    public void SuccessfulJsonResultUsesDomainStatusAndPreservesPayload()
    {
        const string contentType = "application/vnd.club+json";
        var payload = new TestDomainResponse(StatusCodes.Status202Accepted, null, "scheduled");
        var result = new JsonResult(payload)
        {
            ContentType = contentType,
            StatusCode = StatusCodes.Status200OK
        };
        var action = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        var context = new ResultExecutingContext(action, [], result, new object());
        var filter = new DomainResponseFilter(new Mock<ProblemDetailsFactory>(MockBehavior.Strict).Object);

        filter.OnResultExecuting(context);

        Assert.AreSame(result, context.Result);
        Assert.AreSame(payload, result.Value);
        Assert.AreEqual<int?>(StatusCodes.Status202Accepted, result.StatusCode);
        Assert.AreEqual(contentType, result.ContentType);
    }
}
