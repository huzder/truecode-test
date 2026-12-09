namespace Common.Infrastructure.RateLimiting;

internal sealed class RpsLimitationOptions : IRpsLimitationOptions
{
    internal const string SectionName = "RpsLimitation";

    public int RequestsPerMinute { get; set; }
}
