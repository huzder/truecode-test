using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApi.Infrastructure.Binding;

internal sealed class UtcDateModelBinderProvider : IModelBinderProvider
{
    private static readonly IModelBinder Binder = new UtcDateModelBinder();

    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        var type = context.Metadata.UnderlyingOrModelType;
        if (context.BindingInfo.BindingSource?.IsGreedy == true)
        {
            return null;
        }

        return type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly)
            ? Binder
            : null;
    }

    private sealed class UtcDateModelBinder : IModelBinder
    {
        public Task BindModelAsync(ModelBindingContext context)
        {
            var value = context.ValueProvider.GetValue(context.ModelName);
            if (value == ValueProviderResult.None)
            {
                return Task.CompletedTask;
            }

            context.ModelState.SetModelValue(context.ModelName, value);
            var metadata = context.ModelMetadata;
            var text = value.FirstValue;
            if (string.IsNullOrWhiteSpace(text))
            {
                if (metadata.IsReferenceOrNullableType)
                {
                    context.Result = ModelBindingResult.Success(null);
                }
                else
                {
                    context.ModelState.TryAddModelError(context.ModelName,
                        metadata.ModelBindingMessageProvider.ValueMustNotBeNullAccessor(text ?? string.Empty));
                }

                return Task.CompletedTask;
            }

            var type = metadata.UnderlyingOrModelType;
            if (type == typeof(DateOnly) && UtcDate.TryParseDate(text, out var date))
            {
                context.Result = ModelBindingResult.Success(date);
            }
            else if (type != typeof(DateOnly) && UtcDate.TryParseMoment(text, out var moment))
            {
                object model = type == typeof(DateTime) ? (object)moment.UtcDateTime : moment;
                context.Result = ModelBindingResult.Success(model);
            }
            else
            {
                context.ModelState.TryAddModelError(context.ModelName,
                    metadata.ModelBindingMessageProvider.AttemptedValueIsInvalidAccessor(text, metadata.GetDisplayName()));
            }

            return Task.CompletedTask;
        }
    }
}
