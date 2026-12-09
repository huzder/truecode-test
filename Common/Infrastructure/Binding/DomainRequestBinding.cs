using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Common.Infrastructure.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace Common.Infrastructure.Binding;

internal static class DomainRequestBinding
{
    private static readonly JsonConverter<long> UserIdConverter = new IgnoreUserIdJsonConverter();

    public static void ConfigureJson(JsonSerializerOptions serializer, IHttpContextAccessor httpContextAccessor)
    {
        var resolver = serializer.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver();
        serializer.TypeInfoResolver = resolver.WithAddedModifier(typeInfo =>
        {
            if (typeInfo.Kind != JsonTypeInfoKind.Object || !typeof(IDomainRequest).IsAssignableFrom(typeInfo.Type))
            {
                return;
            }

            foreach (var property in typeInfo.Properties)
            {
                if (property.AttributeProvider is PropertyInfo { Name: nameof(IDomainRequest.UserId) } &&
                    property.PropertyType == typeof(long))
                {
                    property.Set = null;
                    property.IsRequired = false;
                    property.CustomConverter = UserIdConverter;
                }
            }

            var onDeserialized = typeInfo.OnDeserialized;
            typeInfo.OnDeserialized = model =>
            {
                SetUserId((IDomainRequest)model, httpContextAccessor.HttpContext?.User);
                onDeserialized?.Invoke(model);
            };
        });
    }

    public static void SetUserId(IDomainRequest model, ClaimsPrincipal? principal)
    {
        if (principal is not null && AuthenticatedUser.TryGetId(principal, out var userId))
        {
            model.UserId = userId;
        }
    }

    private sealed class IgnoreUserIdJsonConverter : JsonConverter<long>
    {
        public override bool HandleNull => true;

        public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            reader.Skip();
            return default;
        }

        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }
}

internal sealed class DomainRequestBindingMetadataProvider : IBindingMetadataProvider
{
    public void CreateBindingMetadata(BindingMetadataProviderContext context)
    {
        var key = context.Key;
        var container = key.ContainerType ?? (key.ParameterInfo?.Member as ConstructorInfo)?.DeclaringType;
        if (string.Equals(key.Name, nameof(IDomainRequest.UserId), StringComparison.OrdinalIgnoreCase) &&
            key.ModelType == typeof(long) && container is not null && typeof(IDomainRequest).IsAssignableFrom(container))
        {
            context.BindingMetadata.IsBindingAllowed = false;
            context.BindingMetadata.IsBindingRequired = false;
        }
    }
}

internal sealed class DomainRequestModelBinderProvider(IModelBinderProvider inner) : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        var binder = inner.GetBinder(context);
        return binder is not null && typeof(IDomainRequest).IsAssignableFrom(context.Metadata.ModelType)
            ? new DomainRequestModelBinder(binder)
            : binder;
    }

    private sealed class DomainRequestModelBinder(IModelBinder inner) : IModelBinder
    {
        public async Task BindModelAsync(ModelBindingContext context)
        {
            await inner.BindModelAsync(context);

            if (context.Result.Model is IDomainRequest request)
            {
                DomainRequestBinding.SetUserId(request, context.HttpContext.User);
            }
        }
    }
}
