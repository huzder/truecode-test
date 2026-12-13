using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;

namespace WebApi.Controllers;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class BookingApiAttribute : AuthorizeAttribute
{
    public BookingApiAttribute()
    {
        Policy = string.Empty;
    }
}
