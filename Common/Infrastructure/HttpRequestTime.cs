using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Common.Infrastructure;

public static class HttpRequestTime
{
    private static readonly object RequestTimeKey = new();

    public static DateTime GetRequestDateTime(this HttpContext context)
    {
        if (context.Items.TryGetValue(RequestTimeKey, out var time))
            return (DateTime)time!;

        var requestDateTime = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        context.Items[RequestTimeKey] = requestDateTime;
        return requestDateTime;
    }
}
