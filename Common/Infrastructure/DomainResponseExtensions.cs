using Microsoft.Extensions.DependencyInjection;

namespace Common.Infrastructure;

public static class DomainResponseExtensions
{
    public static IMvcBuilder AddDomainResponseHandling(this IMvcBuilder mvc)
    {
        return mvc.AddMvcOptions(options => options.Filters.Add<DomainResponseFilter>());
    }
}
