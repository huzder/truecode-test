using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace Common.Infrastructure.Binding;

internal sealed class PropertyBodyModelBinderProvider(IModelBinderProvider inner) : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        // решение: MVC берёт источник свойства из метаданных, а EmptyBodyBehavior нужно передать в BindingInfo.
        var metadata = (DefaultModelMetadata)context.Metadata;
        if (metadata.Attributes.PropertyAttributes?.OfType<FromBodyAttribute>().FirstOrDefault() is { } attribute)
        {
            context.BindingInfo.EmptyBodyBehavior = attribute.EmptyBodyBehavior;
        }

        return inner.GetBinder(context);
    }
}
