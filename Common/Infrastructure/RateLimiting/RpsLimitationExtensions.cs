using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Common.Infrastructure.RateLimiting;

public static class RpsLimitationExtensions
{
    public static IMvcBuilder AddRpsLimitation(this IMvcBuilder mvc)
    {
        var services = mvc.Services;
        services.AddOptions<RpsLimitationOptions>()
            .BindConfiguration(RpsLimitationOptions.SectionName)
            .Validate(options => options.RequestsPerMinute > 0, "RequestsPerMinute must be positive.")
            .ValidateOnStart();
        services.AddScoped<IRpsLimitationOptions>(provider =>
            provider.GetRequiredService<IOptionsSnapshot<RpsLimitationOptions>>().Value);

        return mvc.AddMvcOptions(options => options.Filters.Add<RpsLimitationFilter>(order: int.MinValue));
    }
}
