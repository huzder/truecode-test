namespace WebApi.RateLimiting;

public interface IRpsLimitationOptions
{
    int RequestsPerMinute { get; }
}
