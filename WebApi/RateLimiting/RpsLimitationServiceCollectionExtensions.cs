using Microsoft.Extensions.Options;

namespace WebApi.RateLimiting;

public static class RpsLimitationServiceCollectionExtensions
{
    public static IServiceCollection AddRpsLimitation(this IServiceCollection services)
    {
        services.AddOptions<RpsLimitationOptions>()
            .BindConfiguration(RpsLimitationOptions.SectionName)
            .Validate(options => options.RequestsPerMinute > 0, "RequestsPerMinute must be positive.")
            .ValidateOnStart();
        services.AddSingleton<IRpsLimitationOptions>(provider =>
            provider.GetRequiredService<IOptions<RpsLimitationOptions>>().Value);

        return services;
    }
}
