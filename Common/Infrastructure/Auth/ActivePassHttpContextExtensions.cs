using Microsoft.AspNetCore.Http;

namespace Common.Infrastructure.Auth;

public static class ActivePassHttpContextExtensions
{
    private static readonly object HasActivePassKey = new();

    public static void SetHasActivePass(this HttpContext context, bool hasActivePass)
    {
        context.Items[HasActivePassKey] = hasActivePass;
    }

    internal static bool HasActivePass(this HttpContext context)
    {
        return context.Items.TryGetValue(HasActivePassKey, out var value) && value is true;
    }
}
