namespace WebApi.RateLimiting;

public sealed class RpsLimitationOptions : IRpsLimitationOptions
{
    public const string SectionName = "RpsLimitation";

    public int RequestsPerMinute { get; set; }
}
