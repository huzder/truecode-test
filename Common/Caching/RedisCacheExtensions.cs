using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Common.Caching;

public static class RedisCacheExtensions
{
    public static IServiceCollection AddRedisCache(this IServiceCollection services, TimeSpan defaultTtl)
    {
        return services.AddSingleton<ICacheService>(provider =>
            new RedisCacheService(provider.GetRequiredService<IConnectionMultiplexer>(), defaultTtl));
    }
}
