using Common.Infrastructure.Binding;
using Common.Infrastructure.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Infrastructure;

public static class RequestBindingExtensions
{
    public static IMvcBuilder AddRequestBinding(this IMvcBuilder mvc)
    {
        mvc.Services.AddHttpContextAccessor();
        mvc.Services.TryAddSingleton(TimeProvider.System);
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
            var bodyProvider = providers.OfType<BodyModelBinderProvider>().Single();
            providers[providers.IndexOf(bodyProvider)] = new PropertyBodyModelBinderProvider(bodyProvider);
            var dateProvider = providers.OfType<DateTimeModelBinderProvider>().Single();
            providers.Insert(providers.IndexOf(dateProvider), new UtcDateModelBinderProvider());
            options.ModelMetadataDetailsProviders.Add(new DomainRequestBindingMetadataProvider());
            options.Filters.Add<DomainRequestContextFilter>();
            options.Filters.Add<RequestTimeZoneFilter>();
            options.Filters.Add<ResponseTimeZoneFilter>(order: 100);
        });
    }
}
