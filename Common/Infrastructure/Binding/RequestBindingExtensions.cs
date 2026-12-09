using Common.Infrastructure.Binding;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;
using Microsoft.Extensions.DependencyInjection;

namespace Common.Infrastructure;

public static class RequestBindingExtensions
{
    public static IMvcBuilder AddRequestBinding(this IMvcBuilder mvc)
    {
        mvc.Services.AddHttpContextAccessor();
        mvc.Services.AddOptions<JsonOptions>().Configure<IHttpContextAccessor>((options, httpContextAccessor) =>
        {
            var serializer = options.JsonSerializerOptions;
            serializer.Converters.Add(new UtcDateTimeJsonConverter());
            serializer.Converters.Add(new UtcDateTimeOffsetJsonConverter());
            DomainRequestBinding.ConfigureJson(serializer, httpContextAccessor);
        });

        return mvc.AddMvcOptions(options =>
        {
            var providers = options.ModelBinderProviders;
            var complexProvider = providers.OfType<ComplexObjectModelBinderProvider>().Single();
            providers[providers.IndexOf(complexProvider)] = new DomainRequestModelBinderProvider(complexProvider);
            var dateProvider = providers.OfType<DateTimeModelBinderProvider>().Single();
            providers.Insert(providers.IndexOf(dateProvider), new UtcDateModelBinderProvider());
            options.ModelMetadataDetailsProviders.Add(new DomainRequestBindingMetadataProvider());
        });
    }
}
