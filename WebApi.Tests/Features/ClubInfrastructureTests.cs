using MediatR;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Infrastructure;

namespace WebApi.Tests.Features;

[TestClass]
public sealed class ClubInfrastructureTests
{
    [TestMethod]
    public void AppResolvesDispatcherAndClock()
    {
        using var app = new ApiApplicationFactory();
        using var scope = app.Services.CreateScope();
        Assert.IsNotNull(scope.ServiceProvider.GetRequiredService<ISender>());
        Assert.IsNotNull(scope.ServiceProvider.GetRequiredService<TimeProvider>());
        Assert.IsNotNull(scope.ServiceProvider.GetRequiredService<ClubRequestLimit>());
    }
}
