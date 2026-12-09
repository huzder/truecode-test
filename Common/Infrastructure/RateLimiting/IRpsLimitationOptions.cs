namespace Common.Infrastructure.RateLimiting;

public interface IRpsLimitationOptions
{
    int RequestsPerMinute { get; }
}
