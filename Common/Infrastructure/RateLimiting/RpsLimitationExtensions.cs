using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Common.Infrastructure.RateLimiting;

public static class RpsLimitationExtensions
{
    public static IServiceCollection AddRpsLimitation(this IServiceCollection services)
    {
        services.AddOptions<RpsLimitationOptions>()
            .BindConfiguration(RpsLimitationOptions.SectionName)
            .Validate(options => options.RequestsPerMinute > 0, "RequestsPerMinute must be positive.")
            .ValidateOnStart();
        services.AddScoped<IRpsLimitationOptions>(provider =>
            provider.GetRequiredService<IOptionsSnapshot<RpsLimitationOptions>>().Value);

        return services;
    }

    public static IApplicationBuilder UseRpsLimitation(this IApplicationBuilder app)
    {
        return app.UseMiddleware<RpsLimitationMiddleware>();
    }
}
